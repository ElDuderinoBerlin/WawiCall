using Microsoft.Extensions.Logging;
using SIPSorcery.Net;
using SIPSorcery.SIP;
using SIPSorcery.SIP.App;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Telephony.Sip;

public sealed partial class SipTelephonyService
{
    private void TraceSipMessage(SIPTransport transport, CallMediaStep step, SIPHeader header, SIPMethodsEnum method, int status = 0)
    {
        if (method is not (SIPMethodsEnum.INVITE or SIPMethodsEnum.ACK or SIPMethodsEnum.BYE or SIPMethodsEnum.CANCEL)
            || string.IsNullOrEmpty(header.CallId) || !_log.IsEnabled(LogLevel.Debug)) return;
        Guid callId;
        lock (_gate)
        {
            var agent = _agent;
            if (!ReferenceEquals(transport, _transport) || agent is null
                || (header.CallId != agent.IncomingSipCallId && header.CallId != agent.UserAgent.Dialogue?.CallId)) return;
            callId = agent.Id;
        }
        OperationEvents.WriteCallMediaTrace(_log, step, callId, default,
            (CallMediaField.SipMethod, (int)method), (CallMediaField.SipStatus, status), (CallMediaField.Sequence, header.CSeq));
    }

    private void TraceIncomingMediaSettings(Guid callId)
    {
        var devices = _configuration.ConversationDevices;
        OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.IncomingMediaCreating, callId, default,
            (CallMediaField.Loopback, (int)_devices.RecordingReceiveSource),
            (CallMediaField.CaptureBufferMs, devices?.CaptureBufferMilliseconds ?? _devices.CaptureBufferMilliseconds),
            (CallMediaField.PlaybackBufferMs, devices?.PlaybackBufferMilliseconds ?? _devices.PlaybackBufferMilliseconds),
            (CallMediaField.RtpStartBufferMs, devices?.RtpStartBufferMilliseconds ?? _devices.RtpStartBufferMilliseconds));
    }

    private void ObserveIncomingRtp(Guid callId, IMediaSession media)
    {
        if (!_log.IsEnabled(LogLevel.Debug)) return;
        media.OnTimeout += kind => OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.RtpTimedOut, callId, default,
            (CallMediaField.MediaType, (int)kind));
        media.OnRtpClosed += _ => OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.RtpClosed, callId);
        if (media is not RTPSession rtp) return;
        var received = 0;
        rtp.OnRtpPacketReceived += (_, kind, packet) =>
        {
            if (kind != SDPMediaTypesEnum.audio || Volatile.Read(ref received) != 0 || Interlocked.Exchange(ref received, 1) != 0) return;
            OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.FirstAudioRtpReceived, callId, default,
                (CallMediaField.RtpPayloadType, packet.Header.PayloadType), (CallMediaField.RtpPayloadBytes, packet.GetPayloadLength()));
        };
    }

    private void TraceIncomingPlayback(Guid callId, IMediaSession media)
    {
        if (!_log.IsEnabled(LogLevel.Debug)) return;
        var stream = (media as RTPSession)?.AudioStream;
        var format = stream?.NegotiatedFormat.ToAudioFormat();
        OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.IncomingPlaybackApplied, callId, default,
            (CallMediaField.AudioAvailable, media.HasAudio ? 1 : 0),
            (CallMediaField.SrtpReady, stream?.GetSecurityContext() is null ? 0 : 1),
            (CallMediaField.Format, (int?)format?.Codec ?? -1), (CallMediaField.SampleRate, format?.ClockRate ?? 0),
            (CallMediaField.ReceivedClockRate, format?.RtpClockRate ?? 0), (CallMediaField.Channels, format?.ChannelCount ?? 0));
    }
}
