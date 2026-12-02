using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.Audio;

/// <summary>Optional local diagnostics. Callbacks run inside the receive pipeline and must be fast and non-blocking.</summary>
public interface IRtpAudioReceiveDiagnostics
{
    void OnArrival(RtpAudioArrival arrival);
    void OnDecoderHandoff(RtpAudioDecoderHandoff handoff);
    void OnCompleted(RtpAudioReceiveSummary summary);
}

public readonly record struct RtpAudioArrival(RtpPcmPacketPosition Packet, int PayloadType, long Timestamp,
    RtpAudioEnqueueResult? Result, int QueuedPackets);

public readonly record struct RtpAudioDecoderHandoff(RtpPcmPacketPosition Packet, long ArrivalTimestamp,
    RtpAudioPlayoutSchedule? Schedule, long DecoderTimestamp, int QueuedPackets);

public readonly record struct RtpAudioReceiveSummary(long MissingSequences, long LatePackets, long DuplicatePackets,
    long FallbackFrames, long DiscardedQueuedPackets, RtpAudioBufferFailure? BufferFailure);
