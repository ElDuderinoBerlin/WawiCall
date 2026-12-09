using Microsoft.Extensions.Logging;
using WawiCallPro.Database;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Utilities.Persistence;

namespace WawiCallPro.Utilities.Operations;

public enum OperationEvent
{
    HostStarting,
    HostStarted,
    HostStopping,
    HostStopped,
    HostFailed,
    CancellationRequested,
    ShutdownDeadlineExceeded,
    BackgroundFailed,
    UiFailed,
    FrameworkMessage,
    PluginMessage,
    LexwareMissing,
    LexwareCheckFailed,
    GlobalHotkeyUnavailable,
    GlobalHotkeyReleaseFailed,
    RecordingArtifactUnavailable,
    RecordingArtifactAuditIncomplete,
    RecordingConversionRecoveryIncomplete,
    RecordingConversionInterrupted,
    RecordingConversionQueueIncomplete,
    RecordingDirectoryReviewRequired,
    RecordingDirectoryInventoryIncomplete,
    SettingsWaiting,
    SettingsLoaded,
    SettingsDefaultsLoaded,
    SettingsSaved,
    SettingsCancelled,
    SettingsFailed,
    SettingsValidationFailed,
    SettingsCompaniesLoading,
    SettingsCompaniesLoaded,
    SettingsCompaniesEmpty,
    SettingsCompaniesUnavailable,
    SettingsCompaniesFailed,
    SettingsSelectionChanged,
    SettingsCacheUpdating,
    SettingsCacheUpdated,
    SettingsCacheCancelled,
    SettingsImported,
    SettingsExported,
    SettingsDatabaseConfigured,
    SettingsRestartRequired,
    SettingsRuleLoaded,
    SettingsRuleSaved,
    SettingsCompaniesConfigurationRequired,
    SettingsCompaniesSourceAccess,
    SettingsCompaniesInstallationUnavailable,
    SettingsCompaniesAuthenticationFailed,
    SettingsCompaniesClientKeyMissing,
    SettingsCompaniesClientKeyUnknown,
    SettingsCompaniesClientKeyUnauthorized,
    SettingsCompaniesPermissionDenied,
    SettingsCompaniesClientConfigurationExpired,
    SettingsCompaniesClientConfigurationMissing,
    SettingsCompaniesClientConfigurationInvalid,
    SettingsCompaniesApiUnavailable,
    SettingsCompaniesTimeout,
    SettingsCompaniesInvalidResponse,
    SettingsCompaniesCompanyNames,
    LiveRecordingSignalMissing,
    LiveRecordingInputFailed,
    LiveRecordingStorageFailed,
    LiveRecordingUnavailable,
    LiveRecordingFailed,
    RecordingConversionSchemaUpdateRequired,
    RecordingConversionNewerSchema,
    RecordingConversionDatabaseUnavailable,
    RecordingConversionCheckFailed,
    RecordingConversionWorkstationMissing,
    SipRegistrationDatabaseNotReady,
    SipRegistrationAccountMissing,
    SipRegistrationAccountInUse,
    SipRegistrationRetry,
    SipRegistrationFailed,
    SipRegistrationConnectionFailed,
    SettingsDatabaseReady,
    SettingsProductPluginChanging,
    SettingsProductPluginChanged,
    SettingsProductPluginActiveCall,
    SettingsProductPluginUnsavedChanges,
    SettingsPluginCapabilitiesCompanyRequired,
    SettingsPluginCapabilitiesLoaded,
    SettingsFunctionPluginsListFailed,
    SettingsFunctionPluginsEmpty,
    SettingsFunctionPluginEnabled,
    SettingsFunctionPluginDisabled,
    SettingsFunctionPluginExecuted,
    SettingsFunctionPluginActivationFailed,
    SettingsFunctionPluginExecutionFailed,
    SipRegistrationStarted,
    SipRegistrationSucceeded,
    SipRegistrationStopped,
    RecordingArchiveSwitchPending,
    SettingsProApiAccessSucceeded,
    SettingsProApiAccessFailed,
    SettingsProApiAccessDisabled,
    ConversationMicrophoneUnavailable,
    ConversationPlaybackUnavailable,
    OutlookAttachmentCleanupFailed,
    AzureSpeechEndpointInvalid,
    AzureSpeechCancellationCleanupFailed,
    RecordingConversionJobFailed,
    AnnouncementRecordingLimitReached,
    SettingsCloseFailed,
    RecordingArchiveSwitchSkipped,
    StartupSplashOpenFailed,
    StartupSplashLoopFailed,
    StartupSplashCloseTimedOut,
    StartupSplashCloseFailed,
    UiMessage,
    RingtoneSettingsUnavailable,
    RingtonePlaybackFailed,
    AudioDeviceFallbackActive,
    AudioDeviceUnavailable,
    AudioDevicePreferredAvailable,
    SipRegistrationTlsHandshakeFailed,
    SipRegistrationDatabaseMigrationRequired,
    DatabaseAutoUpdateStarted,
    DatabaseAutoUpdateSucceeded,
    DatabaseAutoUpdateCheckFailed,
    DatabaseAutoUpdateBackupFailed,
    DatabaseAutoUpdateMigrationFailed,
    SipIncomingCallEndedImmediately,
    CallMediaTrace
}

internal enum RecordingConversionPhase { Start, Execution, Disposal }

/// <summary>Closed event vocabulary. No user-provided message or state is included.</summary>
public static class OperationEvents
{
    /// <summary>Writes a debug trace with only local correlation IDs and allowlisted numeric measurements.</summary>
    public static void WriteCallMediaTrace(ILogger? logger, CallMediaStep step, Guid callId = default,
        Guid recordingId = default, params (CallMediaField Field, long Value)[] measurements)
    {
        if (logger?.IsEnabled(LogLevel.Debug) != true) return;
        var details = new List<string>(measurements.Length + 3) { step.ToString() };
        if (callId != Guid.Empty) details.Add($"Call={callId:N}");
        if (recordingId != Guid.Empty) details.Add($"Recording={recordingId:N}");
        foreach (var (field, value) in measurements) details.Add(FormattableString.Invariant($"{field}={value}"));
        var record = new SafeOperationRecord(OperationEvent.CallMediaTrace) { Diagnostic = string.Join(" · ", details) };
        logger.Log(LogLevel.Debug, new EventId((int)record.Event), record, null, static (state, _) => state.Diagnostic!);
    }

    public static void Write(ILogger logger, OperationEvent operation, Exception? exception = null) =>
        Write(logger, new SafeOperationRecord(operation), exception);

    internal static void Write(ILogger logger, SafeOperationRecord record, Exception? exception = null)
    {
        var operation = record.Event;
        if (!Enum.IsDefined(operation)) throw new ArgumentOutOfRangeException(nameof(operation));
        var level = operation is OperationEvent.SettingsCompaniesConfigurationRequired or OperationEvent.SettingsCompaniesSourceAccess
            or OperationEvent.SettingsCompaniesInstallationUnavailable or OperationEvent.SettingsCompaniesAuthenticationFailed
            or OperationEvent.SettingsCompaniesClientKeyMissing or OperationEvent.SettingsCompaniesClientKeyUnknown
            or OperationEvent.SettingsCompaniesClientKeyUnauthorized or OperationEvent.SettingsCompaniesPermissionDenied
            or OperationEvent.SettingsCompaniesClientConfigurationExpired or OperationEvent.SettingsCompaniesClientConfigurationMissing
            or OperationEvent.SettingsCompaniesClientConfigurationInvalid or OperationEvent.SettingsCompaniesApiUnavailable
            or OperationEvent.SettingsCompaniesTimeout or OperationEvent.SettingsCompaniesInvalidResponse or OperationEvent.SettingsCompaniesCompanyNames
            or OperationEvent.SettingsFailed or OperationEvent.SettingsValidationFailed or OperationEvent.SettingsCompaniesFailed or OperationEvent.SettingsCompaniesUnavailable
            or OperationEvent.SettingsProApiAccessFailed or OperationEvent.SettingsCloseFailed
            or OperationEvent.SettingsFunctionPluginsListFailed or OperationEvent.SettingsFunctionPluginActivationFailed
            or OperationEvent.SettingsFunctionPluginExecutionFailed
            or OperationEvent.SettingsProductPluginActiveCall or OperationEvent.SettingsProductPluginUnsavedChanges
            or OperationEvent.LexwareMissing or OperationEvent.LexwareCheckFailed or OperationEvent.GlobalHotkeyUnavailable or OperationEvent.GlobalHotkeyReleaseFailed
            or OperationEvent.RecordingArtifactUnavailable or OperationEvent.RecordingArtifactAuditIncomplete or OperationEvent.RecordingConversionRecoveryIncomplete or OperationEvent.RecordingConversionInterrupted or OperationEvent.RecordingConversionQueueIncomplete
            or OperationEvent.RecordingDirectoryReviewRequired or OperationEvent.RecordingDirectoryInventoryIncomplete or OperationEvent.RecordingArchiveSwitchPending
            or OperationEvent.LiveRecordingSignalMissing or OperationEvent.LiveRecordingInputFailed
            or OperationEvent.LiveRecordingStorageFailed or OperationEvent.LiveRecordingUnavailable or OperationEvent.LiveRecordingFailed
            or OperationEvent.ConversationMicrophoneUnavailable or OperationEvent.ConversationPlaybackUnavailable
            or OperationEvent.OutlookAttachmentCleanupFailed or OperationEvent.AnnouncementRecordingLimitReached
            or OperationEvent.AzureSpeechEndpointInvalid or OperationEvent.AzureSpeechCancellationCleanupFailed
            or OperationEvent.RecordingConversionSchemaUpdateRequired or OperationEvent.RecordingConversionNewerSchema
            or OperationEvent.RecordingConversionDatabaseUnavailable or OperationEvent.RecordingConversionCheckFailed
            or OperationEvent.RecordingConversionWorkstationMissing
            or OperationEvent.SipRegistrationDatabaseNotReady or OperationEvent.SipRegistrationDatabaseMigrationRequired or OperationEvent.SipRegistrationAccountMissing
            or OperationEvent.SipRegistrationAccountInUse or OperationEvent.SipRegistrationRetry
            or OperationEvent.SipRegistrationFailed or OperationEvent.SipRegistrationConnectionFailed
            or OperationEvent.SipRegistrationTlsHandshakeFailed
            or OperationEvent.SipIncomingCallEndedImmediately
            or OperationEvent.DatabaseAutoUpdateCheckFailed or OperationEvent.DatabaseAutoUpdateBackupFailed or OperationEvent.DatabaseAutoUpdateMigrationFailed
            or OperationEvent.RingtoneSettingsUnavailable or OperationEvent.RingtonePlaybackFailed
            or OperationEvent.AudioDeviceFallbackActive or OperationEvent.AudioDeviceUnavailable
            or OperationEvent.StartupSplashOpenFailed or OperationEvent.StartupSplashLoopFailed
            or OperationEvent.StartupSplashCloseTimedOut or OperationEvent.StartupSplashCloseFailed ? LogLevel.Warning
            : exception is null ? LogLevel.Information : LogLevel.Error;
        logger.Log(level, new EventId((int)operation), record, exception, static (state, _) => state.Event.ToString());
    }

    /// <summary>Reads only the closed event vocabulary without formatting arbitrary logger state.</summary>
    public static bool TryGetEvent(object? state, out OperationEvent operation)
    {
        if (state is SafeOperationRecord record && Enum.IsDefined(record.Event)) { operation = record.Event; return true; }
        operation = OperationEvent.FrameworkMessage;
        return false;
    }

    internal static void WriteConversionQueueWarning(ILogger logger, int completed, int failed, int deferred)
    {
        const OperationEvent operation = OperationEvent.RecordingConversionQueueIncomplete;
        var record = new SafeOperationRecord(operation)
        {
            Diagnostic = $"Abgeschlossen: {completed} · Fehlgeschlagen: {failed} · Zurückgestellt: {deferred}"
        };
        logger.Log(LogLevel.Warning, new EventId((int)operation), record, null, static (state, _) => state.Event.ToString());
    }

    internal static void WriteConversionQueueWarning(ILogger logger, Exception error)
    {
        const OperationEvent operation = OperationEvent.RecordingConversionQueueIncomplete;
        var id = new EventId((int)operation);
        var record = new SafeOperationRecord(operation)
        {
            Diagnostic = SafeLogDiagnostics.DescribeException(error)
        };
        logger.Log(LogLevel.Warning, id, record, null, static (state, _) => state.Event.ToString());
    }

    internal static void WriteConversionJobWarning(ILogger? logger, Guid jobId, RecordingConversionPhase phase, Exception error) =>
        WriteConversionJobWarning(logger, jobId, phase, error switch
        {
            Mp3ConversionException audio when Enum.IsDefined(audio.Failure) => audio.Failure.ToString(),
            DatabaseOperationException database when Enum.IsDefined(database.Code) => database.Code.ToString(),
            RepositoryConflictException conflict when Enum.IsDefined(conflict.Kind) => conflict.Kind.ToString(),
            RecordingConversionOutboxException => "ConfirmationUnavailable",
            UnauthorizedAccessException => "AccessDenied",
            IOException => "IoError",
            OperationCanceledException => "UnexpectedCancellation",
            _ => "UnexpectedError"
        });

    internal static void WriteConversionJobWarning(ILogger? logger, Guid jobId, RecordingConversionFailure? failure) =>
        WriteConversionJobWarning(logger, jobId, RecordingConversionPhase.Execution, failure?.ToString() ?? "UnexpectedState");

    private static void WriteConversionJobWarning(ILogger? logger, Guid jobId, RecordingConversionPhase phase, string code)
    {
        const OperationEvent operation = OperationEvent.RecordingConversionJobFailed;
        var record = new SafeOperationRecord(operation)
        {
            Diagnostic = $"Auftrag: {jobId:N} · Phase: {phase} · Fehlercode: {code}"
        };
        logger?.Log(LogLevel.Warning, new EventId((int)operation), record, null, static (state, _) => state.Event.ToString());
    }

    internal sealed record SafeOperationRecord(OperationEvent Event)
    {
        internal string? Diagnostic { get; init; }
        internal string? SipTarget { get; init; }
        internal string? SipCallSummary { get; init; }
    }
}
