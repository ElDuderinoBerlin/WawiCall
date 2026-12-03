using System.Net;
using System.Net.Sockets;
using SIPSorcery.SIP;
using SIPSorcery.SIP.App;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Security;

namespace WawiCallPro.Telephony.Tests;

public sealed partial class SipRuntimeTests
{
    [TestMethod]
    [DataRow(SipTransport.Udp, "::1")]
    [DataRow(SipTransport.Udp, "[::1]")]
    [DataRow(SipTransport.Tcp, "::1")]
    public async Task Ipv6LoopbackRegistersDialsAndUnregisters(SipTransport protocol, string server)
    {
        await using var fixture = await Fixture.CreateAsync();
        SIPChannel registrar = protocol == SipTransport.Udp
            ? new SIPUDPChannel(new IPEndPoint(IPAddress.IPv6Loopback, 0))
            : new SIPTCPChannel(new IPEndPoint(IPAddress.IPv6Loopback, 0));
        fixture.RegistrarTransport.AddSIPChannel(registrar);
        using (var probe = new Socket(AddressFamily.InterNetworkV6,
                   protocol == SipTransport.Udp ? SocketType.Dgram : SocketType.Stream,
                   protocol == SipTransport.Udp ? ProtocolType.Udp : ProtocolType.Tcp))
        {
            probe.Bind(new IPEndPoint(IPAddress.IPv6Loopback, 0));
            fixture.LocalPort = ((IPEndPoint)probe.LocalEndPoint!).Port;
        }

        var registration = new TaskCompletionSource<(SIPEndPoint Peer, SIPURI Contact)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var invitation = new TaskCompletionSource<SIPURI>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.RegistrarTransport.SIPTransportRequestReceived += async (_, peer, request) =>
        {
            if (request.Method == SIPMethodsEnum.REGISTER && request.Header.Expires != 0)
                registration.TrySetResult((peer, request.Header.Contact[0].ContactURI));
            if (request.Method == SIPMethodsEnum.INVITE)
            {
                invitation.TrySetResult(request.URI);
                await fixture.RegistrarTransport.SendResponseAsync(SIPResponse.GetResponse(request, SIPResponseStatusCodesEnum.BusyHere, null));
            }
        };
        var protector = new WindowsUserSecretProtector();
        await fixture.RestoreSettingsAsync(new()
        {
            SipAccount = new()
            {
                Server = server,
                Port = registrar.Port,
                Username = "workstation",
                Password = protector.Protect("isolated-secret", SipAccountOptions.PasswordPurpose),
                Transport = protocol,
                Connection = new()
                {
                    BindAddress = "::1", LocalPort = fixture.LocalPort, RegistrationTimeoutSeconds = 2,
                    RetryIntervalSeconds = 1, RingTimeoutSeconds = 5
                }
            }
        });

        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        var registered = await registration.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.AreEqual(IPAddress.IPv6Loopback, registered.Peer.Address);
        Assert.AreEqual(fixture.LocalPort, registered.Peer.Port);
        Assert.AreEqual(new IPEndPoint(IPAddress.IPv6Loopback, fixture.LocalPort).ToString(), registered.Contact.Host);
        Assert.AreEqual(protocol == SipTransport.Udp ? SIPProtocolsEnum.udp : SIPProtocolsEnum.tcp, registered.Contact.Protocol);

        var id = await fixture.Runtime.DialAsync(new(LexwareProductLine.Pro, "isolated-sip", "1"), "123");
        var target = await invitation.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.AreEqual(new IPEndPoint(IPAddress.IPv6Loopback, registrar.Port).ToString(), target.Host);
        Assert.AreEqual("123", target.User);
        await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.Id == id && call.State is CallState.Ended or CallState.Failed));

        using var caller = new SIPUserAgent(fixture.RegistrarTransport, null, false);
        using var media = new TestMedia();
        var call = caller.Call(registered.Contact.ToString(), "caller", "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().Any(item => item.Direction == CallDirection.Incoming && item.State == CallState.Ringing));
        var incoming = fixture.Runtime.GetCalls().Single(item => item.Direction == CallDirection.Incoming);
        await fixture.Runtime.RejectAsync(incoming.Id);
        Assert.IsFalse(await call.WaitAsync(TimeSpan.FromSeconds(4)));
        Assert.AreEqual(CallEndReason.Rejected, fixture.Runtime.GetCalls().Single(item => item.Id == incoming.Id).EndReason);

        await fixture.Runtime.DisconnectAsync();
        Assert.IsGreaterThan(0, fixture.Unregisters);
        Assert.IsFalse(fixture.Leases.Active);
    }
}
