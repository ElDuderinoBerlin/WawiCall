using SIPSorcery.SIP.App;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.Telephony.Tests;

public sealed partial class SipRuntimeTests
{
    [TestMethod]
    [DataRow("03012345678", "+4930123456??", true, true)]
    [DataRow("+493012345678", "+4930123456*", true, true)]
    [DataRow("03012345678", "+4940123456*", true, false)]
    [DataRow("03012345678", "+4930123456*", false, false)]
    public async Task AutoAnswerMatchesNormalizedNumbersFromTheRegisteredProxy(
        string caller, string pattern, bool registeredProxy, bool shouldAnswer)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.SetIncomingCallsAsync(new() { RingsBeforeAnswer = 1, CallerPatterns = [pattern] });
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);

        using var peer = registeredProxy ? new SIPUserAgent(fixture.RegistrarTransport, null, false) : new SIPUserAgent();
        using var media = new TestMedia();
        var incoming = peer.Call(fixture.Destination, caller, "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().SingleOrDefault()?.State == CallState.Ringing);
        Assert.IsFalse(incoming.IsCompleted, "Auto-answer must wait for the first ring cycle.");
        if (shouldAnswer)
        {
            Assert.IsTrue(await incoming.WaitAsync(TimeSpan.FromSeconds(5)));
            await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Connected);
            var connected = fixture.Runtime.GetCalls().Single();
            Assert.IsGreaterThanOrEqualTo(TimeSpan.FromSeconds(IncomingCallSettings.SecondsPerRing),
                connected.AnsweredAtUtc!.Value - connected.StartedAtUtc);
            await fixture.Runtime.HangUpAsync(connected.Id);
        }
        else
        {
            await Task.Delay(TimeSpan.FromSeconds(IncomingCallSettings.SecondsPerRing) + TimeSpan.FromMilliseconds(350));
            Assert.AreEqual(CallState.Ringing, fixture.Runtime.GetCalls().Single().State);
            await fixture.Runtime.RejectAsync(fixture.Runtime.GetCalls().Single().Id);
        }
    }
}
