using System.Diagnostics;
using System.Text.Json;
using Dapper;
using MySqlConnector;

namespace WawiCallPro.Database;

public interface IServerDatabaseBackup
{
    Task CreateAsync(DatabaseTarget target, string destinationBase, CancellationToken cancellationToken);
}

/// <summary>Publishes a native backup or a receipt for a verified SQL Server backup.</summary>
public sealed class ServerDatabaseBackup(DatabaseFactory factory) : IServerDatabaseBackup
{
    internal Func<string, CancellationToken, Task>? BeforePublishAsync { get; init; }

    public async Task CreateAsync(DatabaseTarget target, string destinationBase, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        var extension = target.Type switch
        {
            DatabaseType.SqlServer => ".json",
            DatabaseType.PostgreSql => ".dump",
            DatabaseType.MySql => ".sql",
            _ => throw BackupFailed()
        };
        var destination = destinationBase + extension;
        var partial = destination + ".partial";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            // Reserve the staging file before any expensive backup work.
            await using (new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            try
            {
                switch (target.Type)
                {
                    case DatabaseType.SqlServer:
                        await BackupSqlServerAsync(target, partial, Path.GetFileName(destinationBase) + ".bak", token).ConfigureAwait(false);
                        break;
                    case DatabaseType.PostgreSql:
                        await BackupPostgresAsync(target, partial, token).ConfigureAwait(false);
                        break;
                    case DatabaseType.MySql:
                        await BackupMySqlAsync(target, partial, token).ConfigureAwait(false);
                        break;
                }

                if (new FileInfo(partial).Length == 0) throw BackupFailed();
                if (BeforePublishAsync is { } beforePublish)
                    await beforePublish(partial, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                File.Move(partial, destination);
            }
            finally
            {
                try { File.Delete(partial); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Native error text can contain database identifiers, usernames and paths.
            throw BackupFailed();
        }
    }

    private async Task BackupSqlServerAsync(DatabaseTarget target, string receipt, string fileName, CancellationToken token)
    {
        await using var connection = factory.CreateConnection(target);
        await connection.OpenAsync(token).ConfigureAwait(false);
        var folder = await connection.QuerySingleAsync<string?>(new CommandDefinition("""
            SELECT COALESCE(NULLIF(CONVERT(nvarchar(4000),SERVERPROPERTY('InstanceDefaultBackupPath')),N''),
                            NULLIF(CONVERT(nvarchar(4000),SERVERPROPERTY('InstanceDefaultDataPath')),N''))
            """, commandTimeout: target.CommandTimeoutSeconds, cancellationToken: token)).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(folder)) throw BackupFailed();
        var separator = folder.StartsWith('/') ? '/' : '\\';
        var file = folder.TrimEnd(separator) + separator + fileName;
        await connection.ExecuteAsync(new CommandDefinition(
            "BACKUP DATABASE @database TO DISK=@file WITH COPY_ONLY,CHECKSUM,INIT",
            new { database = target.DatabaseName, file }, commandTimeout: 600, cancellationToken: token)).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition("RESTORE VERIFYONLY FROM DISK=@file WITH CHECKSUM",
            new { file }, commandTimeout: 600, cancellationToken: token)).ConfigureAwait(false);
        await File.WriteAllTextAsync(receipt, JsonSerializer.Serialize(new { BackupFile = file }), token).ConfigureAwait(false);
    }

    private static async Task BackupPostgresAsync(DatabaseTarget target, string file, CancellationToken token)
    {
        var settings = PostgresConnectionSettings.CreateBuilder(target.ConnectionString);
        var tool = FindTool("pg_dump.exe", "PostgreSQL");
        var restore = Path.Combine(Path.GetDirectoryName(tool)!, "pg_restore.exe");
        var dump = CreateProcess(tool, ["--no-password", "--format=custom", "--file", file]);
        foreach (var name in dump.Environment.Keys.Where(key => key.StartsWith("PG", StringComparison.OrdinalIgnoreCase)).ToArray())
            dump.Environment.Remove(name);
        dump.Environment["PGHOST"] = settings.Host;
        dump.Environment["PGPORT"] = settings.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        dump.Environment["PGDATABASE"] = target.DatabaseName;
        dump.Environment["PGUSER"] = settings.Username;
        dump.Environment["PGPASSWORD"] = settings.Password;
        dump.Environment["PGSSLMODE"] = settings.SslMode switch
        {
            Npgsql.SslMode.VerifyCA => "verify-ca",
            Npgsql.SslMode.VerifyFull => "verify-full",
            _ => settings.SslMode.ToString().ToLowerInvariant()
        };
        SetEnvironment(dump, "PGSSLROOTCERT", settings.RootCertificate);
        SetEnvironment(dump, "PGSSLCERT", settings.SslCertificate);
        SetEnvironment(dump, "PGSSLKEY", settings.SslKey);
        SetEnvironment(dump, "PGSSLPASSWORD", settings.SslPassword);
        await RunAsync(dump, token).ConfigureAwait(false);
        // Generate the restore stream so pg_restore also reads the archive's data blocks.
        await RunAsync(CreateProcess(restore, ["--file=NUL", file]), token).ConfigureAwait(false);
    }

    private async Task BackupMySqlAsync(DatabaseTarget target, string file, CancellationToken token)
    {
        var settings = new MySqlConnectionStringBuilder(target.ConnectionString);
        if (settings.ConnectionProtocol != MySqlConnectionProtocol.Sockets || settings.Server.Contains(',')
            || !string.IsNullOrEmpty(settings.CertificateFile) || settings.CertificateStoreLocation != MySqlCertificateStoreLocation.None)
            throw BackupFailed();

        await using var connection = factory.CreateConnection(target);
        await connection.OpenAsync(token).ConfigureAwait(false);
        var maria = connection.ServerVersion.Contains("MariaDB", StringComparison.OrdinalIgnoreCase);
        var nonTransactional = await connection.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = @database AND TABLE_TYPE = 'BASE TABLE' AND ENGINE <> 'InnoDB'
            """, new { database = target.DatabaseName }, commandTimeout: target.CommandTimeoutSeconds, cancellationToken: token)).ConfigureAwait(false);
        if (nonTransactional != 0) throw BackupFailed();

        var tool = maria ? FindTool("mariadb-dump.exe", "MariaDB") : FindTool("mysqldump.exe", "MySQL");
        var dump = CreateProcess(tool,
        [
            "--no-defaults", "--protocol=TCP", "--host=" + settings.Server, "--port=" + settings.Port,
            "--user=" + settings.UserID, "--single-transaction", "--quick", "--routines", "--events",
            "--triggers", "--no-tablespaces", "--skip-add-drop-table", "--hex-blob",
            "--default-character-set=utf8mb4", "--comments", "--dump-date", "--result-file=" + file
        ]);
        if (!maria)
        {
            dump.ArgumentList.Insert(1, "--no-login-paths");
            dump.ArgumentList.Add("--set-gtid-purged=OFF");
        }
        AddMySqlTlsOptions(dump, settings, maria);
        dump.ArgumentList.Add("--");
        dump.ArgumentList.Add(target.DatabaseName);
        dump.Environment["MYSQL_PWD"] = settings.Password;
        await RunAsync(dump, token).ConfigureAwait(false);

        await using var stream = File.OpenRead(file);
        stream.Position = Math.Max(0, stream.Length - 4096);
        using var reader = new StreamReader(stream);
        var trailer = await reader.ReadToEndAsync(token).ConfigureAwait(false);
        if (!trailer.TrimEnd().Split('\n')[^1].StartsWith("-- Dump completed on ", StringComparison.Ordinal))
            throw BackupFailed();
    }

    private static void AddMySqlTlsOptions(ProcessStartInfo dump, MySqlConnectionStringBuilder settings, bool maria)
    {
        if (maria)
        {
            dump.ArgumentList.Add(settings.SslMode == MySqlSslMode.None ? "--skip-ssl" : "--ssl");
            if (settings.SslMode != MySqlSslMode.None)
                // Older clients can fall back to plaintext unless server verification is enabled.
                dump.ArgumentList.Add(settings.SslMode is MySqlSslMode.Required or MySqlSslMode.VerifyCA or MySqlSslMode.VerifyFull
                    ? "--ssl-verify-server-cert" : "--skip-ssl-verify-server-cert");
        }
        else
        {
            dump.ArgumentList.Add("--ssl-mode=" + (settings.SslMode switch
            {
                MySqlSslMode.None => "DISABLED",
                MySqlSslMode.Preferred => "PREFERRED",
                MySqlSslMode.Required => "REQUIRED",
                MySqlSslMode.VerifyCA => "VERIFY_CA",
                MySqlSslMode.VerifyFull => "VERIFY_IDENTITY",
                _ => throw BackupFailed()
            }));
        }

        if (!string.IsNullOrEmpty(settings.SslCa)) dump.ArgumentList.Add("--ssl-ca=" + settings.SslCa);
        if (!string.IsNullOrEmpty(settings.SslCert)) dump.ArgumentList.Add("--ssl-cert=" + settings.SslCert);
        if (!string.IsNullOrEmpty(settings.SslKey)) dump.ArgumentList.Add("--ssl-key=" + settings.SslKey);
    }

    private static void SetEnvironment(ProcessStartInfo start, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) start.Environment[name] = value;
    }

    private static string FindTool(string executable, string product)
    {
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
        foreach (var entry in paths)
        {
            var directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory)) continue;
            var file = Path.Combine(directory, executable);
            if (File.Exists(file)) return file;
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (string.IsNullOrEmpty(programFiles)) throw BackupFailed();
        var installations = product == "MariaDB"
            ? Directory.EnumerateDirectories(programFiles, "MariaDB *")
            : Directory.Exists(Path.Combine(programFiles, product))
                ? Directory.EnumerateDirectories(Path.Combine(programFiles, product))
                : [];
        foreach (var installation in installations.OrderDescending(StringComparer.OrdinalIgnoreCase))
        {
            var file = Path.Combine(installation, "bin", executable);
            if (File.Exists(file)) return file;
        }
        throw BackupFailed();
    }

    private static ProcessStartInfo CreateProcess(string executable, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    private static async Task RunAsync(ProcessStartInfo start, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw BackupFailed();
        var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        finally
        {
            await Task.WhenAll(output, errors).ConfigureAwait(false);
        }
        if (process.ExitCode != 0) throw BackupFailed();
    }

    private static DatabaseOperationException BackupFailed() => new(DatabaseErrorCode.BackupFailed);
}
