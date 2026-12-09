namespace WawiCallPro.Utilities.Operations;

/// <summary>Stages of SIP call setup and local PCM recording.</summary>
public enum CallMediaStep
{
    IncomingOffer, IncomingAnswerRequested, IncomingMediaCreating, IncomingAnswerSubmitted, IncomingAnswerAccepted, IncomingPlaybackApplied,
    IncomingAnswerFailed, SipRequestReceived, SipResponseSent, SipResponseReceived, SipRequestSent, CallStateChanged,
    FirstAudioRtpReceived, RtpTimedOut, RtpClosed,
    RecordingRequested, RecordingStateChanged, RecordingPreparing, RecordingAnchored, RecordingActive,
    RecordingStopping, RecordingDrained, RecordingFinalizing, RecordingCompleted, RecordingFailed, RecordingInputFailed, RecordingTrackOverlap,
    LoopbackOpening, LoopbackFormat, LoopbackStarted, LoopbackPacket, LoopbackStopped, LoopbackFailed,
    LoopbackOutputChanged, LoopbackBindingFailed, LoopbackWaitingForOutput
}

/// <summary>Numeric SIP and audio measurements. No headers, addresses, device names or audio are included.</summary>
public enum CallMediaField
{
    SipMethod, SipStatus, SipProtocol, Sequence, SecureOffer, RequireSrtp, Direction, State, PreviousState, EndReason,
    Loopback, EpochUtcTicks, ElapsedMs, SampleRate, Bits, Channels, BlockAlign, Format,
    PacketCount, Frames, Position, Qpc100Ns, Flags, Stage, PcmFailure, HResult, InputFrames,
    SentClockRate, ReceivedClockRate, SentOffsetTicks, ReceivedOffsetTicks, ObservationFailure,
    Automatic, RecordingFailure, PreviousEndFrame, Track, TimelineRejection, DeviceRate,
    DefaultEndpoint, PositionTicks, TotalFrames, StopFrames, Cancelled, PlaybackBufferMs, RtpStartBufferMs,
    CaptureBufferMs, CaptureTaskStatus, SentTaskStatus, RtpPayloadType, RtpPayloadBytes, MediaType, AudioAvailable, SrtpReady
}
