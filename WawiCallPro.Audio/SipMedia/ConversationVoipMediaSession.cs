using SIPSorcery.Media;

namespace WawiCallPro.Audio;

internal sealed class ConversationVoipMediaSession(VoIPMediaSessionConfig config)
    : VoIPMediaSession(config)
{
    internal SipRtpPcmSender? PcmSender { private get; set; }

    public override Task SendDtmf(byte key, CancellationToken token) => PcmSender is { } sender
        ? sender.SendDuringDtmfAsync(() => base.SendDtmf(key, token), token)
        : base.SendDtmf(key, token);
}
