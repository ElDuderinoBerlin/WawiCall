using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WawiCallPro.Database;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Utilities.Persistence;

/// <summary>Updates existing communications databases. Local SQLite updates first publish a verified backup.</summary>
public sealed class DatabaseAutoUpdateStartup(ICommunicationDatabase database, ApplicationConfigurationService configuration,
    ApplicationPaths paths, ActiveDatabaseReady ready, TimeProvider clock, ILogger<DatabaseAutoUpdateStartup> log) : BackgroundService
{
    /// <summary>Lets dependent startup operations wait without cancelling the shared update.</summary>
    public Task WaitForCompletionAsync(CancellationToken token) => ExecuteTask?.WaitAsync(token) ?? Task.CompletedTask;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failure = OperationEvent.DatabaseAutoUpdateCheckFailed;
        try
        {
            var sqlite = configuration.Current.Options.Database.Provider == CommunicationDatabaseProvider.Sqlite;
            var status = await database.GetStatusAsync(stoppingToken).ConfigureAwait(false);
            if (status.State != DatabaseSchemaState.MigrationRequired) return;

            OperationEvents.Write(log, OperationEvent.DatabaseAutoUpdateStarted);
            if (sqlite)
            {
                failure = OperationEvent.DatabaseAutoUpdateBackupFailed;
                var stamp = clock.GetUtcNow().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                var backup = paths.ResolveBackupPath($"communications-before-update-{stamp}-{Guid.NewGuid():N}.db");
                await database.BackupSqliteAsync(backup, stoppingToken).ConfigureAwait(false);
            }

            failure = OperationEvent.DatabaseAutoUpdateMigrationFailed;
            var updated = await database.MigrateAsync(cancellationToken: stoppingToken).ConfigureAwait(false);
            if (updated.State != DatabaseSchemaState.Current)
                throw new DatabaseOperationException(DatabaseErrorCode.MigrationVerificationFailed);
            ready.Notify();
            OperationEvents.Write(log, OperationEvent.DatabaseAutoUpdateSucceeded);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception) { OperationEvents.Write(log, failure); }
    }
}
