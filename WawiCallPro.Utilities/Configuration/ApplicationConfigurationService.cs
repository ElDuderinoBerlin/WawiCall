using System.Collections.Immutable;
using Microsoft.Extensions.Hosting;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Utilities.Configuration;

/// <summary>Loads the startup snapshot and publishes committed ERP and conversation-device preferences.</summary>
public sealed class ApplicationConfigurationService : IHostedService, IPartyChartPreferences
{
    private readonly ConfigurationStore _store;
    private readonly WawiCallPro.Utilities.Operations.RecordingArchive? _archive;
    private readonly WawiCallPro.Utilities.Operations.RuntimeLoggingSettings? _logging;
    public ApplicationConfigurationService(ConfigurationStore store)
    {
        _store = store;
        _store.ErpSaved += ApplyErp;
        _store.AudioDevicesSaved += ApplyConversationDevices;
        _store.ComTelephonyPermissionSaved += ApplyComTelephonyPermission;
        _store.SipAccountConfigured += ApplySipAccountConfigured;
        _store.UserSettingsSaved += ApplyUserSettings;
        _store.IncomingPhoneRegionSaved += ApplyIncomingPhoneRegion;
    }
    public ApplicationConfigurationService(ConfigurationStore store, WawiCallPro.Utilities.Operations.RuntimeLoggingSettings logging)
        : this(store) { _logging = logging; }
    public ApplicationConfigurationService(ConfigurationStore store, WawiCallPro.Utilities.Operations.RuntimeLoggingSettings logging,
        WawiCallPro.Utilities.Operations.RecordingArchive archive) : this(store, logging) => _archive = archive;
    private ConfigurationSnapshot? _current;
    private bool _allowComTelephony;
    private bool _hasSipAccount;
    private bool _saveRecordingOnCallEnd = true;
    private bool _deleteWaveAfterConversion = true;
    private bool _confirmManualRecordingConsent;
    private UserSettings _userSettings = new();
    private PartyBusinessCachePolicy _businessCache = PartyBusinessCachePolicy.Disabled;
    private string _incomingPhoneRegion = new IncomingCallSettings().DefaultRegion;
    private ConversationDeviceSelection _conversationDevices = new(null, null);

    private long _erpRevision;
    public long ErpRevision => Volatile.Read(ref _erpRevision);
    public ConfigurationSnapshot Current => Volatile.Read(ref _current) ?? throw new InvalidOperationException("Configuration has not been loaded.");
    public ConversationDeviceSelection ConversationDevices => Volatile.Read(ref _conversationDevices);
    public bool AllowComTelephony => Volatile.Read(ref _allowComTelephony);
    public bool HasSipAccount => Volatile.Read(ref _hasSipAccount);
    public bool SaveRecordingOnCallEnd => Volatile.Read(ref _saveRecordingOnCallEnd);
    public bool DeleteWaveAfterConversion => Volatile.Read(ref _deleteWaveAfterConversion);
    public bool ConfirmManualRecordingConsent => Volatile.Read(ref _confirmManualRecordingConsent);
    public UserSettings UserSettings => Volatile.Read(ref _userSettings);
    public PartyChartPreferences ChartPreferences => UserSettings.ChartPreferences;
    internal PartyBusinessCachePolicy BusinessCache => Volatile.Read(ref _businessCache);
    public string IncomingPhoneRegion => Volatile.Read(ref _incomingPhoneRegion);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var loaded = _archive is null ? await _store.LoadAsync(cancellationToken).ConfigureAwait(false)
            : await _archive.OpenAsync(cancellationToken).ConfigureAwait(false);
        loaded = await _store.RememberAudioDeviceNamesAsync(loaded, cancellationToken).ConfigureAwait(false);
        _logging?.Apply(loaded.Options.User);
        if (loaded.ProductFile is { } product) _logging?.ApplyProduct(new ProductAppSettings(product).Read(), loaded.Options.User);
        ApplyConversationDevices(loaded.Options.Devices);
        ApplyComTelephonyPermission(loaded.Options.User.AllowComTelephony);
        ApplySipAccountConfigured(loaded.Options.SipAccount is not null);
        ApplyUserSettings(loaded.Options.User);
        ApplyIncomingPhoneRegion(loaded.Options.IncomingCalls.DefaultRegion);
        _current = loaded;
    }

    private void ApplyComTelephonyPermission(bool allowed) => Volatile.Write(ref _allowComTelephony, allowed);
    private void ApplySipAccountConfigured(bool configured) => Volatile.Write(ref _hasSipAccount, configured);
    private void ApplyUserSettings(UserSettings settings)
    {
        var current = BusinessCache;
        var minutes = settings.PartyBusinessCacheMinutes;
        if (current.Minutes != minutes)
            Volatile.Write(ref _businessCache, new(minutes)
            {
                ResetVersion = minutes == 0 ? current.ResetVersion + 1 : current.ResetVersion
            });
        Volatile.Write(ref _userSettings, settings);
    }
    private void ApplyIncomingPhoneRegion(string region) => Volatile.Write(ref _incomingPhoneRegion, region);

    private void ApplyErp(ErpConnectionSettings settings, bool keyChanged)
    {
        var current = Volatile.Read(ref _current);
        if (current is null) return;
        if (!keyChanged && System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(current.Options.Erp).AsSpan().SequenceEqual(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(settings))) return;
        Volatile.Write(ref _current, current with { Options = current.Options with { Erp = settings } });
        Interlocked.Increment(ref _erpRevision);
    }
    private void ApplyConversationDevices(AudioDeviceSettings devices)
    {
        Volatile.Write(ref _saveRecordingOnCallEnd, devices.SaveRecordingOnCallEnd);
        Volatile.Write(ref _deleteWaveAfterConversion, devices.DeleteWaveAfterConversion);
        Volatile.Write(ref _confirmManualRecordingConsent, devices.ConfirmManualRecordingConsent);
        Volatile.Write(ref _conversationDevices, new(devices.CaptureDeviceId, devices.PlaybackDeviceId)
        {
            CaptureName = devices.CaptureDeviceName,
            PlaybackName = devices.PlaybackDeviceName,
            CaptureHistory = devices.CaptureDeviceHistory,
            PlaybackHistory = devices.PlaybackDeviceHistory,
            MicrophoneVolumePercent = devices.MicrophoneVolumePercent,
            PlaybackVolumePercent = devices.PlaybackVolumePercent,
            CaptureBufferMilliseconds = devices.CaptureBufferMilliseconds,
            PlaybackBufferMilliseconds = devices.PlaybackBufferMilliseconds,
            RtpStartBufferMilliseconds = devices.RtpStartBufferMilliseconds,
            RecordingReceiveSource = devices.RecordingReceiveSource
        });
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _store.ErpSaved -= ApplyErp;
        _store.AudioDevicesSaved -= ApplyConversationDevices;
        _store.ComTelephonyPermissionSaved -= ApplyComTelephonyPermission;
        _store.SipAccountConfigured -= ApplySipAccountConfigured;
        _store.UserSettingsSaved -= ApplyUserSettings;
        _store.IncomingPhoneRegionSaved -= ApplyIncomingPhoneRegion;
        return Task.CompletedTask;
    }
}

/// <summary>Committed microphone and render device IDs. A null ID follows the Windows default.</summary>
public sealed record ConversationDeviceSelection(string? CaptureId, string? PlaybackId)
{
    public string? CaptureName { get; init; }
    public string? PlaybackName { get; init; }
    public ImmutableArray<AudioDeviceInfo> CaptureHistory { get; init; } = [];
    public ImmutableArray<AudioDeviceInfo> PlaybackHistory { get; init; } = [];
    public int? MicrophoneVolumePercent { get; init; }
    public int? PlaybackVolumePercent { get; init; }
    public int? CaptureBufferMilliseconds { get; init; }
    public int? PlaybackBufferMilliseconds { get; init; }
    public int RtpStartBufferMilliseconds { get; init; } = 60;
    public RecordingReceiveSource RecordingReceiveSource { get; init; }
}
