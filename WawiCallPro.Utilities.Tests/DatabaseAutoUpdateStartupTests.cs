using System.Reflection;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WawiCallPro.Core.Threading;
using WawiCallPro.Database;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Hosting;
using WawiCallPro.Utilities.Operations;
using WawiCallPro.Utilities.Persistence;

namespace WawiCallPro.Utilities.Tests;

[TestClass]
public sealed class DatabaseAutoUpdateStartupTests
{
    [TestMethod]
    public Task AutomaticallyBacksUpAndUpdatesAnOwnedDatabaseOnlyOnce() => WithDatabaseAsync(async (services, root) =>
    {
        var call = await SeedPreviousSchemaAsync(services, root);
        var database = services.GetRequiredService<ICommunicationDatabase>();
        await RunStartupAsync(services);
        Assert.AreEqual(DatabaseSchemaState.Current, (await database.GetStatusAsync()).State);
        Assert.AreEqual(call, (await services.GetRequiredService<ICallHistoryService>().GetCallAsync(call.Id))?.Call);
        var backup = Directory.GetFiles(Path.Combine(root, "backups"), "*.db").Single();
        await using (var snapshot = OpenSqlite(backup, SqliteOpenMode.ReadOnly))
        {
            Assert.AreEqual(15, await snapshot.ExecuteScalarAsync<int>("SELECT MAX(Version) FROM VersionInfo"));
            Assert.AreEqual(1, await snapshot.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM phonecalls"));
        }
        await RunStartupAsync(services);
        Assert.AreEqual(backup, Directory.GetFiles(Path.Combine(root, "backups"), "*.db").Single());
    });

    [TestMethod]
    public Task AutoUpdateDoesNotCreateAMissingDatabase() => WithDatabaseAsync(async (services, root) =>
    {
        await RunStartupAsync(services);
        Assert.AreEqual(DatabaseSchemaState.MissingDatabase, (await services.GetRequiredService<ICommunicationDatabase>().GetStatusAsync()).State);
        Assert.IsFalse(File.Exists(Path.Combine(root, "communications.db")));
        Assert.IsFalse(Directory.Exists(Path.Combine(root, "backups")));
    });

    [TestMethod]
    public Task AutoUpdateLeavesForeignDatabasesUntouched() => WithDatabaseAsync(async (services, root) =>
    {
        Directory.CreateDirectory(root);
        await using var source = OpenSqlite(Path.Combine(root, "communications.db"), SqliteOpenMode.ReadWriteCreate);
        await source.ExecuteAsync("CREATE TABLE unrelated (id INTEGER PRIMARY KEY); INSERT INTO unrelated VALUES (1);");
        await RunStartupAsync(services);
        Assert.AreEqual(DatabaseSchemaState.ForeignDatabase, (await services.GetRequiredService<ICommunicationDatabase>().GetStatusAsync()).State);
        Assert.AreEqual(1, await source.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM unrelated"));
        Assert.IsFalse(Directory.Exists(Path.Combine(root, "backups")));
    });

    [TestMethod]
    public Task AutoUpdateRequiresASuccessfulBackupBeforeMigrating() => WithDatabaseAsync(async (services, root) =>
    {
        await SeedPreviousSchemaAsync(services, root);
        await File.WriteAllTextAsync(Path.Combine(root, "backups"), "prevent backup directory creation");
        await RunStartupAsync(services);
        Assert.AreEqual(DatabaseSchemaState.MigrationRequired, (await services.GetRequiredService<ICommunicationDatabase>().GetStatusAsync()).State);
        await using var source = OpenSqlite(Path.Combine(root, "communications.db"), SqliteOpenMode.ReadOnly);
        Assert.AreEqual(1, await source.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM phonecalls"));
    });

    private static async Task<CallSnapshot> SeedPreviousSchemaAsync(IServiceProvider services, string root)
    {
        await services.GetRequiredService<ICommunicationDatabase>().CreateAndMigrateAsync();
        var now = DateTimeOffset.UtcNow;
        var call = await services.GetRequiredService<ICallJournal>().BeginAsync(new CallSnapshot
        {
            Id = Guid.NewGuid(), Revision = 0, State = CallState.Created, Direction = CallDirection.Incoming,
            LocalAddress = new(NumberPresentation.Unknown), RemoteAddress = new(NumberPresentation.Withheld),
            StartedAtUtc = now, StateChangedAtUtc = now
        });
        await using var connection = OpenSqlite(Path.Combine(root, "communications.db"), SqliteOpenMode.ReadWrite);
        await connection.ExecuteAsync("DROP INDEX ix_phonecalls_workstation_state; DELETE FROM VersionInfo WHERE Version = @version;",
            new { version = 16 });
        return call;
    }

    private static async Task RunStartupAsync(IServiceProvider services)
    {
        using var service = new DatabaseAutoUpdateStartup(services.GetRequiredService<ICommunicationDatabase>(),
            services.GetRequiredService<ApplicationConfigurationService>(), services.GetRequiredService<ApplicationPaths>(),
            services.GetRequiredService<ActiveDatabaseReady>(), TimeProvider.System, NullLogger<DatabaseAutoUpdateStartup>.Instance);
        await service.StartAsync(default);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await service.WaitForCompletionAsync(timeout.Token); }
        finally { await service.StopAsync(default); }
    }

    private static SqliteConnection OpenSqlite(string path, SqliteOpenMode mode) =>
        new(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());

    private static async Task WithDatabaseAsync(Func<IServiceProvider, string, Task> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "WawiCallPro-auto-update-" + Guid.NewGuid().ToString("N"));
        var host = WawiCallHost.CreateBuilder(Assembly.GetExecutingAssembly()).ConfigureServices(services =>
        {
            services.AddSingleton<IUiDispatcher, InlineUiDispatcher>();
            services.AddSingleton(new ConfigurationLocation(root));
        }).Build();
        try { await HostExecution.RunAsync(host, _ => test(host.Services, root)); }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
