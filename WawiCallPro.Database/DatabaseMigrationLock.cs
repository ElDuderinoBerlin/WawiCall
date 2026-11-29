using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Data.SqlClient;
using MySqlConnector;
using Npgsql;

namespace WawiCallPro.Database;

public interface IDatabaseMigrationLease : IAsyncDisposable
{
    Task EnsureHeldAsync(CancellationToken cancellationToken = default);
}

public interface IDatabaseMigrationLock
{
    Task<IDatabaseMigrationLease> AcquireAsync(DatabaseTarget target, TimeSpan timeout, CancellationToken cancellationToken = default);

    Task<IDatabaseMigrationLease> AcquireSharedAsync(DatabaseTarget target, TimeSpan timeout, CancellationToken cancellationToken = default) =>
        AcquireAsync(target, timeout, cancellationToken);
}

/// <summary>Cooperating-process gate for repository operations and exclusive maintenance.</summary>
public sealed class DatabaseMigrationLock : IDatabaseMigrationLock
{
    private const long PostgresKey = 0x5743504D49475241;
    private const string Resource = "WawiCallPro.Migrations";

    private const int MySqlSharedSlots = 64;

    public Task<IDatabaseMigrationLease> AcquireAsync(DatabaseTarget target, TimeSpan timeout, CancellationToken cancellationToken = default) =>
        AcquireCoreAsync(target, timeout, shared: false, cancellationToken);

    public Task<IDatabaseMigrationLease> AcquireSharedAsync(DatabaseTarget target, TimeSpan timeout, CancellationToken cancellationToken = default) =>
        AcquireCoreAsync(target, timeout, shared: true, cancellationToken);

    private static async Task<IDatabaseMigrationLease> AcquireCoreAsync(DatabaseTarget target, TimeSpan timeout, bool shared, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(5)) throw new DatabaseOperationException(DatabaseErrorCode.InvalidTarget);
        var timer = Stopwatch.StartNew();
        DbConnection? connection = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (target.Type != DatabaseType.Sqlite)
            {
                connection = CreateSession(target);
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            }
            var mode = shared ? "Shared" : "Exclusive";
            var resource = Resource;
            var admissionHeld = false;
            string[] slots = [];
            if (target.Type == DatabaseType.MySql)
            {
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.DatabaseName.ToLowerInvariant())))[..52];
                resource = "wcp.migrate:" + hash;
                slots = Enumerable.Range(0, MySqlSharedSlots).Select(slot => $"wcp.read:{hash}{slot:X2}").ToArray();
            }
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (target.Type == DatabaseType.Sqlite)
                {
                    if (!File.Exists(target.SqlitePath)) throw new DatabaseOperationException(DatabaseErrorCode.MissingDatabase);
                    try
                    {
                        var file = new FileStream(target.SqlitePath + ".migration.lock", FileMode.OpenOrCreate, FileAccess.Read, shared ? FileShare.Read : FileShare.None);
                        return new FileLease(file);
                    }
                    catch (IOException exception) when ((exception.HResult & 0xFFFF) is 32 or 33) { }
                }
                else
                {
                    var heldResource = resource;
                    bool acquired;
                    if (target.Type == DatabaseType.MySql)
                    {
                        if (!admissionHeld)
                            admissionHeld = await MySqlLockAsync(connection!, target, resource, cancellationToken).ConfigureAwait(false);
                        acquired = false;
                        if (admissionHeld && shared)
                        {
                            var start = Random.Shared.Next(MySqlSharedSlots);
                            for (var offset = 0; offset < slots.Length; offset++)
                            {
                                heldResource = slots[(start + offset) % slots.Length];
                                if (!await MySqlLockAsync(connection!, target, heldResource, cancellationToken).ConfigureAwait(false)) continue;
                                acquired = true;
                                break;
                            }

                            if (await ScalarAsync<int?>(connection!, target, "SELECT RELEASE_LOCK(@resource)", new { resource }, cancellationToken).ConfigureAwait(false) != 1)
                                throw new DatabaseOperationException(DatabaseErrorCode.MigrationLockLost);
                            admissionHeld = false;
                        }
                        else if (admissionHeld)
                        {
                            // No reader can enter while maintenance owns admission. Wait for existing slots to drain.
                            var parameters = new DynamicParameters();
                            var predicates = new string[slots.Length];
                            for (var index = 0; index < slots.Length; index++)
                            {
                                var name = "slot" + index;
                                parameters.Add(name, slots[index]);
                                predicates[index] = "IS_FREE_LOCK(@" + name + ")";
                            }
                            acquired = await ScalarAsync<int?>(connection!, target,
                                "SELECT " + string.Join(" AND ", predicates), parameters, cancellationToken).ConfigureAwait(false) == 1;
                        }
                    }
                    else if (target.Type == DatabaseType.SqlServer)
                    {
                        const string sql = "DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=@resource,@LockMode=@mode,@LockOwner='Session',@LockTimeout=0,@DbPrincipal='public'; SELECT @r;";
                        var answer = await ScalarAsync<int>(connection!, target, sql, new { resource, mode }, cancellationToken).ConfigureAwait(false);
                        if (answer < -1) throw new DatabaseOperationException(DatabaseErrorCode.MigrationLockLost);
                        acquired = answer >= 0;
                    }
                    else
                    {
                        var sql = shared ? "SELECT pg_try_advisory_lock_shared(@key)" : "SELECT pg_try_advisory_lock(@key)";
                        acquired = await ScalarAsync<bool>(connection!, target, sql, new { key = PostgresKey }, cancellationToken).ConfigureAwait(false);
                    }

                    if (acquired)
                    {
                        var sessionId = target.Type == DatabaseType.PostgreSql
                            ? await ScalarAsync<long>(connection!, target, "SELECT pg_backend_pid()", null, cancellationToken).ConfigureAwait(false)
                            : 0;
                        var lease = new ServerLease(connection!, target, heldResource, mode, sessionId);
                        connection = null;
                        return lease;
                    }
                }
                var remaining = timeout - timer.Elapsed;
                if (remaining <= TimeSpan.Zero) throw new DatabaseOperationException(DatabaseErrorCode.MigrationLockTimeout);
                await Task.Delay(remaining < TimeSpan.FromMilliseconds(50) ? remaining : TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is DbException or IOException or UnauthorizedAccessException)
        {
            throw new DatabaseOperationException(DatabaseOperationException.Classify(exception));
        }
        finally { if (connection is not null) await connection.DisposeAsync().ConfigureAwait(false); }
    }

    private static DbConnection CreateSession(DatabaseTarget target) => target.Type switch
    {
        DatabaseType.SqlServer => new SqlConnection(new SqlConnectionStringBuilder(target.ConnectionString) { Pooling = false, ConnectRetryCount = 0 }.ConnectionString),
        DatabaseType.MySql => new MySqlConnection(new MySqlConnectionStringBuilder(target.ConnectionString) { Pooling = false }.ConnectionString),
        DatabaseType.PostgreSql => CreatePostgresSession(target),
        _ => throw new DatabaseOperationException(DatabaseErrorCode.InvalidTarget)
    };

    private static NpgsqlConnection CreatePostgresSession(DatabaseTarget target)
    {
        var settings = new NpgsqlConnectionStringBuilder(target.ConnectionString) { Pooling = false };
        // Only older Npgsql versions expose multiplexing. A migration lease always owns one server session.
        if (settings.ContainsKey("Multiplexing")) settings["Multiplexing"] = false;
        return new NpgsqlConnection(settings.ConnectionString);
    }

    private static async Task<bool> MySqlLockAsync(DbConnection connection, DatabaseTarget target, string resource, CancellationToken token) =>
        await ScalarAsync<int?>(connection, target, "SELECT GET_LOCK(@resource,0)", new { resource }, token).ConfigureAwait(false) == 1;

    private static Task<T> ScalarAsync<T>(DbConnection connection, DatabaseTarget target, string sql, object? parameters, CancellationToken token) =>
        connection.ExecuteScalarAsync<T>(new CommandDefinition(sql, parameters, commandTimeout: target.CommandTimeoutSeconds, cancellationToken: token))!;

    private sealed class FileLease(FileStream file) : IDatabaseMigrationLease
    {
        public Task EnsureHeldAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!file.CanRead) throw new DatabaseOperationException(DatabaseErrorCode.MigrationLockLost);
            return Task.CompletedTask;
        }
        // The sidecar stays in place: unlinking it permits a second lock inode/handle during an acquisition race.
        public ValueTask DisposeAsync() => file.DisposeAsync();
    }

    private sealed class ServerLease(DbConnection connection, DatabaseTarget target, string resource, string mode, long sessionId) : IDatabaseMigrationLease
    {
        public async Task EnsureHeldAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                if (connection.State != ConnectionState.Open) throw new DatabaseOperationException(DatabaseErrorCode.MigrationLockLost);
                var sql = target.Type switch
                {
                    DatabaseType.SqlServer => "SELECT CASE WHEN APPLOCK_MODE('public',@resource,'Session')=@mode THEN 1 ELSE 0 END",
                    DatabaseType.MySql => "SELECT CASE WHEN IS_USED_LOCK(@resource)=CONNECTION_ID() THEN 1 ELSE 0 END",
                    _ => "SELECT pg_backend_pid()"
                };
                var parameters = target.Type == DatabaseType.SqlServer ? (object)new { resource, mode } : new { resource };
                var answer = await ScalarAsync<long>(connection, target, sql, parameters, cancellationToken).ConfigureAwait(false);
                if (answer != (target.Type == DatabaseType.PostgreSql ? sessionId : 1))
                    throw new DatabaseOperationException(DatabaseErrorCode.MigrationLockLost);
            }
            catch (DbException) { throw new DatabaseOperationException(DatabaseErrorCode.MigrationLockLost); }
        }

        public async ValueTask DisposeAsync()
        {
            // Closing a non-pooled session releases its native locks even after a failed connection/command.
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
