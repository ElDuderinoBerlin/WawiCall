using SIPSorcery.Media;

namespace WawiCallPro.Audio;

internal sealed class ConversationVoipMediaSession(VoIPMediaSessionConfig config)
    : VoIPMediaSession(config)
{
    internal SipRtpPcmSender? PcmSender { private get; set; }

    internal void SendConferenceAudio(uint duration, byte[] payload)
    {
        if (PcmSender is { } sender) sender.SendConferenceAudio(duration, payload);
        else SendAudio(duration, payload);
    }

    public override Task SendDtmf(byte key, CancellationToken token) => PcmSender is { } sender
        ? sender.SendDuringDtmfAsync(() => base.SendDtmf(key, token), token)
        : base.SendDtmf(key, token);
}
