using System.Collections.Concurrent;
using System.Diagnostics;
using CSCore.SoundOut;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.G1Audio;

internal sealed class PlaybackEvidence(RtpPlayoutEvidence rtp) : IDisposable
{
    private const int MaxEvents = 16384;
    private readonly ConcurrentDictionary<int, Decoded> _pending = new();
    private readonly ConcurrentQueue<BufferEvent> _buffers = new();
    private readonly ConcurrentQueue<RenderEvent> _renders = new();
    private readonly ConcurrentDictionary<int, WasapiPlaybackConfiguration> _formats = new();
    private readonly Dictionary<RtpPcmPacketPosition, PacketPlayback> _packets = new();
    private readonly List<Latency> _matchedWindows = [];
    private int _bufferCount;
    private int _renderCount;

    internal bool HasLatencyBreakdown => _matchedWindows.Count >= 3;

    internal void Start()
    {
        PlaybackDiagnostics.BufferTransferred += OnTransfer;
        PlaybackDiagnostics.WasapiConfigured += OnConfiguration;
        PlaybackDiagnostics.WasapiReleased += OnRelease;
    }

    public void Dispose()
    {
        PlaybackDiagnostics.BufferTransferred -= OnTransfer;
        PlaybackDiagnostics.WasapiConfigured -= OnConfiguration;
        PlaybackDiagnostics.WasapiReleased -= OnRelease;
    }

    internal void DecodedPacket(RtpPcmPacketPosition packet, int rate, int samples, long timestamp) =>
        _pending[Environment.CurrentManagedThreadId] = new(packet, rate, samples * sizeof(short), timestamp);

    private void OnTransfer(PcmBufferTransfer transfer)
    {
        if (Interlocked.Increment(ref _bufferCount) > MaxEvents) return;
        var thread = Environment.CurrentManagedThreadId;
        if (transfer.IsWrite)
        {
            if (_pending.TryRemove(thread, out var decoded) && decoded.Bytes == transfer.TransferredBytes)
                _buffers.Enqueue(new(transfer, thread, decoded));
            return;
        }
        _buffers.Enqueue(new(transfer, thread, null));
    }

    private void OnConfiguration(WasapiPlaybackConfiguration format) =>
        _formats[Environment.CurrentManagedThreadId] = format;

    private void OnRelease(WasapiBufferRelease release)
    {
        if (Interlocked.Increment(ref _renderCount) <= MaxEvents)
            _renders.Enqueue(new(release, Environment.CurrentManagedThreadId));
    }

    internal void Prepare()
    {
        var entries = rtp.DecoderEntries();
        var buffers = _buffers.ToLookup(row => row.Transfer.Buffer, ReferenceEqualityComparer.Instance);
        var renders = _renders.OrderBy(row => row.Release.ReadStarted).ToLookup(row => row.Thread);
        foreach (var buffer in buffers)
        {
            var writes = buffer.Where(row => row.Decoded.HasValue).OrderBy(row => row.Transfer.BytePosition).ToArray();
            if (writes.Length == 0 || writes.Any(row => row.Transfer.OverwrittenBytes != 0)) continue;
            var reads = buffer.Where(row => !row.Transfer.IsWrite && row.Transfer.TransferredBytes > 0)
                .OrderBy(row => row.Transfer.BytePosition).ToArray();
            var reader = 0;
            foreach (var row in writes)
            {
                var decoded = row.Decoded!.Value;
                var position = row.Transfer.BytePosition;
                while (reader < reads.Length && reads[reader].Transfer.BytePosition + reads[reader].Transfer.TransferredBytes <= position)
                    reader++;
                if (reader == reads.Length) break;
                var read = reads[reader];
                if (position < read.Transfer.BytePosition || read.Transfer.Timestamp < row.Transfer.Timestamp ||
                    !entries.TryGetValue(decoded.Packet, out var decoderEntry)) continue;
                var release = renders[read.Thread].FirstOrDefault(candidate =>
                    candidate.Release.ReadStarted <= read.Transfer.Timestamp && candidate.Release.ReleaseStarted >= read.Transfer.Timestamp);
                if (release.Release.Stream is not null)
                    _packets[decoded.Packet] = new(decoderEntry, decoded.Timestamp, row.Transfer.Timestamp,
                        read.Transfer.Timestamp, release.Release.ReleaseCompleted);
            }
        }
    }

    internal void Match(RtpPcmPacketPosition packet, long origin, TimeSpan output)
    {
        if (!_packets.TryGetValue(packet, out var timing)) return;
        var afterRelease = (output - Stopwatch.GetElapsedTime(origin, timing.Release)).TotalMilliseconds;
        _matchedWindows.Add(new(
            Elapsed(timing.Entry, timing.Decoded),
            Elapsed(timing.Decoded, timing.Enqueued),
            Elapsed(timing.Enqueued, timing.Dequeued),
            Elapsed(timing.Dequeued, timing.Release),
            afterRelease,
            (output - Stopwatch.GetElapsedTime(origin, timing.Entry)).TotalMilliseconds));
    }

    internal void Save(string directory)
    {
        using var report = File.CreateText(Path.Combine(directory, "playback-timing.txt"));
        void Write(string line) { report.WriteLine(line); Console.WriteLine(line); }
        using var pcm = File.CreateText(Path.Combine(directory, "pcm-buffer.csv"));
        pcm.WriteLine("qpc;buffer;thread;direction;byte_position;requested;transferred;buffered_after;overwritten;sequence;rtp_timestamp");
        using var wasapi = File.CreateText(Path.Combine(directory, "wasapi-release.csv"));
        wasapi.WriteLine("read_start_qpc;release_start_qpc;release_end_qpc;thread;requested_frames;released_frames;padding_before_frames");
        Write($"QPC-Frequenz: {Stopwatch.Frequency} Hz. Zugeordnete RTP-Pakete bis zum ersten PCM-Read/Release: {_packets.Count}.");
        Write($"Verworfene Diagnoseereignisse am Limit: {Math.Max(0, _bufferCount - MaxEvents) + Math.Max(0, _renderCount - MaxEvents)}.");
        var buffers = _buffers.ToLookup(row => row.Transfer.Buffer, ReferenceEqualityComparer.Instance);
        var renderThreads = new HashSet<int>();
        var bufferId = 0;
        foreach (var buffer in buffers)
        {
            var writes = buffer.Where(row => row.Decoded.HasValue).OrderBy(row => row.Transfer.Timestamp).ToArray();
            if (writes.Length == 0) continue;
            bufferId++;
            var reads = buffer.Where(row => !row.Transfer.IsWrite && _formats.ContainsKey(row.Thread)).ToArray();
            foreach (var row in writes.Concat(reads).OrderBy(row => row.Transfer.Timestamp))
            {
                var item = row.Transfer;
                pcm.WriteLine(FormattableString.Invariant(
                    $"{item.Timestamp};{bufferId};{row.Thread};{(item.IsWrite ? "write" : "read")};{item.BytePosition};{item.RequestedBytes};{item.TransferredBytes};{item.BufferedBytes};{item.OverwrittenBytes};{row.Decoded?.Packet.SequenceNumber};{row.Decoded?.Packet.Timestamp}"));
            }
            renderThreads.UnionWith(reads.Select(row => row.Thread));
            var active = reads.Where(row => row.Transfer.Timestamp >= writes[0].Transfer.Timestamp &&
                row.Transfer.Timestamp <= writes[^1].Transfer.Timestamp).ToArray();
            var bytesPerMs = writes[0].Decoded!.Value.Rate * sizeof(short) / 1000d;
            Write(Describe($"PCM-Füllstand nach Schreiben, Puffer {bufferId}", writes
                .Select(row => row.Transfer.BufferedBytes / bytesPerMs)));
            Write($"PCM-Unterläufe, Puffer {bufferId}, zwischen erstem und letztem RTP-PCM: " +
                $"{active.Count(row => row.Transfer.TransferredBytes < row.Transfer.RequestedBytes)}/{active.Length} Lesevorgänge, " +
                FormattableString.Invariant($"{active.Sum(row => row.Transfer.RequestedBytes - row.Transfer.TransferredBytes) / bytesPerMs:F1} ms mit Nullen gefüllt. ") +
                $"Überschriebene PCM-Bytes: {writes.Sum(row => row.Transfer.OverwrittenBytes)}.");
        }

        foreach (var stream in _renders.Where(row => renderThreads.Contains(row.Thread)).GroupBy(row => row.Thread))
        {
            var config = _formats[stream.Key];
            var releases = stream.Select(row => row.Release).OrderBy(row => row.ReleaseCompleted).ToArray();
            Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"WASAPI: {config.SampleRate} Hz, {config.BufferFrames} Pufferframes, Standardperiode {TimeSpan.FromTicks(config.DefaultPeriod).TotalMilliseconds:F2} ms, Mindestperiode laut IAudioClient {TimeSpan.FromTicks(config.MinimumPeriod).TotalMilliseconds:F2} ms, Ereignismodus {config.EventDriven}, Resampling {config.Resamples}."));
            foreach (var release in releases)
                wasapi.WriteLine(FormattableString.Invariant(
                    $"{release.ReadStarted};{release.ReleaseStarted};{release.ReleaseCompleted};{stream.Key};{release.RequestedFrames};{release.ReleasedFrames};{config.BufferFrames - release.RequestedFrames}"));
            Write(Describe("Abstand zwischen ReleaseBuffer-Aufrufen", releases.Zip(releases.Skip(1),
                (left, right) => Elapsed(left.ReleaseCompleted, right.ReleaseCompleted))));
            Write(Describe("WASAPI-Padding vor dem Füllen", releases.Select(row =>
                (config.BufferFrames - row.RequestedFrames) * 1000d / config.SampleRate)));
        }

        Write(Describe("Decoder-Eintritt bis Loopback-Signal", _matchedWindows.Select(row => row.Total)));
        Write(Describe("Decoder-Eintritt bis PCM-Beobachtung", _matchedWindows.Select(row => row.Decode)));
        Write(Describe("PCM-Beobachtung bis FIFO-Write", _matchedWindows.Select(row => row.Enqueue)));
        Write(Describe("FIFO-Write bis erster Read derselben PCM-Daten", _matchedWindows.Select(row => row.Fifo)));
        Write(Describe("Erster Read bis Ende seines ReleaseBuffer-Aufrufs", _matchedWindows.Select(row => row.Release)));
        Write(Describe("Ende dieses ReleaseBuffer-Aufrufs bis Loopback-Signal", _matchedWindows.Select(row => row.Loopback)));
        Write("Die Teilzeiten verwenden dieselben zugeordneten Sprachfenster. Bei Resampling ist der erste PCM-Read eine Eingangsmarke und kann der tatsächlichen Übergabe des resampelten Samples vorausliegen.");
    }

    private static double Elapsed(long start, long end) => Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;

    private static string Describe(string title, IEnumerable<double> values)
    {
        var ordered = values.Order().ToArray();
        if (ordered.Length == 0) return $"{title}: keine Messwerte.";
        var median = (ordered[ordered.Length / 2] + ordered[(ordered.Length - 1) / 2]) / 2;
        return FormattableString.Invariant($"{title}: Median {median:F2} ms, Bereich {ordered[0]:F2} bis {ordered[^1]:F2} ms, n={ordered.Length}.");
    }

    private readonly record struct Decoded(RtpPcmPacketPosition Packet, int Rate, int Bytes, long Timestamp);
    private readonly record struct BufferEvent(PcmBufferTransfer Transfer, int Thread, Decoded? Decoded);
    private readonly record struct RenderEvent(WasapiBufferRelease Release, int Thread);
    private readonly record struct PacketPlayback(long Entry, long Decoded, long Enqueued, long Dequeued, long Release);
    private readonly record struct Latency(double Decode, double Enqueue, double Fifo, double Release, double Loopback, double Total);
}
