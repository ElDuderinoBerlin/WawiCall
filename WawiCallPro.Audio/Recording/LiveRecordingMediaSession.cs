using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Utilities.Operations;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Telephony.Sip;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Database.Contracts;

namespace WawiCallPro.Audio;

/// <summary>Native resources belong to the existing media owner. Live capture is finalized before that owner closes.</summary>
public sealed class LiveRecordingMediaSession(ISipPcmMediaSession inner, IDuplexPcmRecordingFactory recordings,
    LivePcmRecordingFactory live, ApplicationPaths paths) : ISipLiveRecordingMediaSession
{
    private static readonly string[] RecordingExtensions = Enum.GetValues<RecordingArtifactFormat>()
        .Select(format => format.Extension()).ToArray();
    private readonly RecordingSipMediaSession _legacy = new(inner, recordings);
    private readonly ICallRepository? _calls;
    private readonly ICompanyRepository? _companies;
    private readonly TimeProvider _clock = TimeProvider.System;
    private readonly SemaphoreSlim _commands = new(1);
    private readonly object _gate = new();
    private readonly CancellationTokenSource _closing = new();
    private LivePcmRecording? _recording;
    private Semaphore? _wavePathReservation;
    private IDuplexPcmRecording? _legacyRecording;
    private Task? _dispose;
    private Task _watch = Task.CompletedTask;
    private CancellationTokenSource? _startup;
    private LiveRecordingSnapshot _status = new(Guid.Empty, null, LiveRecordingState.Idle);

    internal LiveRecordingMediaSession(ISipPcmMediaSession inner, IDuplexPcmRecordingFactory recordings,
        LivePcmRecordingFactory live, ApplicationPaths paths, ICallRepository? calls, TimeProvider clock)
        : this(inner, recordings, live, paths, calls, clock, null)
    {
    }

    internal LiveRecordingMediaSession(ISipPcmMediaSession inner, IDuplexPcmRecordingFactory recordings,
        LivePcmRecordingFactory live, ApplicationPaths paths, ICallRepository? calls, TimeProvider clock,
        ICompanyRepository? companies)
        : this(inner, recordings, live, paths)
    {
        _calls = calls;
        _clock = clock;
        _companies = companies;
    }
    public SIPSorcery.SIP.App.IMediaSession Session => inner.Session;
    public ISipConversationAudio? ConversationAudio => inner.ConversationAudio;
    public IConversationPcmSource PcmSource => inner.PcmSource;
    public void ApplyPlaybackSettings() => inner.ApplyPlaybackSettings();
    public LiveRecordingSnapshot RecordingStatus => Volatile.Read(ref _status);
    internal bool SaveRecordingOnCallEnd { get; init; } = true;
    public event EventHandler<LiveRecordingChangedEventArgs>? RecordingChanged;
    private void SetStatus(LiveRecordingState state, LiveRecordingFailure? failure = null)
    {
        var value = _status with { State = state, Failure = failure }; Volatile.Write(ref _status, value);
        foreach (var handler in RecordingChanged?.GetInvocationList() ?? [])
            try { ((EventHandler<LiveRecordingChangedEventArgs>)handler)(this, new(value)); } catch { }
    }
    public async Task StartLiveAsync(Guid callId, CancellationToken cancellationToken)
    {
        if (callId == Guid.Empty) throw new ArgumentException("Ein laufendes Gespräch ist erforderlich.", nameof(callId));
        CancellationTokenSource startup;
        lock (_gate)
        {
            if (_closing.IsCancellationRequested) throw new TelephonyException("RecordingUnavailable");
            startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
        }
        using var linked = startup;
        await _commands.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            lock (_gate) _startup = linked;
            linked.Token.ThrowIfCancellationRequested();
            if (_recording is { State: PcmRecordingState.Capturing or PcmRecordingState.Stopping }) throw new TelephonyException("RecordingAlreadyActive");
            if (_legacyRecording is { State: PcmRecordingState.Capturing or PcmRecordingState.Stopping }) throw new TelephonyException("RecordingAlreadyActive");
            if (_recording is { } previous)
            {
                try { await previous.DisposeAsync().ConfigureAwait(false); }
                catch (PcmRecordingException) when (!previous.HasPendingPersistence) { }
                _recording = null;
            }
            var id = Guid.NewGuid(); _status = new(callId, id, LiveRecordingState.Starting); SetStatus(LiveRecordingState.Starting);
            try
            {
                if (inner.PcmSource is not IConversationPcmFailureSource source) throw new TelephonyException("RecordingUnavailable");
                var pattern = paths.RecordingFileNamePattern;
                var started = _clock.GetLocalNow();
                CallHistory? history = null;
                string? companyName = null;
                var usesCompany = pattern.Contains("{Mandant}", StringComparison.Ordinal);
                if (_calls is not null && (usesCompany || pattern.Contains("{Richtung}", StringComparison.Ordinal) || pattern.Contains("{Rufnummer}", StringComparison.Ordinal)))
                {
                    try
                    {
                        history = (await _calls.GetAsync(callId, linked.Token).ConfigureAwait(false))?.History;
                        if (usesCompany && history is not null)
                        {
                            companyName = history.Parties.FirstOrDefault(party => party.IsSelected)?.CompanyDisplayName;
                            if (string.IsNullOrWhiteSpace(companyName) && history.Call.Company is { } key && _companies is not null)
                                companyName = (await _companies.GetAsync(key, linked.Token).ConfigureAwait(false))?.Company.DisplayName;
                        }
                    }
                    catch (WawiCallPro.Database.DatabaseOperationException) { }
                }
                var stem = RecordingFileName.Format(pattern, started, history?.Call.Direction, id, history?.Call.RemoteAddress, companyName);
                var wavePath = ReserveWavePath(stem, linked.Token);
                _recording = await live.StartAsync(source, new(callId, id, wavePath, Layout: ConversationWaveLayout.MixedMono),
                    linked.Token).ConfigureAwait(false);
                linked.Token.ThrowIfCancellationRequested();
                SetStatus(LiveRecordingState.Recording);
                _watch = WatchInputAsync(_recording, _closing.Token);
            }
            catch (Exception error)
            {
                SetStatus(LiveRecordingState.Failed, ClassifyFailure(error));
                try
                {
                    if (_recording is { } late) { _recording = null; await late.DisposeAsync().ConfigureAwait(false); }
                }
                finally { ReleaseWavePath(); }
                throw;
            }
        }
        finally { lock (_gate) _startup = null; _commands.Release(); }
    }

    private string ReserveWavePath(string stem, CancellationToken token)
    {
        for (var number = 1; ; number++)
        {
            token.ThrowIfCancellationRequested();
            var candidate = number == 1 ? stem : stem + "_" + number.ToString(CultureInfo.InvariantCulture);
            var path = paths.ResolveRecordingPath(candidate + ".wav");
            var pathHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
            // Keep the named handle open until the recording finishes so other hosts can choose another name.
            Semaphore reservation;
            bool created;
            try { reservation = new Semaphore(1, 1, @"Global\WawiCallPro.RecordingName." + pathHash, out created); }
            catch (UnauthorizedAccessException) { continue; }
            if (created && !RecordingExtensions.Any(extension =>
            {
                var artifact = Path.ChangeExtension(path, extension);
                return File.Exists(artifact) || Directory.Exists(artifact);
            }))
            {
                _wavePathReservation = reservation;
                return path;
            }
            reservation.Dispose();
        }
    }

    private void ReleaseWavePath()
    {
        _wavePathReservation?.Dispose();
        _wavePathReservation = null;
    }
    public void CancelPendingStart() { lock (_gate) _startup?.Cancel(); }
    private async Task WatchInputAsync(LivePcmRecording recording, CancellationToken closing)
    {
        try
        {
            while (ReferenceEquals(_recording, recording) && recording.State == PcmRecordingState.Capturing
                && RecordingStatus.State == LiveRecordingState.Recording)
                await Task.Delay(100, closing).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { return; }
        if (recording.State != PcmRecordingState.Failed) return;
        // Persist the input failure and retire its subscription promptly, while the conversation stays connected.
        await _commands.WaitAsync().ConfigureAwait(false);
        try
        {
            if (ReferenceEquals(_recording, recording))
            {
                try { await StopCoreAsync().ConfigureAwait(false); }
                catch (Exception) { } // StopCore reports the failure through RecordingChanged.
            }
        }
        finally { _commands.Release(); }
    }
    public async Task StopLiveAsync(CancellationToken cancellationToken)
    {
        await _commands.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await StopCoreAsync().ConfigureAwait(false); }
        finally { _commands.Release(); }
    }

    public async Task PrepareConferenceAsync(CancellationToken cancellationToken)
    {
        CancelPendingStart();
        await _commands.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_legacyRecording is { State: PcmRecordingState.Capturing or PcmRecordingState.Stopping })
                throw new TelephonyException("ConferenceRecordingActive");
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally { _commands.Release(); }
    }
    private async Task StopCoreAsync()
    {
        if (_recording is not { } recording) return;
        SetStatus(LiveRecordingState.Stopping);
        try
        {
            try { await recording.StopAsync().ConfigureAwait(false); }
            finally { await recording.DisposeAsync().ConfigureAwait(false); }
            SetStatus(LiveRecordingState.Completed);
        }
        catch (Exception error)
        {
            SetStatus(LiveRecordingState.Failed, ClassifyFailure(error));
            throw;
        }
        finally { _recording = null; ReleaseWavePath(); }
    }
    private static LiveRecordingFailure ClassifyFailure(Exception error) => error switch
    {
        OperationCanceledException => LiveRecordingFailure.Cancelled,
        TimeoutException => LiveRecordingFailure.SignalMissing,
        PcmRecordingException { Failure: PcmRecordingFailure.FileFailure or PcmRecordingFailure.MixingFailed }
            or WawiCallPro.Database.DatabaseOperationException or WawiCallPro.Database.Contracts.RepositoryConflictException
            or RecordingPersistenceException or IOException or UnauthorizedAccessException => LiveRecordingFailure.StorageFailed,
        PcmRecordingException => LiveRecordingFailure.InputFailed,
        TelephonyException { Code: "RecordingUnavailable" } => LiveRecordingFailure.Unavailable,
        _ => LiveRecordingFailure.Unexpected
    };

    public async Task<IDuplexPcmRecording> StartRecordingAsync(DuplexPcmRecordingRequest request, CancellationToken cancellationToken = default)
    {
        await _commands.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_closing.IsCancellationRequested) throw new ObjectDisposedException(nameof(LiveRecordingMediaSession));
            if (_recording is not null) throw new TelephonyException("RecordingAlreadyActive");
            return _legacyRecording = await _legacy.StartRecordingAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally { _commands.Release(); }
    }
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_dispose is not null) return new(_dispose);
            _closing.Cancel();
            return new(_dispose ??= DisposeCoreAsync());
        }
    }
    private async Task DisposeCoreAsync()
    {
        await _commands.WaitAsync().ConfigureAwait(false);
        try { try { await EndRecordingOnMediaCloseAsync().ConfigureAwait(false); } finally { await _legacy.DisposeAsync().ConfigureAwait(false); } }
        finally { _commands.Release(); await _watch.ConfigureAwait(false); _closing.Dispose(); }
    }

    private async Task EndRecordingOnMediaCloseAsync()
    {
        if (_recording is not { } recording) return;
        if (SaveRecordingOnCallEnd || recording.State == PcmRecordingState.Failed)
        {
            await StopCoreAsync().ConfigureAwait(false);
            return;
        }

        try
        {
            await recording.DisposeAsync().ConfigureAwait(false);
            SetStatus(LiveRecordingState.NotSaved);
        }
        catch (Exception error)
        {
            SetStatus(LiveRecordingState.Failed, ClassifyFailure(error));
            throw;
        }
        finally { _recording = null; ReleaseWavePath(); }
    }
}

/// <summary>Production hosts share one factory; each call receives one independently owned media/recording scope.</summary>
public sealed class LivePersistedSipMediaSessionFactory(WindowsSipMediaSessionFactory media,
    IPersistedDuplexPcmRecordingFactory recordings, LivePcmRecordingFactory live, ApplicationPaths paths) : ISipMediaSessionFactory, ISipConferenceMediaFactory
{
    private readonly ICallRepository? _calls;
    private readonly ICompanyRepository? _companies;
    private readonly TimeProvider _clock = TimeProvider.System;

    public LivePersistedSipMediaSessionFactory(WindowsSipMediaSessionFactory media, IPersistedDuplexPcmRecordingFactory recordings,
        LivePcmRecordingFactory live, ApplicationPaths paths, ICallRepository calls, TimeProvider clock)
        : this(media, recordings, live, paths, calls, clock, null)
    {
    }

    public LivePersistedSipMediaSessionFactory(WindowsSipMediaSessionFactory media, IPersistedDuplexPcmRecordingFactory recordings,
        LivePcmRecordingFactory live, ApplicationPaths paths, ICallRepository calls, TimeProvider clock,
        ICompanyRepository? companies)
        : this(media, recordings, live, paths)
    {
        _calls = calls;
        _clock = clock;
        _companies = companies;
    }

    public ISipMediaSession Create(SipAccountOptions account, AudioDeviceSettings devices) =>
        new LiveRecordingMediaSession((ISipPcmMediaSession)media.Create(account, devices), recordings, live, paths, _calls, _clock, _companies)
        {
            SaveRecordingOnCallEnd = devices.SaveRecordingOnCallEnd
        };

    public Task<IAsyncDisposable> JoinAsync(ISipMediaSession first, ISipMediaSession second) => media.JoinAsync(first, second);
}
