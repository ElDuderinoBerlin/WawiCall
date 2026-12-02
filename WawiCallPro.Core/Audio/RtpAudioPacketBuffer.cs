using System.Diagnostics.CodeAnalysis;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.Core.Audio;

internal sealed class RtpAudioPacketBuffer(TimeProvider clock, RtpAudioPacketBufferOptions options, TimeSpan delay) : IRtpAudioPacketBuffer
{
    private readonly object _gate = new();
    private readonly Dictionary<ushort, Entry> _packets = new();
    private readonly RtpAudioPlayoutClock? _playout = options.PacePlayback
        ? new(clock, options.RtpClockRate, options.InitialPlayoutDelay) : null;
    private ushort _nextSequence = options.FirstSequenceNumber;
    private bool _inputComplete, _disposed;
    private RtpAudioBufferFailure? _failure;
    private long _duplicates, _late, _missing;
    public RtpAudioBufferFailure? Failure { get { lock (_gate) return _failure; } }
    public int Count { get { lock (_gate) return _packets.Count; } }
    public long DuplicatePackets { get { lock (_gate) return _duplicates; } }
    public long LatePackets { get { lock (_gate) return _late; } }
    public long MissingPackets { get { lock (_gate) return _missing; } }
    public TimeSpan? NextPacketDelay
    {
        get
        {
            lock (_gate)
            {
                if (_packets.Count == 0) return null;
                return _inputComplete ? TimeSpan.Zero : DeliveryDelay(NextEntry(), clock.GetTimestamp());
            }
        }
    }

    public RtpAudioEnqueueResult TryEnqueue(RtpPcmPacketPosition position, int payloadType, ReadOnlySpan<byte> payload) =>
        TryEnqueueCore(position, payloadType, payload, null);

    public RtpAudioEnqueueResult TryEnqueue(RtpPcmPacketPosition position, int payloadType, ReadOnlySpan<byte> payload, long arrivalTimestamp) =>
        TryEnqueueCore(position, payloadType, payload, arrivalTimestamp);

    private RtpAudioEnqueueResult TryEnqueueCore(RtpPcmPacketPosition position, int payloadType, ReadOnlySpan<byte> payload, long? arrival)
    {
        lock (_gate)
        {
            if (_failure is not null) return RtpAudioEnqueueResult.Failed;
            if (_inputComplete || _disposed) return RtpAudioEnqueueResult.Closed;
            if (payload.IsEmpty || payload.Length > 4096 || payloadType is < 0 or > 127 || position.RtpClockRate is < 1 or > 192000)
                return Fail(RtpAudioBufferFailure.InvalidPacket);
            if (position.SynchronizationSource != options.SynchronizationSource) return Fail(RtpAudioBufferFailure.SourceChanged);
            if (position.RtpClockRate != options.RtpClockRate) return Fail(RtpAudioBufferFailure.ClockChanged);
            var distance = unchecked((short)(position.SequenceNumber - _nextSequence));
            // A half sequence space is ambiguous; large forward jumps cannot fit this bounded reorder window.
            if (distance == short.MinValue || distance > 1024) return Fail(RtpAudioBufferFailure.SequenceConflict);
            if (distance < 0) { _late++; return RtpAudioEnqueueResult.Late; }
            if (_packets.TryGetValue(position.SequenceNumber, out var existing))
            {
                if (existing.Packet.Position != position || existing.Packet.PayloadType != payloadType || !payload.SequenceEqual(existing.Packet.Payload.Span))
                    return Fail(RtpAudioBufferFailure.SequenceConflict);
                _duplicates++; return RtpAudioEnqueueResult.Duplicate;
            }
            var arrivalTimestamp = arrival ?? clock.GetTimestamp();
            // The arrival time decides whether a gap can still be filled, even if dequeue has not run.
            if (IsExpiredGap(position.SequenceNumber, arrivalTimestamp))
            {
                _late++;
                return RtpAudioEnqueueResult.Late;
            }
            if (_packets.Count >= options.Capacity) return Fail(RtpAudioBufferFailure.Overflow);
            var packet = new BufferedRtpAudioPacket(position, payloadType, payload.ToArray()) { ArrivalTimestamp = arrivalTimestamp };
            var targetDelay = _playout?.ObserveArrival(position.Timestamp, arrivalTimestamp) ?? TimeSpan.Zero;
            _packets.Add(position.SequenceNumber, new(packet, arrivalTimestamp, targetDelay));
            return RtpAudioEnqueueResult.Accepted;
        }
    }

    public bool TryDequeue([NotNullWhen(true)] out BufferedRtpAudioPacket? packet) => TryDequeue(out packet, out _);

    public bool TryDequeue([NotNullWhen(true)] out BufferedRtpAudioPacket? packet, out RtpAudioPlayoutSchedule? schedule)
    {
        lock (_gate)
        {
            packet = null;
            schedule = null;
            if (_packets.Count == 0) return false;
            var next = NextEntry();
            var now = clock.GetTimestamp();
            if (!_inputComplete && DeliveryDelay(next, now) > TimeSpan.Zero) return false;
            packet = next.Packet;
            var sequence = packet.Position.SequenceNumber;
            if (!_inputComplete)
                schedule = _playout?.Deliver(packet.Position.Timestamp, next.ArrivalTimestamp, next.TargetDelay, now);
            _missing += unchecked((ushort)(sequence - _nextSequence));
            _packets.Remove(sequence);
            _nextSequence = unchecked((ushort)(sequence + 1));
            return true;
        }
    }

    private Entry NextEntry() => _packets.TryGetValue(_nextSequence, out var next)
        ? next : _packets[NearestQueuedSequence(_nextSequence)];

    private TimeSpan DeliveryDelay(Entry next, long now)
    {
        if (_playout is not null)
            return _playout.GetRemaining(next.Packet.Position.Timestamp, next.ArrivalTimestamp, next.TargetDelay, now);
        return next.Packet.Position.SequenceNumber == _nextSequence ? TimeSpan.Zero : RemainingDelay(_nextSequence, now);
    }

    private bool IsExpiredGap(ushort incoming, long now)
    {
        if (_packets.Count == 0) return false;
        var gap = _nextSequence;
        if (_playout is not null)
        {
            // The paced head may still be queued while a hole farther along is already expiring.
            while (_packets.ContainsKey(gap)) gap = unchecked((ushort)(gap + 1));
        }
        else if (_packets.ContainsKey(gap)) return false;
        var nearest = NearestQueuedSequence(gap);
        if (!_packets.TryGetValue(nearest, out var successor) ||
            unchecked((ushort)(incoming - gap)) >= unchecked((ushort)(nearest - gap)))
            return false;

        return RemainingDelay(gap, now) == TimeSpan.Zero ||
            _playout is not null && gap == _nextSequence && DeliveryDelay(successor, now) == TimeSpan.Zero;
    }

    private ushort NearestQueuedSequence(ushort from)
    {
        var nearestDistance = ushort.MaxValue;
        var nearestSequence = from;
        foreach (var candidate in _packets.Keys)
        {
            var distance = unchecked((short)(candidate - from));
            if (distance < 0) continue;
            if (distance >= nearestDistance) continue;
            nearestDistance = (ushort)distance;
            nearestSequence = candidate;
        }
        return nearestSequence;
    }

    private TimeSpan RemainingDelay(ushort gap, long now)
    {
        var longestWait = TimeSpan.Zero;
        foreach (var entry in _packets.Values)
        {
            if (unchecked((short)(entry.Packet.Position.SequenceNumber - gap)) < 0) continue;
            var elapsed = clock.GetElapsedTime(entry.ArrivalTimestamp, now);
            if (elapsed > longestWait) longestWait = elapsed;
        }
        return longestWait >= delay ? TimeSpan.Zero : delay - longestWait;
    }

    private RtpAudioEnqueueResult Fail(RtpAudioBufferFailure failure)
    {
        _failure ??= failure;
        _packets.Clear();
        return RtpAudioEnqueueResult.Failed;
    }

    public void CompleteInput() { lock (_gate) _inputComplete = true; }
    public void Dispose() { lock (_gate) { _disposed = true; _packets.Clear(); } }
    private sealed record Entry(BufferedRtpAudioPacket Packet, long ArrivalTimestamp, TimeSpan TargetDelay);
}
