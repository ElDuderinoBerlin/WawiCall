using System.Reflection;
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
        foreach (var blocked in new[] { true, false })
        {
            var host = WawiCallHost.CreateBuilder(Assembly.GetExecutingAssembly()).ConfigureServices(services =>
            {
                services.AddSingleton(new ConfigurationLocation(profile));
                services.AddSingleton<IUiDispatcher, InlineUiDispatcher>();
                services.AddSingleton<DatabaseAutoUpdateStartup>();
                services.AddHostedService(provider => provider.GetRequiredService<DatabaseAutoUpdateStartup>());
            }).Build();
            if (blocked)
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

            await HostExecution.RunAsync(host, async token =>
            {
                await host.Services.GetRequiredService<DatabaseAutoUpdateStartup>().WaitForCompletionAsync(token);
                var status = await host.Services.GetRequiredService<ICommunicationDatabase>().GetStatusAsync(token);
                if (blocked)
                {
                    Assert.AreEqual(DatabaseSchemaState.MigrationRequired, status.State);
                    CollectionAssert.AreEqual(before.AppliedVersions.ToArray(), status.AppliedVersions.ToArray());
                    Assert.IsTrue(File.Exists(backups));
                    return;
                }

                Assert.AreEqual(DatabaseSchemaState.Current, status.State);
                Assert.AreEqual(latest, status.AppliedVersions[^1]);
                var persisted = await host.Services.GetRequiredService<ICompanyRepository>().GetAsync(company, token);
                Assert.IsNotNull(persisted);
                Assert.AreEqual("Startup test company", persisted.Company.DisplayName);

                var backup = Directory.GetFiles(backups).Single();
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
            if (blocked) File.Delete(backups);
        }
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
