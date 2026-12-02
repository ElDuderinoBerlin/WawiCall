using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MySqlConnector;
using Npgsql;
using WawiCallPro.Core.Threading;
using WawiCallPro.Database;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Hosting;
using WawiCallPro.Utilities.Persistence;
using WawiCallPro.Utilities.Security;

namespace WawiCallPro.Utilities.Tests;

/// <summary>Runs the startup service against a previously populated database on a disposable test instance.</summary>
public static class DatabaseAutoUpdateServerAcceptance
{
    public static Task RunAsync(DatabaseType type, string connectionString, string artifactDirectory) =>
        RunAsync(type, connectionString, artifactDirectory, null, null);

    public static async Task RunAsync(DatabaseType type, string connectionString, string artifactDirectory,
        Func<DatabaseTarget, Task>? beforeUpdate, Func<string, Task>? verifyBackup)
    {
        var candidate = CreateCandidate(type, connectionString);
        var target = DatabaseTarget.Server(type, candidate);
        var factory = new DatabaseFactory();
        await new DatabaseProvisioner(factory).CreateAsync(target);
        var engine = new FluentMigratorEngine(type);
        var latest = engine.Catalog.Versions[^1];
        foreach (var version in engine.Catalog.Versions.SkipLast(1))
            engine.MigrateUp(target, version);

        var company = new CompanyKey(LexwareProductLine.FinOffice, "startup-test", "1");
        var companyId = Guid.NewGuid();
        var table = type switch
        {
            DatabaseType.SqlServer => "dbo.companies",
            DatabaseType.PostgreSql => "public.companies",
            _ => "companies"
        };
        await using (var connection = factory.CreateConnection(target))
        {
            await connection.OpenAsync();
            await connection.ExecuteAsync($"""
                INSERT INTO {table}
                    (id,sourcehash,productline,installationid,externalid,displayname,writeversion,cacheversion,createdatutc,updatedatutc)
                VALUES (@id,@hash,@line,@installation,@external,'Startup test company',1,0,@now,@now)
                """, new { id = DatabaseId.Encode(companyId), hash = SourceIdentityHash.Company(company), line = (int)company.ProductLine,
                    installation = company.InstallationId, external = company.ExternalId, now = DateTime.UtcNow.Ticks });
        }
        if (beforeUpdate is not null) await beforeUpdate(target);
        var before = await new DatabaseStatusService(factory, engine.Catalog).GetStatusAsync(target);
        Assert.AreEqual(DatabaseSchemaState.MigrationRequired, before.State);
        CollectionAssert.AreEqual(new[] { latest }, before.PendingVersions.ToArray());

        var profile = Path.Combine(artifactDirectory, "startup-" + Guid.NewGuid().ToString("N"));
        var backups = Path.Combine(profile, "backups");
        string? existingBackup = null;
        byte[]? existingDigest = null;
        foreach (var phase in new[] { StartupPhase.BackupBlocked, StartupPhase.Update, StartupPhase.AlreadyCurrent })
        {
            var concurrent = phase == StartupPhase.Update ? new ConcurrentStartup(engine, new ServerDatabaseBackup(factory), latest) : null;
            var hosts = Enumerable.Range(0, concurrent is null ? 1 : 2).Select(_ =>
                WawiCallHost.CreateBuilder(Assembly.GetExecutingAssembly()).ConfigureServices(services =>
            {
                services.AddSingleton(new ConfigurationLocation(profile));
                services.AddSingleton<IUiDispatcher, InlineUiDispatcher>();
                if (concurrent is not null)
                {
                    services.AddSingleton<IDatabaseMigrationEngineFactory>(concurrent);
                    services.AddSingleton<IServerDatabaseBackup>(concurrent);
                }
                services.AddSingleton<CommunicationDatabase>();
                services.AddSingleton(provider => new ObservedDatabase(provider.GetRequiredService<CommunicationDatabase>(), concurrent));
                services.AddSingleton<ICommunicationDatabase>(provider => provider.GetRequiredService<ObservedDatabase>());
                services.AddSingleton<DatabaseAutoUpdateStartup>();
                services.AddHostedService(provider => provider.GetRequiredService<DatabaseAutoUpdateStartup>());
            }).Build()).ToArray();
            var host = hosts[0];
            if (phase == StartupPhase.BackupBlocked)
            {
                var settings = host.Services.GetRequiredService<ConfigurationStore>();
                var secrets = host.Services.GetRequiredService<ISecretProtector>();
                var snapshot = await settings.LoadAsync();
                await settings.SaveAsync(snapshot.Options with
                {
                    Database = new CommunicationDatabaseSettings
                    {
                        Provider = (CommunicationDatabaseProvider)type,
                        ConnectionString = secrets.Protect(candidate, CommunicationDatabaseSettings.ConnectionStringPurpose)
                    }
                }, snapshot);
                await File.WriteAllTextAsync(backups, "Block the backup directory");
            }

            var competingStart = concurrent is null ? Task.CompletedTask : VerifyCompetingStartAsync(hosts[1]);
            var primaryStart = HostExecution.RunAsync(host, async token =>
            {
                await host.Services.GetRequiredService<DatabaseAutoUpdateStartup>().WaitForCompletionAsync(token);
                await competingStart;
                var observed = host.Services.GetRequiredService<ObservedDatabase>();
                Assert.IsTrue(observed.StatusChecks > 0, "Startup did not inspect the database.");
                Assert.AreEqual(phase == StartupPhase.AlreadyCurrent ? 0 : 1, observed.MaintenanceCalls);
                if (concurrent is not null)
                {
                    Assert.AreEqual(1, observed.CompletedServerUpdates);
                    Assert.AreEqual(2, concurrent.PendingStatusChecks);
                    Assert.AreEqual(1, concurrent.BackupCalls);
                    Assert.AreEqual(1, concurrent.MigrationCalls);
                    Console.WriteLine($"Concurrent startup: both hosts saw v{before.AppliedVersions[^1]}, "
                        + $"one backup was created, and migration v{latest} ran once.");
                }
                var status = await new DatabaseStatusService(factory, engine.Catalog).GetStatusAsync(target, token);
                if (phase == StartupPhase.BackupBlocked)
                {
                    Assert.AreEqual(DatabaseSchemaState.MigrationRequired, status.State);
                    CollectionAssert.AreEqual(before.AppliedVersions.ToArray(), status.AppliedVersions.ToArray());
                    Assert.IsTrue(File.Exists(backups));
                    return;
                }

                Assert.AreEqual(DatabaseSchemaState.Current, status.State);
                CollectionAssert.AreEqual(engine.Catalog.Versions.ToArray(), status.AppliedVersions.ToArray());
                Assert.IsTrue(status.PendingVersions.IsEmpty);
                var persisted = await host.Services.GetRequiredService<ICompanyRepository>().GetAsync(company, token);
                Assert.IsNotNull(persisted);
                Assert.AreEqual("Startup test company", persisted.Company.DisplayName);

                var backup = Directory.EnumerateFileSystemEntries(backups).Single();
                var digest = SHA256.HashData(await File.ReadAllBytesAsync(backup, token));
                if (phase == StartupPhase.AlreadyCurrent)
                {
                    Assert.AreEqual(existingBackup, backup);
                    CollectionAssert.AreEqual(existingDigest, digest);
                    Console.WriteLine($"Schema v{latest} restart: existing backup unchanged, no backup or migration calls.");
                    return;
                }
                existingBackup = backup;
                existingDigest = digest;
                Assert.IsTrue(new FileInfo(backup).Length > 0);
                Assert.AreEqual(type switch
                {
                    DatabaseType.SqlServer => ".json",
                    DatabaseType.PostgreSql => ".dump",
                    _ => ".sql"
                }, Path.GetExtension(backup));
                if (type == DatabaseType.SqlServer)
                {
                    using var receipt = JsonDocument.Parse(await File.ReadAllTextAsync(backup, token));
                    var serverBackup = receipt.RootElement.GetProperty("BackupFile").GetString();
                    Assert.IsNotNull(serverBackup);
                    Assert.IsTrue(new FileInfo(serverBackup).Length > 0);
                    Assert.AreEqual(Path.GetFileNameWithoutExtension(backup) + ".bak", Path.GetFileName(serverBackup));
                    try
                    {
                        if (verifyBackup is not null) await verifyBackup(serverBackup);
                    }
                    finally
                    {
                        File.Delete(serverBackup);
                    }
                }
                else if (type == DatabaseType.MySql)
                {
                    var dump = await File.ReadAllTextAsync(backup, token);
                    StringAssert.Contains(dump, "Startup test company");
                }
                if (type != DatabaseType.SqlServer && verifyBackup is not null) await verifyBackup(backup);
            });
            await Task.WhenAll(primaryStart, competingStart);
            if (phase == StartupPhase.BackupBlocked) File.Delete(backups);
        }
    }

    private static Task VerifyCompetingStartAsync(IHost host) => HostExecution.RunAsync(host, async token =>
    {
        await host.Services.GetRequiredService<DatabaseAutoUpdateStartup>().WaitForCompletionAsync(token);
        var observed = host.Services.GetRequiredService<ObservedDatabase>();
        Assert.AreEqual(1, observed.MaintenanceCalls);
        Assert.AreEqual(1, observed.CompletedServerUpdates);
    });

    private enum StartupPhase { BackupBlocked, Update, AlreadyCurrent }

    private sealed class ConcurrentStartup(IDatabaseMigrationEngine engine, IServerDatabaseBackup backup, long pendingVersion)
        : IDatabaseMigrationEngineFactory, IDatabaseMigrationEngine, IServerDatabaseBackup
    {
        private readonly TaskCompletionSource _bothInspected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _pendingStatusChecks;
        private int _backupCalls;
        private int _migrationCalls;
        public int PendingStatusChecks => Volatile.Read(ref _pendingStatusChecks);
        public int BackupCalls => Volatile.Read(ref _backupCalls);
        public int MigrationCalls => Volatile.Read(ref _migrationCalls);
        public DatabaseMigrationCatalog Catalog => engine.Catalog;
        public IDatabaseMigrationEngine GetEngine(DatabaseType type) => this;

        public async Task RendezvousAsync(DatabaseMigrationStatus status, CancellationToken token)
        {
            Assert.AreEqual(DatabaseSchemaState.MigrationRequired, status.State);
            CollectionAssert.AreEqual(new[] { pendingVersion }, status.PendingVersions.ToArray());
            if (Interlocked.Increment(ref _pendingStatusChecks) == 2) _bothInspected.TrySetResult();
            // Both hosts must read the old schema before either can attempt the update.
            await _bothInspected.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
        }

        public async Task CreateAsync(DatabaseTarget target, string destinationBase, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _backupCalls);
            await backup.CreateAsync(target, destinationBase, cancellationToken);
        }

        public void MigrateUp(DatabaseTarget target, long version)
        {
            Assert.AreEqual(pendingVersion, version);
            Interlocked.Increment(ref _migrationCalls);
            engine.MigrateUp(target, version);
        }
    }

    private sealed class ObservedDatabase(CommunicationDatabase database, ConcurrentStartup? concurrent) : ICommunicationDatabase
    {
        private int _statusChecks;
        private int _maintenanceCalls;
        private int _completedServerUpdates;
        public int StatusChecks => Volatile.Read(ref _statusChecks);
        public int MaintenanceCalls => Volatile.Read(ref _maintenanceCalls);
        public int CompletedServerUpdates => Volatile.Read(ref _completedServerUpdates);

        public async Task<DatabaseMigrationStatus> GetStatusAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _statusChecks);
            var status = await database.GetStatusAsync(cancellationToken);
            if (concurrent is not null) await concurrent.RendezvousAsync(status, cancellationToken);
            return status;
        }

        public Task<DatabaseMigrationStatus> CreateAndMigrateAsync(IProgress<DatabaseMigrationProgress>? progress, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _maintenanceCalls);
            return database.CreateAndMigrateAsync(progress, cancellationToken);
        }

        public Task<DatabaseMigrationStatus> MigrateAsync(bool approveEmpty, IProgress<DatabaseMigrationProgress>? progress, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _maintenanceCalls);
            return database.MigrateAsync(approveEmpty, progress, cancellationToken);
        }

        public async Task<DatabaseMigrationStatus> MigrateServerWithBackupAsync(string destinationBase, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _maintenanceCalls);
            var status = await database.MigrateServerWithBackupAsync(destinationBase, cancellationToken);
            if (status.State == DatabaseSchemaState.Current) Interlocked.Increment(ref _completedServerUpdates);
            return status;
        }

        public Task BackupSqliteAsync(string destinationFile, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _maintenanceCalls);
            return database.BackupSqliteAsync(destinationFile, cancellationToken);
        }

        public Task RestoreSqliteNewAsync(string backupFile, CancellationToken cancellationToken) =>
            database.RestoreSqliteNewAsync(backupFile, cancellationToken);
    }

    private static string CreateCandidate(DatabaseType type, string connectionString)
    {
        switch (type)
        {
            case DatabaseType.SqlServer:
                var sql = new SqlConnectionStringBuilder(connectionString);
                sql.InitialCatalog += "_startup";
                return sql.ConnectionString;
            case DatabaseType.PostgreSql:
                var postgres = new NpgsqlConnectionStringBuilder(connectionString);
                postgres.Database += "_startup";
                return postgres.ConnectionString;
            case DatabaseType.MySql:
                var mysql = new MySqlConnectionStringBuilder(connectionString);
                mysql.Database += "_startup";
                return mysql.ConnectionString;
            default:
                throw new ArgumentOutOfRangeException(nameof(type));
        }
    }
}
