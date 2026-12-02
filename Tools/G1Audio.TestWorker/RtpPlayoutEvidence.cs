using System.Collections.Concurrent;
using System.Globalization;
using WawiCallPro.Audio;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.G1Audio;

internal sealed class RtpPlayoutEvidence(TimeProvider clock, int initialDelayMilliseconds) : IRtpAudioReceiveDiagnostics
{
    private const int MaxRows = 8192;
    private readonly long _origin = clock.GetTimestamp();
    private readonly ConcurrentQueue<RtpAudioArrival> _arrivals = new();
    private readonly ConcurrentQueue<RtpAudioDecoderHandoff> _handoffs = new();
    private readonly ConcurrentQueue<RtpAudioReceiveSummary> _summaries = new();
    private int _arrivalCount, _handoffCount;

    public void OnArrival(RtpAudioArrival arrival)
    {
        if (Interlocked.Increment(ref _arrivalCount) <= MaxRows) _arrivals.Enqueue(arrival);
    }

    public void OnDecoderHandoff(RtpAudioDecoderHandoff handoff)
    {
        if (Interlocked.Increment(ref _handoffCount) <= MaxRows) _handoffs.Enqueue(handoff);
    }

    public void OnCompleted(RtpAudioReceiveSummary summary) => _summaries.Enqueue(summary);

    internal Dictionary<RtpPcmPacketPosition, long> DecoderEntries() => _handoffs
        .GroupBy(row => row.Packet).ToDictionary(group => group.Key, group => group.First().DecoderTimestamp);

    internal void Save(string directory)
    {
        using (var arrivals = File.CreateText(Path.Combine(directory, "rtp-arrivals.csv")))
        {
            arrivals.WriteLine("ssrc;sequence;rtp_timestamp;payload_type;arrival_ms;queue_depth;buffer_result");
            foreach (var row in _arrivals)
                arrivals.WriteLine(FormattableString.Invariant(
                    $"{row.Packet.SynchronizationSource};{row.Packet.SequenceNumber};{row.Packet.Timestamp};{row.PayloadType};{Elapsed(row.Timestamp):F3};{row.QueuedPackets};{row.Result?.ToString() ?? "Fallback"}"));
        }

        using (var handoffs = File.CreateText(Path.Combine(directory, "rtp-decoder.csv")))
        {
            handoffs.WriteLine("ssrc;sequence;rtp_timestamp;arrival_ms;nominal_playout_ms;effective_playout_ms;decoder_handoff_ms;handoff_after_effective_ms;remaining_queue_depth;phase");
            foreach (var row in _handoffs)
            {
                var arrival = Elapsed(row.ArrivalTimestamp);
                var actual = Elapsed(row.DecoderTimestamp);
                var planned = row.Schedule is { } schedule
                    ? FormattableString.Invariant($"{arrival + schedule.NominalFromArrival.TotalMilliseconds:F3};{arrival + schedule.EffectiveFromArrival.TotalMilliseconds:F3};{actual:F3};{actual - arrival - schedule.EffectiveFromArrival.TotalMilliseconds:F3}")
                    : FormattableString.Invariant($";;{actual:F3};");
                handoffs.WriteLine(FormattableString.Invariant(
                    $"{row.Packet.SynchronizationSource};{row.Packet.SequenceNumber};{row.Packet.Timestamp};{arrival:F3};{planned};{row.QueuedPackets};{row.Schedule?.Phase.ToString() ?? "Drain"}"));
            }
        }

        using var report = File.CreateText(Path.Combine(directory, "rtp-playout.txt"));
        void Write(string line) { report.WriteLine(line); Console.WriteLine(line); }
        Write($"RTP-Startpuffer: {initialDelayMilliseconds} ms.");
        Write($"RTP-Ankünfte: {_arrivalCount}, Decoderaufrufe mit Zeitbezug: {_handoffCount}.");
        Write($"Verworfene Diagnosezeilen am Zeilenlimit: {Math.Max(0, _arrivalCount - MaxRows) + Math.Max(0, _handoffCount - MaxRows)}.");
        if (_summaries.IsEmpty)
        {
            Write("Keine abgeschlossene RTP-Empfangssitzung zur Verlustauswertung.");
            return;
        }
        Write($"RTP-Sequenzlücken: {_summaries.Sum(row => row.MissingSequences)}, verspätet: {_summaries.Sum(row => row.LatePackets)}, Duplikate: {_summaries.Sum(row => row.DuplicatePackets)}, Fallback-Frames: {_summaries.Sum(row => row.FallbackFrames)}.");
        Write($"Bei Empfangsfehler verworfene Pufferpakete: {_summaries.Sum(row => row.DiscardedQueuedPackets)}.");
        foreach (var failure in _summaries.Where(row => row.BufferFailure.HasValue).Select(row => row.BufferFailure).Distinct())
            Write($"RTP-Pufferfehler: {failure}.");
        var scheduled = _handoffs.Where(row => row.Schedule.HasValue).ToArray();
        if (scheduled.Length > 0)
        {
            var maximum = scheduled.Max(row =>
                clock.GetElapsedTime(row.ArrivalTimestamp, row.DecoderTimestamp).TotalMilliseconds - row.Schedule!.Value.EffectiveFromArrival.TotalMilliseconds);
            Write(string.Create(CultureInfo.InvariantCulture,
                $"Maximaler Abstand Decoderaufruf nach effektivem Termin: {maximum:F3} ms."));
        }
    }

    private double Elapsed(long timestamp) => clock.GetElapsedTime(_origin, timestamp).TotalMilliseconds;
}
