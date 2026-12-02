using Dapper;
using Npgsql;
using WawiCallPro.Database.Repositories;

namespace WawiCallPro.Database.Tests;

[TestClass]
public sealed class ConcurrencyRetryTests
{
    [TestMethod]
    [DataRow("40001", true)] // serialization_failure
    [DataRow("40P01", true)] // deadlock_detected
    [DataRow("23505", false)] // unique_violation stays a regular repository error
    [DataRow("42501", false)] // insufficient_privilege stays access denied
    public void OnlySerializationVictimsAreRetried(string sqlState, bool retried)
    {
        var error = new PostgresException("synthetic", "ERROR", "ERROR", sqlState);
        Assert.AreEqual(retried, DatabaseRepositoryContext.IsConcurrencyConflict(error));
    }

    [TestMethod]
    [DataRow(1, 2, true)]
    [DataRow(4, 4, false)]
    public async Task EachAttemptRollsBackBeforeTheNextAndRetryCountIsBounded(int failures, int expectedAttempts, bool succeeds)
    {
        var root = Directory.CreateTempSubdirectory("wcp-db-retry-");
        try
        {
            var target = DatabaseTarget.Sqlite(Path.Combine(root.FullName, "retry.db"));
            var factory = new DatabaseFactory();
            var receipt = await new DatabaseProvisioner(factory).CreateAsync(target);
            await new DatabaseMigrator(factory, new FluentMigratorEngine(target.Type)).MigrateAsync(target, creation: receipt);
            await using var db = factory.CreateConnection(target);
            await db.OpenAsync();
            await db.ExecuteAsync("CREATE TABLE retry_probe (id INTEGER NOT NULL PRIMARY KEY)");
            var context = new DatabaseRepositoryContext(target, factory);
            var attempts = 0;
            var write = context.RunAsync(true, async session =>
            {
                await session.ExecuteAsync("INSERT INTO retry_probe (id) VALUES (1)");
                if (++attempts <= failures) throw new PostgresException("fixture", "ERROR", "ERROR", "40001");
                return true;
            }, CancellationToken.None);
            if (succeeds) Assert.IsTrue(await write);
            else await Assert.ThrowsExactlyAsync<DatabaseOperationException>(() => write);

            Assert.AreEqual(expectedAttempts, attempts);
            Assert.AreEqual(succeeds ? 1L : 0L, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM retry_probe"));
        }
        finally { root.Delete(recursive: true); }
    }

    public static async Task VerifyPostgresCommitAsync(DatabaseTarget target)
    {
        var factory = new DatabaseFactory();
        await using var db = factory.CreateConnection(target);
        await db.OpenAsync();
        var table = DatabaseSql.Table(target.Type, "retry_commit_probe");
        var sequence = DatabaseSql.Table(target.Type, "retry_commit_sequence");
        var function = DatabaseSql.Table(target.Type, "retry_commit_trigger");
        await db.ExecuteAsync($"CREATE TABLE {table} (id integer PRIMARY KEY); CREATE SEQUENCE {sequence};");
        try
        {
            // The deferred trigger only runs during COMMIT. nextval survives the rolled-back first attempt.
            await db.ExecuteAsync($"""
                CREATE FUNCTION {function}() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW.id = 1 AND nextval('{sequence}') = 1 THEN
                        RAISE EXCEPTION 'retry fixture' USING ERRCODE = '40001';
                    ELSIF NEW.id = 2 THEN
                        RAISE EXCEPTION 'non-retry fixture' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END; $$;
                CREATE CONSTRAINT TRIGGER retry_on_commit AFTER INSERT ON {table}
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION {function}();
                """);
            var context = new DatabaseRepositoryContext(target, factory);
            var attempts = 0;
            Task<int> WriteAsync(int id) => context.RunAsync(true, async session =>
            {
                await session.ExecuteAsync($"INSERT INTO {table} (id) VALUES (@id)", new { id });
                return ++attempts;
            }, CancellationToken.None);

            Assert.AreEqual(2, await WriteAsync(1));
            var rejected = await Assert.ThrowsExactlyAsync<DatabaseOperationException>(() => WriteAsync(2));
            Assert.AreEqual(DatabaseErrorCode.CommitUncertain, rejected.Code);
            Assert.AreEqual(3, attempts);
            Assert.AreEqual(1L, await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM {table}"));
        }
        finally { await db.ExecuteAsync($"DROP TABLE {table}; DROP FUNCTION IF EXISTS {function}(); DROP SEQUENCE {sequence};"); }
    }
}
