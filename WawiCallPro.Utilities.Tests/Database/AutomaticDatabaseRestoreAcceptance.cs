using System.Data.Common;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using MySqlConnector;
using Npgsql;
using WawiCallPro.Database;
using WawiCallPro.Database.Repositories;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.Utilities.Tests;

/// <summary>Restores the artifact from the actual startup service on a disposable native server.</summary>
public static class AutomaticDatabaseRestoreAcceptance
{
    public static Task RunAsync(DatabaseType type, string connectionString, string directory,
        string mysqlBin, string postgresBin, string provider) =>
        RunAsync(type, connectionString, directory, mysqlBin, postgresBin, provider, interruptBackup: false);

    public static async Task RunAsync(DatabaseType type, string connectionString, string directory,
        string mysqlBin, string postgresBin, string provider, bool interruptBackup)
        => await RunAsync(type, connectionString, directory, mysqlBin, postgresBin, provider, interruptBackup, interruptWrite: false);

    public static async Task RunAsync(DatabaseType type, string connectionString, string directory,
        string mysqlBin, string postgresBin, string provider, bool interruptBackup, bool interruptWrite)
    {
        var factory = new DatabaseFactory();
        var engine = new FluentMigratorEngine(type);
        var status = new DatabaseStatusService(factory, engine.Catalog);
        var restoreName = "wcp_restore_" + Guid.NewGuid().ToString("N");
        var restored = CreateRestoreTarget(type, connectionString, restoreName);
        Snapshot? before = null;
        DatabaseTarget? source = null;

        await DatabaseAutoUpdateServerAcceptance.RunAsync(type, connectionString, directory, async target =>
        {
            source = target;
            await SeedAsync(target, factory, new DatabaseMigrationCatalog(engine.Catalog.Versions.SkipLast(1)));
            if (interruptWrite) await SeedBackupPayloadAsync(target, factory);
            before = await Snapshot.ReadAsync(target, factory);
        }, async backup =>
        {
            Assert.IsNotNull(source);
            Assert.IsNotNull(before);
            await using var maintenance = CreateMaintenanceConnection(type, connectionString);
            await maintenance.OpenAsync();
            var name = Quote(type, restoreName);
            var restoreOwned = false;
            try
            {
                if (type == DatabaseType.SqlServer)
                {
                    Assert.IsNull(await maintenance.ExecuteScalarAsync<int?>("SELECT DB_ID(@restoreName)", new { restoreName }));
                    var files = (await maintenance.QueryAsync<BackupFile>(
                        "RESTORE FILELISTONLY FROM DISK=@backup", new { backup })).ToArray();
                    Assert.IsTrue(files.Length > 0);
                    var parameters = new DynamicParameters(new { backup });
                    var moves = new List<string>();
                    foreach (var file in files)
                    {
                        Assert.IsTrue(file.Type is "D" or "L");
                        var index = moves.Count;
                        var path = Path.Combine(directory, restoreName + "-" + index + (file.Type == "L" ? ".ldf" : ".mdf"));
                        Assert.IsFalse(File.Exists(path));
                        parameters.Add("logical" + index, file.LogicalName);
                        parameters.Add("path" + index, path);
                        moves.Add($"MOVE @logical{index} TO @path{index}");
                    }
                    restoreOwned = true;
                    await maintenance.ExecuteAsync("RESTORE DATABASE " + name
                        + " FROM DISK=@backup WITH CHECKSUM,RECOVERY," + string.Join(',', moves), parameters, commandTimeout: 60);
                }
                else
                {
                    await new DatabaseProvisioner(factory).CreateAsync(restored);
                    restoreOwned = true;
                    await ImportAsync(type, connectionString, restoreName, backup, mysqlBin, postgresBin, provider);
                }

                var restoredStatus = await status.GetStatusAsync(restored);
                Assert.AreEqual(DatabaseSchemaState.MigrationRequired, restoredStatus.State);
                CollectionAssert.AreEqual(engine.Catalog.Versions.SkipLast(1).ToArray(), restoredStatus.AppliedVersions.ToArray());
                CollectionAssert.AreEqual(new[] { engine.Catalog.Versions[^1] }, restoredStatus.PendingVersions.ToArray());
                Assert.AreEqual(DatabaseSchemaState.Current, (await status.GetStatusAsync(source)).State);
                var after = await Snapshot.ReadAsync(restored, factory);
                Assert.IsTrue(before.Schema.SequenceEqual(after.Schema),
                    $"Schema entries differ. Before only: {string.Join("; ", before.Schema.Except(after.Schema).Take(3))}. "
                    + $"After only: {string.Join("; ", after.Schema.Except(before.Schema).Take(3))}.");
                CollectionAssert.AreEquivalent(before.Rows.Keys.ToArray(), after.Rows.Keys.ToArray(), "Table sets differ.");
                foreach (var (table, rows) in before.Rows)
                    CollectionAssert.AreEqual(rows, after.Rows[table], "Restored data differ in " + table);
                Console.WriteLine($"{provider}: restored v{restoredStatus.AppliedVersions[^1]} into a separate database. "
                    + $"{after.Rows.Count} tables, {after.Schema.Length} schema entries and {after.Rows.Values.Sum(rows => rows.Length)} rows match.");

                var migratedStatus = await new DatabaseMigrator(factory, engine).MigrateAsync(restored);
                Assert.AreEqual(DatabaseSchemaState.Current, migratedStatus.State);
                CollectionAssert.AreEqual(engine.Catalog.Versions.ToArray(), migratedStatus.AppliedVersions.ToArray());
                Assert.IsTrue(migratedStatus.PendingVersions.IsEmpty);

                var migrated = await Snapshot.ReadAsync(restored, factory);
                var upgradedSource = await Snapshot.ReadAsync(source, factory);
                CollectionAssert.AreEqual(upgradedSource.Schema, migrated.Schema, "Remigrated schema differs from the upgraded source.");
                CollectionAssert.AreEquivalent(after.Rows.Keys.ToArray(), migrated.Rows.Keys.ToArray(), "Table sets differ after remigration.");
                var versionTable = after.Rows.Keys.Single(table => table.Equals("VersionInfo", StringComparison.OrdinalIgnoreCase));
                var preservedRows = 0;
                foreach (var (table, rows) in after.Rows)
                {
                    if (table == versionTable)
                    {
                        Assert.AreEqual(rows.Length + 1, migrated.Rows[table].Length);
                        CollectionAssert.IsSubsetOf(rows, migrated.Rows[table], "Existing migration history changed.");
                        continue;
                    }
                    CollectionAssert.AreEqual(rows, migrated.Rows[table], "Data differ after remigration in " + table);
                    preservedRows += rows.Length;
                }
                Console.WriteLine($"{provider}: remigrated v{restoredStatus.AppliedVersions[^1]} to v{migratedStatus.AppliedVersions[^1]}. "
                    + $"Schema matches the upgraded source, {preservedRows} data rows and all prior migration records are unchanged.");
            }
            finally
            {
                if (restoreOwned)
                {
                    var drop = type == DatabaseType.SqlServer
                        ? "IF DB_ID(@restoreName) IS NOT NULL DROP DATABASE " + name
                        : "DROP DATABASE " + name;
                    await maintenance.ExecuteAsync(drop, new { restoreName }, commandTimeout: 60);
                }
            }
        }, separateProcesses: true, interruptBackup, interruptWrite);
    }

    private const string PayloadTable = "wcp_backup_payload";

    private static async Task SeedBackupPayloadAsync(DatabaseTarget target, DatabaseFactory factory)
    {
        await using var db = factory.CreateConnection(target);
        await db.OpenAsync();
        var type = target.Type switch
        {
            DatabaseType.SqlServer => "varbinary(max)",
            DatabaseType.PostgreSql => "bytea",
            _ => "longblob"
        };
        var schema = target.Type == DatabaseType.SqlServer ? "dbo." : target.Type == DatabaseType.PostgreSql ? "public." : "";
        var table = schema + PayloadTable;
        await db.ExecuteAsync($"CREATE TABLE {table} (id int NOT NULL PRIMARY KEY, payload {type} NOT NULL)");
        await db.ExecuteAsync($"INSERT INTO {table} (id,payload) VALUES (0,@payload)",
            new { payload = RandomNumberGenerator.GetBytes(256 * 1024) });
        for (var offset = 1; offset < 512; offset *= 2)
            await db.ExecuteAsync($"INSERT INTO {table} (id,payload) SELECT id+@offset,payload FROM {table}",
                new { offset }, commandTimeout: 60);
    }

    private static async Task SeedAsync(DatabaseTarget target, DatabaseFactory factory, DatabaseMigrationCatalog catalog)
    {
        var schema = new FixtureSchema(target, catalog);
        var context = new DatabaseRepositoryContext(schema, factory, schema, new DatabaseMigrationLock());
        var time = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero).AddTicks(123);
        var company = new CompanyKey(LexwareProductLine.FinOffice, "restore-test", "1");
        await new DapperCompanyRepository(context).WriteAsync(new(new(company, "Firma Ä 电话"), null, time));
        var party = new Party
        {
            Key = new(company, PartyKind.Customer, "0001"),
            DisplayName = "Kundin Ä 电话",
            Addresses = [new() { ExternalId = "1", Kind = AddressKind.Billing, Street = "Straße",
                Phones = [new("030 1234567", PhoneKind.Telephone, new("address", "1", "phone"), "+49301234567")] }]
        };
        await new DapperPartyCacheRepository(context).ReplaceAsync(new(company, 0, [party], time, "test", "DE/test"));
        var call = new CallSnapshot
        {
            Id = Guid.NewGuid(), Revision = 0, Company = company, Direction = CallDirection.Incoming, State = CallState.Ringing,
            StartedAtUtc = time, StateChangedAtUtc = time, LocalAddress = new(NumberPresentation.Unknown),
            RemoteAddress = new(NumberPresentation.Available, "030 1234567", "+49301234567")
        };
        await new DapperCallRepository(context).WriteAsync(new(call, null,
            [new(party.Key, party.DisplayName, "0001", true)], [new(Guid.NewGuid(), call.Id, 1, time, "call.ringing", call.State)],
            new(Guid.NewGuid(), "Restore-PC", "Test")));
        await new DapperCallNoteRepository(context).WriteAsync(new(call.Id, Guid.NewGuid(), "Zeile 1\r\nStraße 电话", null, time));
        await new DapperRecordingRepository(context).WriteAsync(new(
            new(Guid.NewGuid(), call.Id, "2026/12/test.wav", "wav", TimeSpan.FromTicks(1234567), RecordingAvailability.Missing), null, time));
    }

    private static DatabaseTarget CreateRestoreTarget(DatabaseType type, string connectionString, string restoreName)
    {
        var restored = type switch
        {
            DatabaseType.SqlServer => new SqlConnectionStringBuilder(connectionString) { InitialCatalog = restoreName, Pooling = false }.ConnectionString,
            DatabaseType.PostgreSql => new NpgsqlConnectionStringBuilder(connectionString) { Database = restoreName, Pooling = false }.ConnectionString,
            DatabaseType.MySql => new MySqlConnectionStringBuilder(connectionString) { Database = restoreName, Pooling = false }.ConnectionString,
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
        return DatabaseTarget.Server(type, restored);
    }

    private static DbConnection CreateMaintenanceConnection(DatabaseType type, string connectionString) => type switch
    {
        DatabaseType.SqlServer => new SqlConnection(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString),
        DatabaseType.PostgreSql => new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" }.ConnectionString),
        DatabaseType.MySql => new MySqlConnection(new MySqlConnectionStringBuilder(connectionString) { Database = "" }.ConnectionString),
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static async Task ImportAsync(DatabaseType type, string connectionString, string name, string backup,
        string mysqlBin, string postgresBin, string provider)
    {
        var postgres = type == DatabaseType.PostgreSql;
        var executable = postgres ? Path.Combine(postgresBin, "pg_restore.exe")
            : Path.Combine(mysqlBin, provider == "MariaDB" ? "mariadb.exe" : "mysql.exe");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = !postgres, RedirectStandardOutput = true, RedirectStandardError = true
        };
        if (postgres)
        {
            var settings = new NpgsqlConnectionStringBuilder(connectionString);
            Assert.AreEqual("127.0.0.1", settings.Host);
            start.Environment["PGPASSWORD"] = settings.Password;
            start.Environment["PGSSLMODE"] = "disable";
            foreach (var argument in new[] { "--no-password", "--single-transaction", "--exit-on-error",
                         "--host=" + settings.Host, "--port=" + settings.Port, "--username=" + settings.Username, "--dbname=" + name, backup })
                start.ArgumentList.Add(argument);
        }
        else
        {
            var settings = new MySqlConnectionStringBuilder(connectionString);
            Assert.AreEqual("127.0.0.1", settings.Server);
            start.Environment["MYSQL_PWD"] = settings.Password;
            foreach (var argument in new[] { "--no-defaults", "--protocol=TCP", "--binary-mode", "--default-character-set=utf8mb4",
                         "--host=" + settings.Server, "--port=" + settings.Port, "--user=" + settings.UserID, "--database=" + name })
                start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            if (!postgres)
            {
                await using var input = File.OpenRead(backup);
                await input.CopyToAsync(process.StandardInput.BaseStream, timeout.Token);
                process.StandardInput.Close();
            }
            await process.WaitForExitAsync(timeout.Token);
            await output;
            _ = await error;
            Assert.AreEqual(0, process.ExitCode, $"{provider} restore returned a nonzero exit code.");
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    private static string Quote(DatabaseType type, string name) => type switch
    {
        DatabaseType.SqlServer => "[" + name.Replace("]", "]]") + "]",
        DatabaseType.MySql => "`" + name.Replace("`", "``") + "`",
        _ => "\"" + name.Replace("\"", "\"\"") + "\""
    };

    private sealed class BackupFile
    {
        public string LogicalName { get; set; } = "";
        public string Type { get; set; } = "";
    }

    private sealed class FixtureSchema(DatabaseTarget target, DatabaseMigrationCatalog catalog)
        : IDatabaseTargetSource, IDatabaseMigrationEngineFactory, IDatabaseMigrationEngine
    {
        public DatabaseMigrationCatalog Catalog => catalog;
        public DatabaseTarget GetTarget() => target;
        public IDatabaseMigrationEngine GetEngine(DatabaseType type) => this;
        public void MigrateUp(DatabaseTarget target, long version) => throw new NotSupportedException();
    }

    private sealed record Snapshot(string[] Schema, Dictionary<string, string[]> Rows)
    {
        public static async Task<Snapshot> ReadAsync(DatabaseTarget target, DatabaseFactory factory)
        {
            await using var db = factory.CreateConnection(target, readOnly: true);
            await db.OpenAsync();
            var schemaName = target.Type switch
            {
                DatabaseType.SqlServer => "dbo",
                DatabaseType.PostgreSql => "public",
                _ => db.Database
            };
            var filter = new { schemaName };
            var tables = await db.QueryAsync<string>("""
                SELECT table_name FROM information_schema.tables
                WHERE table_schema=@schemaName AND table_type='BASE TABLE'
                """, filter);
            var schema = new List<string>();
            var rows = new Dictionary<string, string[]>();
            foreach (var table in tables)
            {
                var qualified = Quote(target.Type, schemaName) + "." + Quote(target.Type, table);
                rows.Add(table, table == PayloadTable
                    ? await ReadPayloadDigestsAsync(db, qualified)
                    : await ReadRowsAsync(db, "SELECT * FROM " + qualified));
                if (target.Type == DatabaseType.MySql)
                    schema.AddRange(await ReadRowsAsync(db, "SHOW CREATE TABLE " + qualified));
            }
            if (target.Type != DatabaseType.MySql)
            {
                schema.AddRange(await ReadRowsAsync(db, """
                    SELECT table_name, ordinal_position, column_name, data_type, is_nullable, column_default,
                        character_maximum_length, numeric_precision, numeric_scale, datetime_precision, collation_name
                    FROM information_schema.columns WHERE table_schema=@schemaName
                    """, filter));
                schema.AddRange(await ReadRowsAsync(db, target.Type == DatabaseType.PostgreSql ? PostgresSchema : SqlServerSchema, filter));
            }
            return new Snapshot(schema.Order(StringComparer.Ordinal).ToArray(), rows);
        }

        private static async Task<string[]> ReadPayloadDigestsAsync(DbConnection connection, string table)
        {
            var digests = new List<string>();
            var ids = await connection.QueryAsync<int>("SELECT id FROM " + table + " ORDER BY id");
            foreach (var group in ids.Chunk(16))
            {
                var blobs = await connection.QueryAsync<byte[]>(
                    $"SELECT payload FROM {table} WHERE id >= @first AND id <= @last ORDER BY id",
                    new { first = group[0], last = group[^1] });
                digests.AddRange(blobs.Zip(group, (blob, id) => $"{id}:{Convert.ToHexString(SHA256.HashData(blob))}"));
            }
            Assert.AreEqual(512, digests.Count);
            return digests.ToArray();
        }

        private static async Task<string[]> ReadRowsAsync(DbConnection connection, string sql, object? parameters = null) =>
            (await connection.QueryAsync(sql, parameters))
                .Select(row => JsonSerializer.Serialize(((IDictionary<string, object?>)row).Values.ToArray()))
                .Order(StringComparer.Ordinal).ToArray();

        private const string PostgresSchema = """
            SELECT 'constraint', c.relname, k.conname, pg_get_constraintdef(k.oid, true)
            FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid
            JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schemaName
            UNION ALL
            SELECT 'index', tablename, indexname, indexdef FROM pg_indexes WHERE schemaname=@schemaName
            """;

        private const string SqlServerSchema = """
            SELECT 'index' AS kind, t.name AS table_name, i.name, c.name AS column_name, ic.key_ordinal AS ordinal,
                CONCAT(i.type, ':', i.is_unique, ':', i.is_primary_key, ':', i.is_unique_constraint, ':',
                    ic.is_descending_key, ':', ic.is_included_column, ':', i.filter_definition) AS definition
            FROM sys.tables t JOIN sys.indexes i ON t.object_id=i.object_id
            JOIN sys.index_columns ic ON i.object_id=ic.object_id AND i.index_id=ic.index_id
            JOIN sys.columns c ON ic.object_id=c.object_id AND ic.column_id=c.column_id
            WHERE SCHEMA_NAME(t.schema_id)=@schemaName
            UNION ALL
            SELECT 'check', OBJECT_NAME(parent_object_id), name, NULL, 0, definition
            FROM sys.check_constraints WHERE SCHEMA_NAME(schema_id)=@schemaName
            UNION ALL
            SELECT 'foreign', OBJECT_NAME(k.parent_object_id), k.name, COL_NAME(k.parent_object_id, f.parent_column_id),
                f.constraint_column_id, CONCAT(OBJECT_NAME(k.referenced_object_id), '.', COL_NAME(k.referenced_object_id,
                    f.referenced_column_id), ':', k.delete_referential_action, ':', k.update_referential_action)
            FROM sys.foreign_keys k JOIN sys.foreign_key_columns f ON k.object_id=f.constraint_object_id
            WHERE SCHEMA_NAME(k.schema_id)=@schemaName
            """;
    }
}
