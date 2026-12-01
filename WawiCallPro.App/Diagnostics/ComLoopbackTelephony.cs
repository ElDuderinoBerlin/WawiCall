#if WAWI_APP_TEST_HOOKS
using System.Net;
using SIPSorcery.Media;
using SIPSorcery.SIP.App;
using SIPSorceryMedia.Abstractions;
using WawiCallPro.Telephony.Sip;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Diagnostics;

/// <summary>Allows the isolated native COM fixture to negotiate audio without Windows audio devices.</summary>
internal sealed class ComLoopbackTelephony : ISipMediaSessionFactory, IIncomingRingtone
{
    public ISipMediaSession Create(SipAccountOptions account, AudioDeviceSettings devices)
    {
        if (account.Server != "127.0.0.1" || account.Connection.BindAddress != "127.0.0.1")
            throw new InvalidOperationException("The COM audio fixture requires a loopback SIP account.");
        return new Media();
    }

    public Task PlayAsync(string? deviceId, int volumePercent, CancellationToken cancellationToken) => Task.CompletedTask;

    private sealed class Media : ISipMediaSession
    {
        private readonly VoIPMediaSession _session = new(format => format.Codec is AudioCodecsEnum.PCMA or AudioCodecsEnum.PCMU);
        public IMediaSession Session => _session;
        public void ApplyPlaybackSettings() { }
        public ValueTask DisposeAsync()
        {
            _session.Close("COM loopback fixture completed");
            return ValueTask.CompletedTask;
        }
    }
}
#endif
