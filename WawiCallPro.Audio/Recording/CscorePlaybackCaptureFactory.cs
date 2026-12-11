using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CSCore;
using CSCore.CoreAudioAPI;
using Microsoft.Extensions.Logging;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Audio;

/// <summary>CSCore WASAPI loopback with the original capture packet clock. No device is opened by construction.</summary>
public sealed class CscorePlaybackCaptureFactory(TimeProvider clock) : IPlaybackPcmCaptureFactory
{
    private readonly ILogger? _log;
    // The CSCore enum in use defines TimestampError as 0x3 (Discontinuity | Silent).
    // WASAPI's AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR is the independent bit 0x4.
    private const AudioClientBufferFlags WasapiTimestampError = (AudioClientBufferFlags)0x4;

    public CscorePlaybackCaptureFactory(TimeProvider clock, ILogger<CscorePlaybackCaptureFactory> log) : this(clock) => _log = log;

    public async Task<IPlaybackPcmCapture> StartAsync(string? deviceId, DateTimeOffset epoch, IPlaybackPcmObserver observer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observer);
        if (epoch.Offset != TimeSpan.Zero || epoch > clock.GetUtcNow()) throw new ArgumentException("Eine gültige UTC-Aufnahmeepoche ist erforderlich.");
        cancellationToken.ThrowIfCancellationRequested();
        var capture = new Capture(deviceId, epoch, observer, clock, cancellationToken, _log);
        try { await capture.Ready.WaitAsync(cancellationToken).ConfigureAwait(false); return capture; }
        catch
        {
            await capture.DisposeAsync().ConfigureAwait(false);
            try { await capture.Completion.ConfigureAwait(false); } catch { }
            throw;
        }
    }

    private enum CaptureStage
    {
        OpenEndpoint, OpenClient, ReadFormat, ValidateFormat, InitializeClient, OpenPacketClient, StartClient,
        GetNextPacketSize, GetBuffer, ValidatePacket, CopyPacket, ReleaseBuffer, MapTimeline, DecodePacket,
        AppendPcm, StopClient, DisposeClient
    }

    private sealed class Capture : IPlaybackPcmCapture
    {
        private readonly CancellationTokenSource _stopping;
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task _worker;
        private readonly object _gate = new();
        private readonly ILogger? _log;
        private Task? _dispose;
        public Task Ready => _ready.Task;
        public Task Completion => _completion.Task;
        internal Capture(string? deviceId, DateTimeOffset epoch, IPlaybackPcmObserver observer, TimeProvider clock,
            CancellationToken token, ILogger? log)
        {
            _log = log;
            _stopping = CancellationTokenSource.CreateLinkedTokenSource(token);
            _worker = Task.Factory.StartNew(() => Run(deviceId, epoch, observer, clock), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        private void Run(string? deviceId, DateTimeOffset epoch, IPlaybackPcmObserver observer, TimeProvider clock)
        {
            var stage = CaptureStage.OpenEndpoint;
            var packetCount = 0L;
            var totalFrames = 0L;
            var frames = 0;
            var flags = default(AudioClientBufferFlags);
            var devicePosition = 0L;
            var qpc = 0L;
            PlaybackPacketTimeline? timeline = null;
            try
            {
                OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackOpening, default, default,
                    (CallMediaField.EpochUtcTicks, epoch.UtcTicks), (CallMediaField.DefaultEndpoint, deviceId is null ? 1 : 0));
                using var enumerator = new MMDeviceEnumerator();
                using var device = deviceId is null ? MMDeviceEnumerator.DefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) : enumerator.GetDevice(deviceId);
                stage = CaptureStage.OpenClient;
                using var client = AudioClient.FromMMDevice(device);
                stage = CaptureStage.ReadFormat;
                var format = client.GetMixFormat();
                OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackFormat, default, default,
                    (CallMediaField.EpochUtcTicks, epoch.UtcTicks), (CallMediaField.SampleRate, format.SampleRate),
                    (CallMediaField.Bits, format.BitsPerSample), (CallMediaField.Channels, format.Channels),
                    (CallMediaField.BlockAlign, format.BlockAlign), (CallMediaField.Format, (int)format.WaveFormatTag));
                stage = CaptureStage.ValidateFormat;
                _ = PlaybackPacketPcm.GetEncoding(format);
                stage = CaptureStage.InitializeClient;
                client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.StreamFlagsLoopback, 2_000_000, 0, format, Guid.Empty);
                stage = CaptureStage.OpenPacketClient;
                using var packets = AudioCaptureClient.FromAudioClient(client);
                var first = Stopwatch.GetTimestamp();
                var referenceUtc = clock.GetUtcNow();
                var last = Stopwatch.GetTimestamp();
                var referenceQpc = (long)(((Int128)first + last) * TimeSpan.TicksPerSecond / (2 * Stopwatch.Frequency));
                timeline = new PlaybackPacketTimeline(format.SampleRate, referenceQpc, referenceUtc - epoch);
                var started = false;
                try
                {
                    _stopping.Token.ThrowIfCancellationRequested();
                    stage = CaptureStage.StartClient;
                    client.Start(); started = true; _ready.TrySetResult();
                    OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackStarted, default, default,
                        (CallMediaField.EpochUtcTicks, epoch.UtcTicks), (CallMediaField.Qpc100Ns, referenceQpc),
                        (CallMediaField.PositionTicks, (referenceUtc - epoch).Ticks));
                    while (!_stopping.IsCancellationRequested)
                    {
                        stage = CaptureStage.GetNextPacketSize;
                        while (!_stopping.IsCancellationRequested && packets.GetNextPacketSize() > 0)
                        {
                            byte[]? bytes = null;
                            try
                            {
                                stage = CaptureStage.GetBuffer;
                                var pointer = packets.GetBuffer(out frames, out flags, out devicePosition, out qpc);
                                packetCount++;
                                var silent = (flags & AudioClientBufferFlags.Silent) != 0;
                                int length;
                                try
                                {
                                    stage = CaptureStage.ValidatePacket;
                                    if (frames is < 1 || frames > format.SampleRate / 2 || (flags & WasapiTimestampError) != 0)
                                        throw new PcmRecordingException(PcmRecordingFailure.TimelineConflict);
                                    if (!silent && pointer == IntPtr.Zero) throw new PcmRecordingException(PcmRecordingFailure.InvalidBlock);
                                    stage = CaptureStage.CopyPacket;
                                    length = checked(frames * format.BlockAlign);
                                    bytes = ArrayPool<byte>.Shared.Rent(length);
                                    if (!silent) Marshal.Copy(pointer, bytes, 0, length);
                                }
                                finally
                                {
                                    try { packets.ReleaseBuffer(frames); }
                                    catch { stage = CaptureStage.ReleaseBuffer; throw; }
                                }

                                // Only the owned copy is needed for timeline checks, decoding and the observer.
                                stage = CaptureStage.MapTimeline;
                                var start = timeline.Map(devicePosition, qpc, frames, (flags & AudioClientBufferFlags.DataDiscontinuity) != 0);
                                var pcm = ArrayPool<short>.Shared.Rent(frames);
                                try
                                {
                                    stage = CaptureStage.DecodePacket;
                                    PlaybackPacketPcm.Decode(bytes.AsSpan(0, length), format, pcm.AsSpan(0, frames), silent);
                                    var offset = start.Ticks < 0 ? (int)Int128.Min(frames, ((Int128)(-start.Ticks) * format.SampleRate + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond) : 0;
                                    while (offset < frames && !_stopping.IsCancellationRequested)
                                    {
                                        var count = Math.Min(format.SampleRate / 10, frames - offset);
                                        var position = start + TimeSpan.FromTicks((long)((Int128)offset * TimeSpan.TicksPerSecond / format.SampleRate));
                                        stage = CaptureStage.AppendPcm;
                                        if (!observer.TryObserve(position, format.SampleRate, pcm.AsSpan(offset, count)))
                                            throw new PcmRecordingException(PcmRecordingFailure.TimelineConflict);
                                        offset += count;
                                    }
                                }
                                finally { ArrayPool<short>.Shared.Return(pcm, true); }
                                totalFrames += frames;
                                if (packetCount <= 3 || packetCount % 2048 == 0)
                                    OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackPacket, default, default,
                                        (CallMediaField.EpochUtcTicks, epoch.UtcTicks), (CallMediaField.PacketCount, packetCount),
                                        (CallMediaField.Frames, frames), (CallMediaField.TotalFrames, totalFrames),
                                        (CallMediaField.Position, devicePosition), (CallMediaField.Qpc100Ns, qpc), (CallMediaField.Flags, (int)flags),
                                        (CallMediaField.PositionTicks, start.Ticks), (CallMediaField.DeviceRate, timeline.DeviceRate ?? 0));
                            }
                            finally { if (bytes is not null) ArrayPool<byte>.Shared.Return(bytes, true); }
                            stage = CaptureStage.GetNextPacketSize;
                        }
                        _stopping.Token.WaitHandle.WaitOne(5);
                    }
                }
                finally
                {
                    if (started)
                    {
                        try { client.Stop(); }
                        catch { stage = CaptureStage.StopClient; throw; }
                    }
                }
                stage = CaptureStage.DisposeClient;
                OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackStopped, default, default,
                    (CallMediaField.EpochUtcTicks, epoch.UtcTicks), (CallMediaField.PacketCount, packetCount),
                    (CallMediaField.TotalFrames, totalFrames));
                _completion.TrySetResult();
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            { _ready.TrySetCanceled(_stopping.Token); _completion.TrySetResult(); }
            catch (Exception error)
            {
                OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.LoopbackFailed, default, default,
                    (CallMediaField.EpochUtcTicks, epoch.UtcTicks), (CallMediaField.Stage, (int)stage),
                    (CallMediaField.HResult, error.HResult),
                    (CallMediaField.PcmFailure, error is PcmRecordingException pcm ? (int)pcm.Failure : -1),
                    (CallMediaField.PacketCount, packetCount), (CallMediaField.Frames, frames),
                    (CallMediaField.Position, devicePosition), (CallMediaField.Qpc100Ns, qpc), (CallMediaField.Flags, (int)flags),
                    (CallMediaField.TimelineRejection, (int?)timeline?.Rejection ?? 0),
                    (CallMediaField.PreviousEndFrame, timeline?.PreviousEndFrame ?? 0),
                    (CallMediaField.DeviceRate, timeline?.DeviceRate ?? 0));
                try { observer.OnFailure(); } catch { }
                var safe = new PcmRecordingException(PcmRecordingFailure.TimelineConflict);
                _ready.TrySetException(safe); _completion.TrySetException(safe);
            }
        }
        public ValueTask DisposeAsync() { lock (_gate) return new(_dispose ??= DisposeCoreAsync()); }
        private async Task DisposeCoreAsync()
        {
            try { await _stopping.CancelAsync().ConfigureAwait(false); await _worker.ConfigureAwait(false); }
            finally { _stopping.Dispose(); }
        }
    }
}

internal enum PlaybackTimelineRejection
{
    None, InvalidPacket, Discontinuity, DevicePositionBeforeStart, QpcReversed, FrameOverlap, ClockDrift, OutsideRecordingRange
}

/// <summary>Anchors the device counter to QPC and converts its positions to PCM frames.</summary>
public sealed class PlaybackPacketTimeline(int sampleRate, long referenceQpc, TimeSpan referenceOffset)
{
    private static readonly int[] AudioClockRates =
        [8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000, 64000, 88200, 96000, 176400, 192000];
    private bool _started, _firstPacketDiscontinuous;
    private long _firstDevice, _firstQpc, _lastQpc;
    private Int128 _startFrame, _endFrame;
    private int? _deviceRate;
    internal int? DeviceRate => _deviceRate;
    internal long PreviousEndFrame => (long)_endFrame;
    internal PlaybackTimelineRejection Rejection { get; private set; }

    public TimeSpan Map(long devicePosition, long qpc, int frames, bool discontinuity)
    {
        Rejection = PlaybackTimelineRejection.None;
        if (sampleRate is < 8000 or > 192000 || frames is < 1 || frames > sampleRate / 2 || devicePosition < 0 || qpc <= 0)
            throw Reject(PlaybackTimelineRejection.InvalidPacket);
        var continuing = _started;
        if (continuing)
        {
            if (devicePosition < _firstDevice) throw Reject(PlaybackTimelineRejection.DevicePositionBeforeStart);
            if (qpc < _lastQpc) throw Reject(PlaybackTimelineRejection.QpcReversed);
        }
        if (!_started)
        {
            _firstDevice = devicePosition;
            _firstQpc = qpc;
            _firstPacketDiscontinuous = discontinuity;
            _started = true;
        }
        var deviceOffset = devicePosition - _firstDevice;
        var confirmedPartialStart = false;
        if (_endFrame > 0 && _deviceRate is null)
        {
            _deviceRate = ConfirmTransportRate(deviceOffset, qpc - _firstQpc);
            if (_deviceRate == sampleRate && _firstPacketDiscontinuous && frames > _endFrame && deviceOffset > 0 && deviceOffset < _endFrame)
            {
                _deviceRate = ConfirmTransportRateAfterPartialStart(deviceOffset, qpc - _firstQpc, frames);
                confirmedPartialStart = _deviceRate != sampleRate;
            }
        }
        var deviceRate = _deviceRate ?? sampleRate;
        var frameOffset = ((Int128)deviceOffset * sampleRate + deviceRate / 2) / deviceRate;
        if (frameOffset < _endFrame) throw Reject(PlaybackTimelineRejection.FrameOverlap);

        // A flagged packet can follow an ordinary device overrun. Keep its absolute position so
        // the missing frames stay silent, but only when both clocks agree across the short gap.
        if (continuing && discontinuity && !confirmedPartialStart)
        {
            var gap = frameOffset - _endFrame;
            var expected = (frameOffset - _startFrame) * TimeSpan.TicksPerSecond / sampleRate;
            if (gap > sampleRate / 4 || Int128.Abs((Int128)qpc - _lastQpc - expected) > TimeSpan.FromMilliseconds(5).Ticks)
                throw Reject(PlaybackTimelineRejection.Discontinuity);
        }

        var elapsed = frameOffset * TimeSpan.TicksPerSecond / sampleRate;
        if (Int128.Abs((Int128)qpc - _firstQpc - elapsed) > TimeSpan.FromMilliseconds(50).Ticks)
            throw Reject(PlaybackTimelineRejection.ClockDrift);
        var ticks = (Int128)referenceOffset.Ticks + _firstQpc - referenceQpc + elapsed;
        if (ticks < -TimeSpan.FromSeconds(2).Ticks || ticks + (Int128)frames * TimeSpan.TicksPerSecond / sampleRate > TimeSpan.FromHours(8).Ticks)
            throw Reject(PlaybackTimelineRejection.OutsideRecordingRange);
        _startFrame = frameOffset;
        _endFrame = frameOffset + frames;
        _lastQpc = qpc;
        return TimeSpan.FromTicks((long)ticks);
    }

    private PcmRecordingException Reject(PlaybackTimelineRejection rejection)
    {
        Rejection = rejection;
        return new(PcmRecordingFailure.TimelineConflict);
    }

    private int ConfirmTransportRate(long deviceOffset, long qpcElapsed)
    {
        // A Bluetooth endpoint can return mix-rate PCM while its position counts transport samples.
        // QPC must corroborate one full packet, and the step must correspond to a known audio rate.
        var firstPacketFrames = (int)_endFrame;
        if (deviceOffset == firstPacketFrames || deviceOffset == 0) return sampleRate;
        var rateNumerator = (Int128)deviceOffset * sampleRate;
        foreach (var rate in AudioClockRates)
        {
            if (rateNumerator != (long)firstPacketFrames * rate) continue;

            var packetTicks = (long)firstPacketFrames * TimeSpan.TicksPerSecond / sampleRate;
            var unscaledTicks = deviceOffset * TimeSpan.TicksPerSecond / sampleRate;
            var tolerance = Math.Min(TimeSpan.TicksPerMillisecond * 2, Math.Abs(packetTicks - unscaledTicks) / 4);
            return Math.Abs(qpcElapsed - packetTicks) <= tolerance ? rate : sampleRate;
        }
        return sampleRate;
    }

    private int ConfirmTransportRateAfterPartialStart(long deviceOffset, long qpcElapsed, int nextPacketFrames)
    {
        // Loopback can begin with a short, discontinuous packet on an already running endpoint.
        // The counter still advances by a full period, so corroborate that period with the next packet and QPC.
        var periodTicks = (long)nextPacketFrames * TimeSpan.TicksPerSecond / sampleRate;
        var unscaledTicks = deviceOffset * TimeSpan.TicksPerSecond / sampleRate;
        var error = Math.Abs(qpcElapsed - periodTicks);
        if (error > Math.Min(periodTicks / 2, TimeSpan.FromMilliseconds(5).Ticks) || error >= Math.Abs(qpcElapsed - unscaledTicks))
            return sampleRate;

        return AudioClockRates.FirstOrDefault(rate => deviceOffset * sampleRate == (long)nextPacketFrames * rate, sampleRate);
    }
}

/// <summary>Bounded render-packet conversion. Every output frame is one downmixed mono PCM16 sample.</summary>
public static class PlaybackPacketPcm
{
    public static AudioEncoding GetEncoding(WaveFormat format)
    {
        var encoding = format.WaveFormatTag;
        if (format is WaveFormatExtensible extended)
            encoding = extended.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71") ? AudioEncoding.IeeeFloat
                : extended.SubFormat == new Guid("00000001-0000-0010-8000-00aa00389b71") ? AudioEncoding.Pcm : AudioEncoding.Unknown;
        if (format.SampleRate is < 8000 or > 192000 || format.Channels is < 1 or > 8
            || format.BlockAlign != format.Channels * format.BitsPerSample / 8
            || !(encoding == AudioEncoding.IeeeFloat && format.BitsPerSample == 32 || encoding == AudioEncoding.Pcm && format.BitsPerSample is 16 or 24 or 32))
            throw new PcmRecordingException(PcmRecordingFailure.InvalidBlock);
        return encoding;
    }
    public static void Decode(ReadOnlySpan<byte> input, WaveFormat format, Span<short> output, bool silent)
    {
        var encoding = GetEncoding(format);
        if (input.Length % format.BlockAlign != 0 || output.Length != input.Length / format.BlockAlign || output.Length > format.SampleRate / 2)
            throw new PcmRecordingException(PcmRecordingFailure.InvalidBlock);
        if (silent) { output.Clear(); return; }
        var bytes = format.BitsPerSample / 8;
        for (var frame = 0; frame < output.Length; frame++)
        {
            double sum = 0;
            for (var channel = 0; channel < format.Channels; channel++)
            {
                var data = input.Slice(frame * format.BlockAlign + channel * bytes, bytes);
                var value = encoding == AudioEncoding.IeeeFloat ? BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data)) * 32768.0
                    : bytes == 2 ? BinaryPrimitives.ReadInt16LittleEndian(data)
                    : bytes == 3 ? ((data[0] << 8 | data[1] << 16 | data[2] << 24) >> 8) / 256.0
                    : BinaryPrimitives.ReadInt32LittleEndian(data) / 65536.0;
                if (!double.IsFinite(value)) throw new PcmRecordingException(PcmRecordingFailure.InvalidBlock);
                sum += value;
            }
            output[frame] = (short)Math.Clamp(Math.Round(sum / format.Channels, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);
        }
    }
}
