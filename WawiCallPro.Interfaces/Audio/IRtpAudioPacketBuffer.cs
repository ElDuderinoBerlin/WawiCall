using System.Diagnostics.CodeAnalysis;

namespace WawiCallPro.Interfaces.Audio;

/// <summary>One explicitly identified audio stream and its receive buffering options.</summary>
public sealed record RtpAudioPacketBufferOptions(uint SynchronizationSource, ushort FirstSequenceNumber,
    int RtpClockRate, int Capacity = 64, TimeSpan? ReorderDelay = null)
{
    /// <summary>Release packets on a bounded, jitter-adaptive local playout timeline.</summary>
    public bool PacePlayback { get; init; }

    /// <summary>Overrides the initial playout delay. Null uses 60 ms.</summary>
    public TimeSpan? InitialPlayoutDelay { get; init; }
}

/// <summary>An owned copy of one encoded payload and its original RTP metadata. No decoded PCM is buffered.</summary>
public sealed class BufferedRtpAudioPacket(RtpPcmPacketPosition position, int payloadType, ReadOnlyMemory<byte> payload)
{
    public RtpPcmPacketPosition Position { get; } = position;
    public int PayloadType { get; } = payloadType;
    public ReadOnlyMemory<byte> Payload { get; } = payload;
    /// <summary>Original local arrival on the packet buffer's monotonic clock.</summary>
    public long? ArrivalTimestamp { get; init; }
}

public enum RtpAudioEnqueueResult { Accepted, Duplicate, Late, Closed, Failed }
public enum RtpAudioBufferFailure { InvalidPacket = 1, SourceChanged, ClockChanged, SequenceConflict, Overflow }

public enum RtpAudioPlayoutPhase { Start, Steady, Rebuffer }

/// <summary>Playout deadlines relative to the original monotonic arrival. The effective deadline includes catch-up spacing.</summary>
public readonly record struct RtpAudioPlayoutSchedule(TimeSpan NominalFromArrival, TimeSpan EffectiveFromArrival,
    RtpAudioPlayoutPhase Phase);

public interface IRtpAudioPacketBufferFactory
{
    /// <summary>Creates an owned per-stream buffer. No timers, transports, devices or decoder are started.</summary>
    IRtpAudioPacketBuffer Create(RtpAudioPacketBufferOptions options);
}

/// <summary>Orders encoded audio before a single stateful decoder. Caller filters non-audio RTP and negotiates formats.
/// Calls are synchronized, but the caller must serialize dequeue, decode and PCM delivery as one pipeline.
/// Poll after NextPacketDelay even when no more packets arrive.</summary>
public interface IRtpAudioPacketBuffer : IDisposable
{
    RtpAudioBufferFailure? Failure { get; }
    int Count { get; }
    long DuplicatePackets { get; }
    long LatePackets { get; }
    long MissingPackets { get; }
    /// <summary>Null when empty/failed/disposed, zero when ready, otherwise time until the next eligible delivery.</summary>
    TimeSpan? NextPacketDelay { get; }
    /// <summary>Copies at most 4096 payload bytes. Packets filling an expired gap are late even before dequeue.
    /// Capacity never waits; overflow fails and clears queued payloads.</summary>
    RtpAudioEnqueueResult TryEnqueue(RtpPcmPacketPosition position, int payloadType, ReadOnlySpan<byte> payload);
    /// <summary>Enqueues a packet whose monotonic arrival was captured before entering the delivery pipeline.</summary>
    RtpAudioEnqueueResult TryEnqueue(RtpPcmPacketPosition position, int payloadType, ReadOnlySpan<byte> payload, long arrivalTimestamp) =>
        TryEnqueue(position, payloadType, payload);
    /// <summary>Transfers ownership of the next ordered packet; false also means a gap is still within its deadline.</summary>
    bool TryDequeue([NotNullWhen(true)] out BufferedRtpAudioPacket? packet);
    /// <summary>Also returns the schedule used for a paced delivery. Shutdown drains have no schedule.</summary>
    bool TryDequeue([NotNullWhen(true)] out BufferedRtpAudioPacket? packet, out RtpAudioPlayoutSchedule? schedule)
    {
        schedule = null;
        return TryDequeue(out packet);
    }
    /// <summary>Stops input and makes remaining packets drainable in sequence order without a further gap wait.</summary>
    void CompleteInput();
}
