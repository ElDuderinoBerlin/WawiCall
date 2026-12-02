using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using SIPSorcery.Media;
using SIPSorcery.Net;
using WawiCallPro.Audio;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Telephony.Sip;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.G1Audio;

internal sealed class MeasuredMediaFactory(LivePersistedSipMediaSessionFactory inner, AudioEvidence probe) : ISipMediaSessionFactory
{
    public ISipMediaSession Create(SipAccountOptions account, AudioDeviceSettings devices)
    {
        var session = (ISipPcmMediaSession)inner.Create(account, devices);
        var media = (VoIPMediaSession)session.Session;
        media.OnRtpPacketReceived += (_, kind, packet) =>
        {
            if (kind == SDPMediaTypesEnum.audio) probe.Packet(packet);
        };
        // Separate subscriptions keep the microphone evidence available after a receive-metadata error.
        session.PcmSource.Subscribe(probe);
        session.PcmSource.Subscribe(probe.Microphone);
        return session;
    }
}

internal sealed class AudioEvidence : IReceivedRtpPcmObserver
{
    internal const string LocalWave = "headset-microphone.wav";
    internal const string RemoteWave = "counterpart.wav";
    private const int AnalysisRate = 4000;
    private const int TrackRate = 16000;
    private const int MaxBlocks = 8192;
    private readonly ConcurrentDictionary<PacketKey, Arrival> _arrivals = new();
    private readonly ConcurrentQueue<AudioBlock> _received = new();
    private readonly ConcurrentQueue<AudioBlock> _sent = new();
    private readonly ConcurrentQueue<RenderBlock> _render = new();
    private readonly long _origin;
    private readonly long _originQpcTicks;
    private int _wasapiFailures;
    private int _invalidWasapiPackets;

    internal AudioEvidence()
    {
        _origin = Stopwatch.GetTimestamp();
        _originQpcTicks = (long)((Int128)_origin * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
        Microphone = new MicrophoneInput(this);
    }

    internal PlaybackEvidence? Playback { get; init; }
    internal IConversationPcmObserver Microphone { get; }
    internal bool HasLatency { get; private set; }
    internal bool HasBothSignals { get; private set; }
    private TimeSpan Now() => Stopwatch.GetElapsedTime(_origin);

    internal void Packet(RTPPacket packet)
    {
        if (_arrivals.Count >= MaxBlocks) return;
        var header = packet.Header;
        _arrivals.TryAdd(new(header.SyncSource, header.SequenceNumber, header.Timestamp), new(Now(), header.PayloadType));
    }

    public bool TryObserveReceived(RtpPcmPacketPosition packet, int rate, int channels, ReadOnlySpan<short> samples)
    {
        if (channels == 1 && _received.Count < MaxBlocks)
        {
            var timestamp = Stopwatch.GetTimestamp();
            Playback?.DecodedPacket(packet, rate, samples.Length, timestamp);
            _received.Enqueue(new(Stopwatch.GetElapsedTime(_origin, timestamp), rate, samples.ToArray(),
                new(packet.SynchronizationSource, packet.SequenceNumber, packet.Timestamp), packet));
        }
        return true;
    }

    public bool TryObserve(ConversationAudioSide side, int rate, int channels, ReadOnlySpan<short> samples) => true;

    internal void ObserveRender(long qpcTicks, long deviceFrame, int rate, short[] samples, bool discontinuity)
    {
        var ticks = qpcTicks - _originQpcTicks;
        if (ticks >= 0 && _render.Count < MaxBlocks)
            _render.Enqueue(new(TimeSpan.FromTicks(ticks), deviceFrame, rate, samples) { Discontinuity = discontinuity });
    }

    internal void OnWasapiFailure() => Interlocked.Increment(ref _wasapiFailures);
    internal void OnInvalidWasapiPacket() => Interlocked.Increment(ref _invalidWasapiPackets);

    internal void Save(string directory)
    {
        using var report = new StreamWriter(Path.Combine(directory, "measurement.txt"));
        void Write(string line) { report.WriteLine(line); Console.WriteLine(line); }

        var received = _received.ToArray();
        var sent = _sent.ToArray();
        var render = _render.ToArray();
        var assembly = typeof(WindowsSipMediaSessionFactory).Assembly;
        using (var audio = File.OpenRead(assembly.Location))
            Write($"Audio-Version: {assembly.GetName().Version}, SHA-256: {Convert.ToHexString(SHA256.HashData(audio))}.");
        Write($"Frames: RTP-Eingang {received.Length}, Mikrofon {sent.Length}, WASAPI {render.Length}.");
        Write($"WASAPI-Fehler beim Öffnen oder Erfassen: {_wasapiFailures}.");
        Write($"WASAPI-Pakete ohne verwendbaren Zeitstempel oder PCM-Block: {_invalidWasapiPackets}.");
        if (render.Length > 0)
        {
            Write($"WASAPI-PCM-Spitze: {render.Max(frame => Peak(frame.Samples))}.");
            using var packets = File.CreateText(Path.Combine(directory, "wasapi-loopback-packets.csv"));
            packets.WriteLine("qpc_ticks_100ns;device_frame;sample_rate;frames;discontinuity");
            foreach (var frame in render)
                packets.WriteLine(FormattableString.Invariant(
                    $"{frame.Position.Ticks + _originQpcTicks};{frame.DeviceFrame};{frame.Rate};{frame.Samples.Length};{frame.Discontinuity}"));
        }
        WriteTrack(directory, RemoteWave, received, Write);
        WriteTrack(directory, LocalWave, sent, Write);
        HasBothSignals = HasSignal(received) && HasSignal(sent);

        var arrivals = received.Where(frame => _arrivals.TryGetValue(frame.Packet, out var arrival)
            && arrival.Position <= frame.Position).ToArray();
        if (arrivals.Length == 0) { Write("Keine zusammengehörigen RTP- und Decoderereignisse."); return; }
        var scheduled = arrivals.Select(frame => (frame.Position - _arrivals[frame.Packet].Position).TotalMilliseconds).ToArray();
        Write("RTP-Nutzdatentypen: " + string.Join(", ", arrivals.Select(frame => _arrivals[frame.Packet].PayloadType).Distinct()));
        Write(Describe("RTP-Empfang bis Decoder", scheduled));
        var renderSegments = render.Length == 0 ? [] : RenderSegments(render).ToArray();
        if (renderSegments.Length > 0)
            Write($"Zusammenhängende WASAPI-Abschnitte: {renderSegments.Length}, längster Abschnitt: {renderSegments.Max(segment => segment.Samples.Length) * 1000 / AnalysisRate} ms.");
        Playback?.Prepare();
        var output = MeasureOutput(arrivals, renderSegments);
        if (output.Length < 3)
        {
            Write($"Ausgabelatenz offen. Eindeutige Signalübereinstimmungen: {output.Length}, benötigt: 3.");
            return;
        }
        HasLatency = true;
        Write(Describe("RTP-Empfang bis WASAPI (digitale Ausgabe)", output));
    }

    private static bool HasSignal(AudioBlock[] frames) =>
        frames.Count(frame => frame.Samples.Any(sample => Math.Abs((int)sample) >= 250)) >= 3;

    private double[] MeasureOutput(AudioBlock[] received, RenderSegment[] segments)
    {
        if (segments.Length == 0) return [];

        var matches = new List<double>();
        for (var index = 0; index + 4 < received.Length; index += 10)
        {
            var group = received.AsSpan(index, 5);
            var first = group[0];
            if (!Continuous(group)) continue;
            var template = Downsample(group.ToArray().SelectMany(frame => frame.Samples).ToArray(), first.Rate);
            var positions = new List<TimeSpan>();
            foreach (var segment in segments)
            {
                var from = Math.Max(0, Index(first.Position - segment.Position - TimeSpan.FromMilliseconds(10)));
                var until = Math.Min(segment.Samples.Length - template.Length,
                    Index(first.Position - segment.Position + TimeSpan.FromMilliseconds(800)));
                if (Match(template, segment.Samples, from, until) is { } position)
                    positions.Add(segment.Position + TimeSpan.FromSeconds((double)position / AnalysisRate));
            }
            if (positions.Count != 1) continue;
            var arrival = _arrivals[first.Packet].Position;
            var rendered = positions[0];
            if (rendered >= arrival)
            {
                Playback?.Match(first.RtpPosition, _origin, rendered);
                matches.Add((rendered - arrival).TotalMilliseconds);
            }
        }
        return matches.ToArray();
    }

    private static IEnumerable<RenderSegment> RenderSegments(RenderBlock[] blocks)
    {
        blocks = NormalizeDevicePositions(blocks);
        var first = blocks[0];
        var previous = first;
        var samples = new List<short>();
        foreach (var block in blocks)
        {
            if (samples.Count > 0 && (block.Discontinuity || !Adjacent(first, previous, block)))
            {
                yield return new(first.Position, Downsample(samples.ToArray(), first.Rate));
                samples.Clear();
                first = block;
            }
            samples.AddRange(block.Samples);
            previous = block;
        }
        yield return new(first.Position, Downsample(samples.ToArray(), first.Rate));
    }

    private static bool Adjacent(RenderBlock first, RenderBlock previous, RenderBlock current)
    {
        if (previous.Rate != current.Rate || current.Position <= previous.Position ||
            previous.DeviceFrame + previous.Samples.Length != current.DeviceFrame)
            return false;
        var deviceElapsed = TimeSpan.FromSeconds((double)(current.DeviceFrame - first.DeviceFrame) / current.Rate);
        return (current.Position - first.Position - deviceElapsed).Duration() <= TimeSpan.FromMilliseconds(50);
    }

    private static RenderBlock[] NormalizeDevicePositions(RenderBlock[] blocks)
    {
        if (blocks.Length < 20) return blocks;
        var first = blocks[0];
        var last = blocks[^1];
        var elapsed = last.Position - first.Position;
        if (elapsed < TimeSpan.FromMilliseconds(200) || blocks.Any(block => block.Rate != first.Rate)) return blocks;

        // A Bluetooth endpoint can report positions at its transport sample rate while
        // returning PCM at the mix rate. Require a consistent ratio and verify it on QPC.
        var steps = blocks.Zip(blocks.Skip(1), (left, right) => (left, right))
            .Where(pair => !pair.right.Discontinuity && pair.right.DeviceFrame > pair.left.DeviceFrame)
            .GroupBy(pair => (Frames: pair.left.Samples.Length, Step: pair.right.DeviceFrame - pair.left.DeviceFrame))
            .OrderByDescending(group => group.Count()).FirstOrDefault();
        if (steps is null || steps.Count() < (blocks.Length - 1) * 0.9 || steps.Key.Step == steps.Key.Frames)
            return blocks;

        var deviceRate = steps.Key.Step * (double)first.Rate / steps.Key.Frames;
        if (deviceRate is < 8000 or > 192000 ||
            Math.Abs((last.DeviceFrame - first.DeviceFrame) / deviceRate - elapsed.TotalSeconds) > 0.050)
            return blocks;

        return blocks.Select(block => block with
        {
            DeviceFrame = (long)Math.Round((block.DeviceFrame - first.DeviceFrame) * (double)steps.Key.Frames / steps.Key.Step)
        }).ToArray();
    }

    private static bool Continuous(ReadOnlySpan<AudioBlock> group)
    {
        for (var index = 1; index < group.Length; index++)
        {
            var left = group[index - 1];
            var right = group[index];
            if (left.Rate != right.Rate || left.Packet.Source != right.Packet.Source ||
                unchecked((ushort)(left.Packet.Sequence + 1)) != right.Packet.Sequence) return false;
        }
        return true;
    }

    private static int? Match(double[] reference, double[] signal, int from, int until)
    {
        if (from > until || reference.Length == 0) return null;
        var mean = reference.Average();
        var centered = reference.Select(value => value - mean).ToArray();
        var energy = centered.Sum(value => value * value);
        if (energy < reference.Length * 70 * 70) return null;

        var scores = new double[until - from + 1];
        var best = 0;
        for (var offset = 0; offset < scores.Length; offset++)
        {
            var correlation = Correlation(centered, energy, signal.AsSpan(from + offset, centered.Length));
            scores[offset] = correlation;
            if (correlation > scores[best]) best = offset;
        }
        const int distinctPeakDistance = AnalysisRate * 7 / 1000;
        var other = scores.Where((_, offset) => Math.Abs(offset - best) > distinctPeakDistance).DefaultIfEmpty().Max();
        return scores[best] >= 0.70 && scores[best] - other >= 0.10 ? from + best : null;
    }

    private static double Correlation(double[] reference, double energy, ReadOnlySpan<double> window)
    {
        double sum = 0, squares = 0, dot = 0;
        for (var index = 0; index < window.Length; index++)
        {
            var value = window[index];
            if (double.IsNaN(value)) return 0;
            sum += value;
            squares += value * value;
            dot += reference[index] * value;
        }
        var variance = squares - sum * sum / window.Length;
        return variance > window.Length * 30 * 30 ? dot / Math.Sqrt(energy * variance) : 0;
    }

    private static int Index(TimeSpan position) => (int)Math.Round(position.TotalSeconds * AnalysisRate);

    private static double[] Downsample(short[] samples, int rate)
    {
        var values = new double[(int)(((long)samples.Length * AnalysisRate + rate - 1) / rate)];
        for (var index = 0; index < values.Length; index++)
        {
            var first = (int)((long)index * rate / AnalysisRate);
            var end = Math.Min(samples.Length, (int)((long)(index + 1) * rate / AnalysisRate));
            var sum = 0;
            for (var sample = first; sample < end; sample++) sum += samples[sample];
            values[index] = (double)sum / (end - first);
        }
        return values;
    }

    private static string Describe(string title, double[] measurements)
    {
        Array.Sort(measurements);
        var half = measurements.Length / 2;
        var median = measurements.Length % 2 == 0 ? (measurements[half - 1] + measurements[half]) / 2 : measurements[half];
        return string.Create(CultureInfo.InvariantCulture,
            $"{title}: Median {median:F1} ms, Bereich {measurements[0]:F1}–{measurements[^1]:F1} ms, n={measurements.Length}.");
    }

    private static void WriteTrack(string root, string filename, AudioBlock[] frames, Action<string> write)
    {
        if (frames.Length == 0) { write($"{filename}: keine Samples."); return; }
        var tracks = frames.Select(frame => ToTrackRate(frame.Samples, frame.Rate)).ToArray();
        var byteCount = tracks.Sum(track => track.Length * 2);
        using var output = new BinaryWriter(File.Create(Path.Combine(root, filename)));
        output.Write("RIFF"u8); output.Write(36 + byteCount); output.Write("WAVEfmt "u8); output.Write(16);
        output.Write((short)1); output.Write((short)1); output.Write(TrackRate); output.Write(TrackRate * 2);
        output.Write((short)2); output.Write((short)16); output.Write("data"u8); output.Write(byteCount);
        foreach (var track in tracks)
            foreach (var sample in track) output.Write(sample);
        var peak = tracks.Max(Peak);
        write($"{filename}: {byteCount / 2 / (double)TrackRate:F2} s Signalspur, PCM-Spitze {peak}.");
    }

    private static int Peak(short[] samples) => samples.Max(sample => Math.Abs((int)sample));

    private static short[] ToTrackRate(short[] samples, int rate)
    {
        if (rate == TrackRate) return samples;
        var track = new short[(int)((long)samples.Length * TrackRate / rate)];
        for (var index = 0; index < track.Length; index++)
        {
            var position = (long)index * rate;
            var left = (int)(position / TrackRate);
            var fraction = (int)(position % TrackRate);
            var right = Math.Min(left + 1, samples.Length - 1);
            track[index] = (short)((samples[left] * (TrackRate - fraction) + samples[right] * fraction) / TrackRate);
        }
        return track;
    }

    internal static int SelfTest()
    {
        var random = new Random(61);
        var reference = Enumerable.Range(0, 320).Select(_ => (double)random.Next(-2000, 2000)).ToArray();
        var render = new double[1000];
        reference.CopyTo(render, 420);
        if (Match(reference, render, 100, 650) != 420) return 1;
        render[500] = double.NaN;
        if (Match(reference, render, 400, 440) is not null) return 1;
        if (!ToTrackRate([0, 1000], 8000).SequenceEqual(new short[] { 0, 500, 1000, 1000 })) return 1;
        var segments = RenderSegments([
            new(TimeSpan.FromMilliseconds(0), 0, 8000, new short[80]),
            new(TimeSpan.FromMilliseconds(11), 80, 8000, new short[80]),
            new(TimeSpan.FromMilliseconds(30), 240, 8000, new short[80])
        ]).ToArray();
        if (segments.Length != 2 || segments[0].Samples.Length != 80 || segments[1].Position != TimeSpan.FromMilliseconds(30)) return 1;
        var bluetooth = Enumerable.Range(0, 30).Select(i => new RenderBlock(
            TimeSpan.FromMilliseconds(i * 10 + (i % 3 == 1 ? -2 : i % 3 == 2 ? 3 : 0)),
            i * 160, 48000, new short[480]) { Discontinuity = i == 15 }).ToArray();
        var bluetoothSegments = RenderSegments(bluetooth).ToArray();
        if (bluetoothSegments.Length != 2 || bluetoothSegments.Any(segment => segment.Samples.Length != 600)) return 1;
        var inconsistentClock = bluetooth.Select(block => block with { Position = block.Position * 2 }).ToArray();
        if (RenderSegments(inconsistentClock).Count() != inconsistentClock.Length) return 1;
        var longRender = new short[24 * 48000];
        Array.Fill(longRender, (short)1234, longRender.Length - 12, 12);
        var downsampled = Downsample(longRender, 48000);
        if (downsampled.Length != 24 * AnalysisRate || downsampled[^1] != 1234) return 1;
        Console.WriteLine("Signalkorrelation, Abtastratenwechsel und WASAPI-Abschnittsgrenzen geprüft.");
        return 0;
    }

    private readonly record struct PacketKey(uint Source, ushort Sequence, uint Timestamp);
    private readonly record struct Arrival(TimeSpan Position, int PayloadType);
    private sealed record AudioBlock(TimeSpan Position, int Rate, short[] Samples, PacketKey Packet = default,
        RtpPcmPacketPosition RtpPosition = default);
    private sealed record RenderBlock(TimeSpan Position, long DeviceFrame, int Rate, short[] Samples)
    {
        internal bool Discontinuity { get; init; }
    }
    private sealed record RenderSegment(TimeSpan Position, double[] Samples);

    private sealed class MicrophoneInput(AudioEvidence owner) : IConversationPcmObserver
    {
        public bool TryObserve(ConversationAudioSide side, int rate, int channels, ReadOnlySpan<short> samples)
        {
            if (side == ConversationAudioSide.Sent && channels == 1 && owner._sent.Count < MaxBlocks)
                owner._sent.Enqueue(new(owner.Now(), rate, samples.ToArray()));
            return true;
        }
    }
}
