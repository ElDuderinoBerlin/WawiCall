using System.Net;
using System.Net.Sockets;
using System.Text;
using SIPSorcery.SIP;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Telephony.Sip;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.Telephony.Tests;

public sealed partial class SipRuntimeTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task OptionsResponseFailureIsReportedAndLaterRequestsStillWork(bool faultedSend)
    {
        await using var fixture = await Fixture.CreateAsync();
        var transports = new OptionsTransportFactory(faultedSend);
        fixture.Transports = transports;
        await fixture.RestartAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);

        using var peer = new SIPTransport();
        peer.AddSIPChannel(new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0)));
        var request = SIPRequest.GetRequest(SIPMethodsEnum.OPTIONS, SIPURI.ParseSIPURI(fixture.Destination));
        Assert.AreEqual(SocketError.Success, await peer.SendRequestAsync(request));
        await UntilAsync(() => fixture.Runtime.LastFailureCode == "OptionsResponseFailed");

        transports.Channel!.FailOptions = false;
        var next = SIPRequest.GetRequest(SIPMethodsEnum.OPTIONS, SIPURI.ParseSIPURI(fixture.Destination));
        var answer = new TaskCompletionSource<SIPResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        peer.SIPTransportResponseReceived += (_, _, response) =>
        {
            if (response.Header.CallId == next.Header.CallId) answer.TrySetResult(response);
            return Task.CompletedTask;
        };
        Assert.AreEqual(SocketError.Success, await peer.SendRequestAsync(next));
        Assert.AreEqual(SIPResponseStatusCodesEnum.Ok, (await answer.Task.WaitAsync(TimeSpan.FromSeconds(3))).Status);
        Assert.AreEqual(RegistrationState.Registered, fixture.Runtime.Registration.State);
    }

    private sealed class OptionsTransportFactory(bool faultedSend) : ISipTransportFactory
    {
        internal OptionsChannel? Channel { get; private set; }

        public SIPTransport Create(SipAccountOptions account)
        {
            var transport = new SIPTransport();
            Channel = new OptionsChannel(new IPEndPoint(IPAddress.Loopback, account.Connection.LocalPort), faultedSend);
            transport.AddSIPChannel(Channel);
            return transport;
        }
    }

    private sealed class OptionsChannel(IPEndPoint endpoint, bool faultedSend) : SIPUDPChannel(endpoint)
    {
        internal volatile bool FailOptions = true;

        public override Task<SocketError> SendAsync(SIPEndPoint dstEndPoint, byte[] buffer, bool canInitiateConnection, string? connectionIDHint)
        {
            var message = Encoding.UTF8.GetString(buffer);
            if (FailOptions && message.StartsWith("SIP/2.0 ", StringComparison.Ordinal) && message.Contains(" OPTIONS\r\n", StringComparison.Ordinal))
                return faultedSend ? Task.FromException<SocketError>(new SocketException((int)SocketError.NetworkDown))
                    : Task.FromResult(SocketError.NetworkDown);
            return base.SendAsync(dstEndPoint, buffer, canInitiateConnection, connectionIDHint);
        }
    }
}
