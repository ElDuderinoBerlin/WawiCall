using Microsoft.Extensions.Logging;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Audio;

/// <summary>One bounded preparation per explicit request; reuses the production journal, bindings and WAV pipeline.</summary>
public sealed class LivePcmRecordingFactory(IPersistedDuplexPcmRecordingFactory recordings, TimeProvider clock)
{
    private readonly ILogger? _log;

    public LivePcmRecordingFactory(IPersistedDuplexPcmRecordingFactory recordings, TimeProvider clock,
        ILogger<LivePcmRecordingFactory> log) : this(recordings, clock) => _log = log;

    public async Task<LivePcmRecording> StartAsync(IConversationPcmFailureSource source, PcmRecordingRequest request,
        CancellationToken cancellationToken = default)
    {
        var original = source is PlaybackRecordingSource playback ? playback.Sent : source;
        var preparation = new LiveRecordingPreparation(original, clock);
        IDuplexPcmRecording? recording = null;
        var lifetime = new CancellationTokenSource();
        using var startup = cancellationToken.Register(() => lifetime.Cancel());
        var stage = CallMediaStep.RecordingPreparing;
        OperationEvents.WriteCallMediaTrace(_log, stage, request.CallId, request.RecordingId,
            (CallMediaField.Loopback, source is PlaybackRecordingSource ? 1 : 0),
            (CallMediaField.EpochUtcTicks, preparation.EpochUtc.UtcTicks), (CallMediaField.SampleRate, request.SampleRate));
        try
        {
            await preparation.Ready.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            var calibrated = preparation.CreateRequest(request);
            stage = CallMediaStep.RecordingAnchored;
            OperationEvents.WriteCallMediaTrace(_log, stage, request.CallId, request.RecordingId,
                (CallMediaField.ElapsedMs, (long)preparation.GetElapsed().TotalMilliseconds),
                (CallMediaField.SentClockRate, calibrated.Sent.RtpClockRate),
                (CallMediaField.SentOffsetTicks, calibrated.Sent.RecordingOffset.Ticks),
                (CallMediaField.ReceivedClockRate, calibrated.Received.RtpClockRate),
                (CallMediaField.ReceivedOffsetTicks, calibrated.Received.RecordingOffset.Ticks));
            var input = source is PlaybackRecordingSource selected
                ? selected.WithSent(preparation) : (IConversationPcmFailureSource)preparation;
            recording = await recordings.StartAsync(input, calibrated, lifetime.Token).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.RecordingActive, request.CallId, request.RecordingId,
                (CallMediaField.State, (int)recording.State), (CallMediaField.ElapsedMs, (long)preparation.GetElapsed().TotalMilliseconds));
            return new LivePcmRecording(preparation, recording, request, lifetime)
            {
                DrainRtpPlayback = source is not PlaybackRecordingSource,
                Logger = _log
            };
        }
        catch (Exception error)
        {
            OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.RecordingFailed, request.CallId, request.RecordingId,
                (CallMediaField.Stage, (int)stage), (CallMediaField.ElapsedMs, (long)preparation.GetElapsed().TotalMilliseconds),
                (CallMediaField.ObservationFailure, (int?)preparation.LastFailure ?? -1),
                (CallMediaField.PcmFailure, error is PcmRecordingException pcm ? (int)pcm.Failure : -1),
                (CallMediaField.HResult, error.HResult), (CallMediaField.Cancelled, error is OperationCanceledException ? 1 : 0));
            try { await preparation.DisposeAsync().ConfigureAwait(false); }
            finally
            {
                try { if (recording is not null) await recording.DisposeAsync().ConfigureAwait(false); }
                finally { startup.Dispose(); lifetime.Dispose(); }
            }
            throw;
        }
    }
}

/// <summary>Stop fixes the monotonic end time before draining, then includes bounded in-flight audio.
/// UTC is metadata only. Disposal without Stop explicitly aborts instead of inventing a duration.</summary>
public sealed class LivePcmRecording(LiveRecordingPreparation preparation, IDuplexPcmRecording inner,
    PcmRecordingRequest request, CancellationTokenSource lifetime) : IAsyncDisposable
{
    private readonly object _gate = new();
    private Task<PcmRecordingResult>? _stop;
    private Task? _dispose;
    internal bool DrainRtpPlayback { get; init; } = true;
    internal ILogger? Logger { get; init; }
    public Guid RecordingId => request.RecordingId;
    public PcmRecordingState State => inner.State;
    public Task InputCompletion => inner.InputCompletion;
    public bool HasPendingPersistence => inner is IRecordingPersistenceStatus { HasPendingPersistence: true };
    public Task<PcmRecordingResult> StopAsync()
    {
        lock (_gate)
        {
            if (_stop is not null) return _stop;
            ObjectDisposedException.ThrowIf(_dispose is not null, this);
            return _stop = StopCoreAsync();
        }
    }
    private async Task<PcmRecordingResult> StopCoreAsync()
    {
        var stop = preparation.CaptureStop(DrainRtpPlayback, out var stoppedAt);
        var stage = CallMediaStep.RecordingStopping;
        OperationEvents.WriteCallMediaTrace(Logger, stage, request.CallId, request.RecordingId,
            (CallMediaField.ElapsedMs, (long)stoppedAt.TotalMilliseconds), (CallMediaField.State, (int)inner.State),
            (CallMediaField.PcmFailure, (int?)inner.Failure ?? -1));
        try
        {
            try { if (DrainRtpPlayback) await preparation.DrainReceivedPlaybackAsync(stop).ConfigureAwait(false); }
            finally { await preparation.DisposeAsync().ConfigureAwait(false); }
            if (inner is not IRecordingInputDrain drain) throw new PcmRecordingException(PcmRecordingFailure.TimelineConflict);
            var inputFrames = await drain.DrainInputAsync().ConfigureAwait(false);
            var stopFrames = (long)((Int128)stoppedAt.Ticks * request.SampleRate / TimeSpan.TicksPerSecond);
            var frames = Math.Max(inputFrames, stopFrames);
            stage = CallMediaStep.RecordingDrained;
            OperationEvents.WriteCallMediaTrace(Logger, stage, request.CallId, request.RecordingId,
                (CallMediaField.InputFrames, inputFrames), (CallMediaField.StopFrames, stopFrames), (CallMediaField.Frames, frames));
            if (frames < 1 || frames > 8L * 3600 * request.SampleRate) throw new PcmRecordingException(PcmRecordingFailure.TimelineConflict);
            var duration = TimeSpan.FromTicks((long)(((Int128)frames * TimeSpan.TicksPerSecond + request.SampleRate - 1) / request.SampleRate));
            if (duration - stoppedAt > LiveRecordingPreparation.MaximumInputLead)
                throw new PcmRecordingException(PcmRecordingFailure.TimelineConflict);
            await preparation.WaitForInputEndAsync(duration).ConfigureAwait(false);
            stage = CallMediaStep.RecordingFinalizing;
            var result = await inner.StopAsync(duration).ConfigureAwait(false);
            OperationEvents.WriteCallMediaTrace(Logger, CallMediaStep.RecordingCompleted, request.CallId, request.RecordingId,
                (CallMediaField.Frames, frames), (CallMediaField.ElapsedMs, (long)duration.TotalMilliseconds));
            return result;
        }
        catch (Exception error)
        {
            OperationEvents.WriteCallMediaTrace(Logger, CallMediaStep.RecordingFailed, request.CallId, request.RecordingId,
                (CallMediaField.Stage, (int)stage), (CallMediaField.ObservationFailure, (int?)preparation.LastFailure ?? -1),
                (CallMediaField.PcmFailure, error is PcmRecordingException pcm ? (int)pcm.Failure : (int?)inner.Failure ?? -1),
                (CallMediaField.HResult, error.HResult));
            throw;
        }
        finally { await inner.DisposeAsync().ConfigureAwait(false); }
    }
    public ValueTask DisposeAsync() { lock (_gate) return new(_dispose ??= DisposeCoreAsync()); }
    private async Task DisposeCoreAsync()
    {
        try
        {
            if (_stop is { } stopping) await stopping.ConfigureAwait(false);
            else
            {
                try { await preparation.DisposeAsync().ConfigureAwait(false); }
                finally { await inner.DisposeAsync().ConfigureAwait(false); }
            }
        }
        finally { lifetime.Dispose(); }
    }
}
