using Microsoft.Extensions.Logging;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Audio;

/// <summary>Combines RTP-timed local PCM with QPC-timed playback capture in the existing PCM recording/mixer.</summary>
public sealed class PlaybackDuplexRecordingFactory(IPcmRecordingSessionFactory sessions,
    ISentPcmRecordingBindingFactory sentBindings, IPlaybackPcmCaptureFactory capture, TimeProvider clock)
{
    private static readonly TimeSpan PlaybackReadyTimeout = TimeSpan.FromSeconds(3);
    private readonly ILogger? _log;

    public PlaybackDuplexRecordingFactory(IPcmRecordingSessionFactory sessions, ISentPcmRecordingBindingFactory sentBindings,
        IPlaybackPcmCaptureFactory capture, TimeProvider clock, ILogger<PlaybackDuplexRecordingFactory> log)
        : this(sessions, sentBindings, capture, clock) => _log = log;

    public async Task<IDuplexPcmRecording> StartAsync(PlaybackRecordingSource source, DuplexPcmRecordingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Recording); ArgumentNullException.ThrowIfNull(request.Sent);
        if (request.RecordingEpochUtc is not { } epoch || epoch.Offset != TimeSpan.Zero || epoch > clock.GetUtcNow()
            || request.Sent.RtpClockRate is < 1 or > 192000 || request.Sent.RecordingOffset < TimeSpan.FromSeconds(-2)
            || request.Sent.RecordingOffset >= TimeSpan.FromHours(8))
            throw new ArgumentException("Eine gültige gemeinsame Aufnahmeepoche und ein gültiger Sendeanker sind erforderlich.");
        cancellationToken.ThrowIfCancellationRequested();
        var session = await sessions.StartAsync(request.Recording, cancellationToken).ConfigureAwait(false);
        ISentPcmRecordingBinding? sent = null;
        IPlaybackPcmCapture? playback = null;
        CancellationTokenRegistration changed = default;
        try
        {
            if (session is not IPcmRecordingInputGuard guard) throw new PcmRecordingException(PcmRecordingFailure.TimelineConflict);
            var observer = new PlaybackObserver(session, guard);
            sent = sentBindings.Attach(source.Sent, session, request.Sent);
            var binding = source.ReadBinding();
            if (binding.WhenReady is not null)
            {
                OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackWaitingForOutput, request.Recording.CallId,
                    request.Recording.RecordingId, (CallMediaField.EpochUtcTicks, epoch.UtcTicks));
                binding = await WaitForPlaybackBindingAsync(source, binding, cancellationToken).ConfigureAwait(false);
            }
            changed = binding.Changed.Register(() =>
            {
                OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackOutputChanged, request.Recording.CallId,
                    request.Recording.RecordingId, (CallMediaField.EpochUtcTicks, epoch.UtcTicks));
                observer.OnFailure();
            });
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, binding.Changed);
            playback = await capture.StartAsync(binding.DeviceId, epoch, observer, startup.Token).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (session.State != PcmRecordingState.Capturing || playback.Completion.IsCompleted || sent.Completion.IsCompleted)
                throw new PcmRecordingException(session.Failure ?? PcmRecordingFailure.TimelineConflict);
            return new Recording(session, sent, playback, changed, guard, request.Recording, _log);
        }
        catch (Exception error)
        {
            OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackBindingFailed, request.Recording.CallId,
                request.Recording.RecordingId, (CallMediaField.EpochUtcTicks, epoch.UtcTicks),
                (CallMediaField.State, (int)session.State), (CallMediaField.PcmFailure, (int?)session.Failure ?? -1),
                (CallMediaField.CaptureTaskStatus, (int?)playback?.Completion.Status ?? -1),
                (CallMediaField.SentTaskStatus, (int?)sent?.Completion.Status ?? -1),
                (CallMediaField.HResult, error.HResult));
            changed.Dispose();
            try { if (playback is not null) await playback.DisposeAsync().ConfigureAwait(false); }
            finally
            {
                try { if (sent is not null) await sent.DisposeAsync().ConfigureAwait(false); }
                finally { await session.DisposeAsync().ConfigureAwait(false); }
            }
            throw;
        }
    }

    private async Task<PlaybackDeviceBinding> WaitForPlaybackBindingAsync(PlaybackRecordingSource source,
        PlaybackDeviceBinding binding, CancellationToken cancellationToken)
    {
        var started = clock.GetTimestamp();
        while (binding.WhenReady is { } ready)
        {
            var remaining = PlaybackReadyTimeout - clock.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero) throw new TimeoutException();
            await ready.WaitAsync(remaining, clock, cancellationToken).ConfigureAwait(false);
            binding = source.ReadBinding();
        }
        return binding;
    }

    private sealed class PlaybackObserver(IPcmRecordingSession session, IPcmRecordingInputGuard guard) : IPlaybackPcmObserver
    {
        public bool TryObserve(TimeSpan position, int sampleRate, ReadOnlySpan<short> samples) =>
            session.TryAppend(ConversationAudioSide.Received, position, sampleRate, samples);
        public void OnFailure() => guard.RejectInput(PcmRecordingFailure.TimelineConflict);
    }

    private sealed class Recording : IDuplexPcmRecording, IRecordingInputDrain
    {
        private readonly IPcmRecordingSession _session;
        private readonly ISentPcmRecordingBinding _sent;
        private readonly IPlaybackPcmCapture _playback;
        private readonly CancellationTokenRegistration _deviceChanged;
        private readonly IPcmRecordingInputGuard _guard;
        private readonly PcmRecordingRequest _request;
        private readonly ILogger? _log;
        private readonly object _gate = new();
        private Task<PcmRecordingResult>? _stop;
        private Task? _dispose;
        private Task? _detach;
        public async Task<long> DrainInputAsync()
        {
            await DrainOnceAsync().ConfigureAwait(false);
            return (_session as IPcmRecordingInputExtent)?.InputFrameCount
                ?? throw new PcmRecordingException(PcmRecordingFailure.TimelineConflict);
        }
        public PcmRecordingState State => _session.State;
        public PcmRecordingFailure? Failure => _session.Failure;
        public Task InputCompletion { get; }
        internal Recording(IPcmRecordingSession session, ISentPcmRecordingBinding sent, IPlaybackPcmCapture playback,
            CancellationTokenRegistration deviceChanged, IPcmRecordingInputGuard guard, PcmRecordingRequest request, ILogger? log)
        { _session = session; _sent = sent; _playback = playback; _deviceChanged = deviceChanged; _guard = guard; _request = request; _log = log; InputCompletion = ObserveAsync(); }

        private async Task ObserveAsync()
        {
            try
            {
                await Task.WhenAll(_playback.Completion, _sent.Completion).ConfigureAwait(false);
                if (await _sent.Completion.ConfigureAwait(false) is { } failure)
                {
                    OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackBindingFailed, _request.CallId,
                        _request.RecordingId, (CallMediaField.ObservationFailure, (int)failure));
                    _guard.RejectInput(PcmRecordingFailure.TimelineConflict);
                }
            }
            catch (Exception error)
            {
                OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackBindingFailed, _request.CallId, _request.RecordingId,
                    (CallMediaField.CaptureTaskStatus, (int)_playback.Completion.Status),
                    (CallMediaField.SentTaskStatus, (int)_sent.Completion.Status), (CallMediaField.HResult, error.HResult));
                _guard.RejectInput(PcmRecordingFailure.TimelineConflict);
            }
        }

        public Task<PcmRecordingResult> StopAsync(TimeSpan duration, CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                if (_stop is not null) return _stop;
                ObjectDisposedException.ThrowIf(_dispose is not null, this);
                var frames = duration.Ticks * (decimal)_request.SampleRate / TimeSpan.TicksPerSecond;
                if (duration <= TimeSpan.Zero || duration > TimeSpan.FromHours(8) || frames < 0.5m
                    || decimal.Round(frames, 0, MidpointRounding.AwayFromZero) * (_request.Layout == ConversationWaveLayout.SeparatedStereo ? 4 : 2) > int.MaxValue - 44)
                    throw new ArgumentOutOfRangeException(nameof(duration));
                return _stop = StopCoreAsync(duration, cancellationToken);
            }
        }

        private Task DrainOnceAsync() { lock (_gate) return _detach ??= DetachCoreAsync(); }
        private async Task DetachCoreAsync()
        {
            _deviceChanged.Dispose();
            try { await _playback.DisposeAsync().ConfigureAwait(false); }
            finally { await _sent.DisposeAsync().ConfigureAwait(false); }
            await InputCompletion.ConfigureAwait(false);
        }
        private async Task<PcmRecordingResult> StopCoreAsync(TimeSpan duration, CancellationToken token)
        {
            try { await DrainOnceAsync().ConfigureAwait(false); return await _session.StopAsync(duration, token).ConfigureAwait(false); }
            finally { await _session.DisposeAsync().ConfigureAwait(false); }
        }
        public ValueTask DisposeAsync()
        {
            lock (_gate) return new(_dispose ??= _stop is { } stop ? AwaitStopAsync(stop) : AbortAsync());
        }
        private static async Task AwaitStopAsync(Task stop) => await stop.ConfigureAwait(false);
        private async Task AbortAsync()
        {
            try { await DrainOnceAsync().ConfigureAwait(false); }
            finally { await _session.DisposeAsync().ConfigureAwait(false); }
        }
    }
}
