using SIPSorcery.SIP;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.Telephony.Tests;

public sealed partial class SipRuntimeTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RegistrationRecoversAfterRegistrarSocketIsClosedAndRebound(bool tcp)
    {
        await using var fixture = await Fixture.CreateAsync();
        if (tcp) await fixture.UseTcpAsync();
        var channel = fixture.RegistrarTransport.GetSIPChannels().Single(candidate =>
            candidate.SIPProtocol == (tcp ? SIPProtocolsEnum.tcp : SIPProtocolsEnum.udp));
        var endpoint = channel.ListeningEndPoint;
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);

        fixture.RegistrarTransport.RemoveSIPChannel(channel);
        channel.Close();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Reconnecting);
        Assert.IsTrue(fixture.Leases.Active);
        var error = await Assert.ThrowsAsync<TelephonyException>(() => fixture.Runtime.DialAsync(
            new(LexwareProductLine.Pro, "isolated-sip", "1"), "123"));
        Assert.AreEqual("NotRegistered", error.Code);

        SIPChannel replacement = tcp ? new SIPTCPChannel(endpoint) : new SIPUDPChannel(endpoint);
        fixture.RegistrarTransport.AddSIPChannel(replacement);
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        Assert.IsNull(fixture.Runtime.LastFailureCode);
        Assert.AreEqual(1, fixture.Persistence.Recoveries);
        Assert.AreEqual(0, fixture.Media.Created);
        await fixture.Runtime.DisconnectAsync();
        Assert.AreEqual(RegistrationState.Stopped, fixture.Runtime.Registration.State);
        Assert.IsFalse(fixture.Leases.Active);
        Assert.IsGreaterThan(0, fixture.Unregisters);
    }
}
