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

internal sealed class AudioEvidence : IReceivedRtpPcmObserver, IPlaybackPcmObserver
{
    internal const string LocalWave = "headset-microphone.wav";
    internal const string RemoteWave = "counterpart.wav";
    private const int AnalysisRate = 4000;
    private const int MaxBlocks = 8192;
    private readonly ConcurrentDictionary<PacketKey, Arrival> _arrivals = new();
    private readonly ConcurrentQueue<AudioBlock> _received = new();
    private readonly ConcurrentQueue<AudioBlock> _sent = new();
    private readonly ConcurrentQueue<AudioBlock> _render = new();
    private readonly long _origin;
    private readonly DateTimeOffset _epoch;
    private int _wasapiFailures;

    internal AudioEvidence()
    {
        var before = Stopwatch.GetTimestamp();
        _epoch = DateTimeOffset.UtcNow;
        _origin = before + (Stopwatch.GetTimestamp() - before) / 2;
        Microphone = new MicrophoneInput(this);
    }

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
            _received.Enqueue(new(Now(), rate, samples.ToArray(),
                new(packet.SynchronizationSource, packet.SequenceNumber, packet.Timestamp)));
        return true;
    }

    public bool TryObserve(ConversationAudioSide side, int rate, int channels, ReadOnlySpan<short> samples) => true;

    public bool TryObserve(TimeSpan position, int rate, ReadOnlySpan<short> samples)
    {
        if (_render.Count < MaxBlocks) _render.Enqueue(new(position, rate, samples.ToArray()));
        return true;
    }

    public void OnFailure() { }

    internal async Task CaptureAsync(IPlaybackPcmCaptureFactory factory, string? device, CancellationToken token)
    {
        try
        {
            // Bluetooth can switch render mode when the microphone opens. Start once the call
            // is connected and reopen on a broken native timeline without guessing packet times.
            for (var attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    await using var capture = await factory.StartAsync(device, _epoch, this, token);
                    await capture.Completion.WaitAsync(token);
                    return;
                }
                catch (Exception error) when (error is PcmRecordingException or System.Runtime.InteropServices.COMException)
                {
                    Interlocked.Increment(ref _wasapiFailures);
                    await Task.Delay(250, token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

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
        WriteTrack(directory, RemoteWave, received, Write);
        WriteTrack(directory, LocalWave, sent, Write);
        HasBothSignals = HasSignal(received) && HasSignal(sent);

        var arrivals = received.Where(frame => _arrivals.TryGetValue(frame.Packet, out var arrival)
            && arrival.Position <= frame.Position).ToArray();
        if (arrivals.Length == 0) { Write("Keine zusammengehörigen RTP- und Decoderereignisse."); return; }
        var scheduled = arrivals.Select(frame => (frame.Position - _arrivals[frame.Packet].Position).TotalMilliseconds).ToArray();
        Write("RTP-Nutzdatentypen: " + string.Join(", ", arrivals.Select(frame => _arrivals[frame.Packet].PayloadType).Distinct()));
        Write(Describe("RTP-Empfang bis Decoder", scheduled));
        var output = MeasureOutput(arrivals, render);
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

    private double[] MeasureOutput(AudioBlock[] received, AudioBlock[] render)
    {
        if (render.Length == 0) return [];
        var length = render.Max(frame => Index(frame.Position) + (frame.Samples.Length * AnalysisRate + frame.Rate - 1) / frame.Rate);
        var signal = new double[length];
        Array.Fill(signal, double.NaN);
        foreach (var frame in render)
            Downsample(frame.Samples, frame.Rate).CopyTo(signal, Index(frame.Position));

        var matches = new List<double>();
        for (var index = 0; index + 4 < received.Length; index += 21)
        {
            var group = received.AsSpan(index, 5);
            var first = group[0];
            if (!Continuous(group)) continue;
            var template = Downsample(group.ToArray().SelectMany(frame => frame.Samples).ToArray(), first.Rate);
            var from = Math.Max(0, Index(first.Position - TimeSpan.FromMilliseconds(10)));
            var until = Math.Min(signal.Length - template.Length, Index(first.Position + TimeSpan.FromMilliseconds(400)));
            if (Match(template, signal, from, until) is { } position)
                matches.Add(position * 1000.0 / AnalysisRate - _arrivals[first.Packet].Position.TotalMilliseconds);
        }
        return matches.Where(value => value >= 0).ToArray();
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
        var values = new double[(samples.Length * AnalysisRate + rate - 1) / rate];
        for (var index = 0; index < values.Length; index++)
        {
            var first = index * rate / AnalysisRate;
            var end = Math.Min(samples.Length, (index + 1) * rate / AnalysisRate);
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
        var rate = frames[0].Rate;
        if (frames.Any(frame => frame.Rate != rate)) { write($"{filename}: Abtastratenwechsel im Lauf."); return; }
        var byteCount = frames.Sum(frame => frame.Samples.Length * 2);
        using var output = new BinaryWriter(File.Create(Path.Combine(root, filename)));
        output.Write("RIFF"u8); output.Write(36 + byteCount); output.Write("WAVEfmt "u8); output.Write(16);
        output.Write((short)1); output.Write((short)1); output.Write(rate); output.Write(rate * 2);
        output.Write((short)2); output.Write((short)16); output.Write("data"u8); output.Write(byteCount);
        foreach (var frame in frames)
            foreach (var sample in frame.Samples) output.Write(sample);
        var peak = frames.Max(frame => frame.Samples.Max(sample => Math.Abs((int)sample)));
        write($"{filename}: {byteCount / 2 / (double)rate:F2} s Signalspur, PCM-Spitze {peak}.");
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
        Console.WriteLine("Signalkorrelation: bekannter Versatz gefunden, unvollständiges Messfenster verworfen.");
        return 0;
    }

    private readonly record struct PacketKey(uint Source, ushort Sequence, uint Timestamp);
    private readonly record struct Arrival(TimeSpan Position, int PayloadType);
    private sealed record AudioBlock(TimeSpan Position, int Rate, short[] Samples, PacketKey Packet = default);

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
