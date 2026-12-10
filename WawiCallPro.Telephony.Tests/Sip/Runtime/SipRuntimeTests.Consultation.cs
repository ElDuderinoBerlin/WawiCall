using System.Net;
using SIPSorcery.SIP;
using SIPSorcery.SIP.App;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.Telephony.Tests;

public sealed partial class SipRuntimeTests
{
    [TestMethod]
    [DataRow("connected")]
    [DataRow("incoming")]
    [DataRow("cancel")]
    [DataRow("busy")]
    [DataRow("timeout")]
    [DataRow("remote")]
    [DataRow("primary")]
    [DataRow("shutdown")]
    [DataRow("conference")]
    [DataRow("conference-remote")]
    [DataRow("conference-failure")]
    public async Task ConsultationKeepsSeparateDialogsAndReturnsToPrimary(string outcome)
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Media.FailConference = outcome == "conference-failure";
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);

        using var firstTransport = new SIPTransport();
        using var secondTransport = new SIPTransport();
        var firstChannel = new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0));
        var secondChannel = new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0));
        firstTransport.AddSIPChannel(firstChannel);
        secondTransport.AddSIPChannel(secondChannel);
        using var firstPeer = new SIPUserAgent(firstTransport, null, true);
        using var secondPeer = new SIPUserAgent(secondTransport, null, true);
        using var firstMedia = new TestMedia();
        using var secondMedia = new TestMedia();
        var firstInvite = new TaskCompletionSource<SIPRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondInvite = new TaskCompletionSource<SIPRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        firstPeer.OnIncomingCall += async (agent, request) =>
        {
            firstInvite.TrySetResult(request);
            await agent.Answer(agent.AcceptCall(request), firstMedia.Session);
        };
        if (outcome == "incoming")
            firstTransport.SIPRequestOutTraceEvent += (_, _, request) =>
            {
                if (request.Method == SIPMethodsEnum.INVITE && string.IsNullOrEmpty(request.Header.To.ToTag))
                    firstInvite.TrySetResult(request);
            };
        secondPeer.OnIncomingCall += async (agent, request) =>
        {
            var incoming = agent.AcceptCall(request);
            incoming.CallCancelled += (_, _) => secondEnded.TrySetResult();
            if (outcome == "busy")
                incoming.Reject(SIPResponseStatusCodesEnum.BusyHere, null);
            else if (outcome is "connected" or "incoming" or "remote" or "primary" or "shutdown" || outcome.StartsWith("conference", StringComparison.Ordinal))
                await agent.Answer(incoming, secondMedia.Session);
            else
                incoming.Progress(SIPResponseStatusCodesEnum.Ringing, null, null, null, null);
            secondInvite.TrySetResult(request);
        };
        secondPeer.OnCallHungup += _ => secondEnded.TrySetResult();

        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-sip", "1");
        Guid primary;
        if (outcome == "incoming")
        {
            var incoming = firstPeer.Call(fixture.Destination, null, null, firstMedia.Session, 5);
            await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.State == CallState.Ringing));
            primary = fixture.Runtime.GetCalls().Single().Id;
            await fixture.Runtime.AnswerAsync(primary);
            Assert.IsTrue(await incoming.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        else primary = await fixture.Runtime.DialAsync(company, $"sip:first@127.0.0.1:{firstChannel.Port}");
        CallSnapshot Call(Guid id) => fixture.Runtime.GetCalls().Single(call => call.Id == id);
        await UntilAsync(() => Call(primary).State == CallState.Connected);
        var secondary = await fixture.Runtime.StartConsultationAsync(primary, $"sip:second@127.0.0.1:{secondChannel.Port}");
        var firstRequest = await firstInvite.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var secondRequest = await secondInvite.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreNotEqual(firstRequest.Header.CallId, secondRequest.Header.CallId);
        Assert.AreEqual(fixture.LocalPort, secondRequest.RemoteSIPEndPoint.Port);
        if (outcome != "incoming") Assert.AreEqual(fixture.LocalPort, firstRequest.RemoteSIPEndPoint.Port);
        Assert.IsTrue(fixture.Runtime.IsConsultationCall(secondary));

        if (outcome != "busy")
        {
            Assert.AreEqual(CallState.Held, Call(primary).State);
            Assert.AreEqual(secondary, fixture.Runtime.GetConsultationCallId(primary));
            Assert.IsTrue(firstPeer.IsCallActive);
            await Assert.ThrowsExactlyAsync<TelephonyException>(() => fixture.Runtime.ResumeAsync(primary));
        }

        if (outcome is "connected" or "incoming" or "remote" or "primary" or "shutdown" || outcome.StartsWith("conference", StringComparison.Ordinal))
        {
            await UntilAsync(() => Call(secondary).State == CallState.Connected);
            Assert.IsTrue(secondPeer.IsCallActive);
        }

        if (outcome is "conference" or "conference-remote")
        {
            await fixture.Runtime.MergeConsultationAsync(primary);
            Assert.AreEqual(CallState.Connected, Call(primary).State);
            Assert.AreEqual(CallState.Connected, Call(secondary).State);
            Assert.IsTrue(fixture.Runtime.IsConferenceActive(primary));
            Assert.IsTrue(fixture.Runtime.IsConferenceActive(secondary));
            Assert.AreEqual(1, fixture.Media.ConferencesCreated);
            Assert.AreEqual(0, fixture.Media.ConferencesClosed);
        }
        else if (outcome == "conference-failure")
        {
            await Assert.ThrowsExactlyAsync<TelephonyException>(() => fixture.Runtime.MergeConsultationAsync(primary));
            Assert.AreEqual(CallState.Held, Call(primary).State);
            Assert.AreEqual(CallState.Connected, Call(secondary).State);
            Assert.IsFalse(fixture.Runtime.IsConferenceActive(primary));
        }

        switch (outcome)
        {
            case "connected":
            case "incoming":
            case "cancel":
            case "conference":
            case "conference-failure":
                await fixture.Runtime.CancelConsultationAsync(primary);
                await secondEnded.Task.WaitAsync(TimeSpan.FromSeconds(5));
                break;
            case "remote":
            case "conference-remote":
                secondPeer.Hangup();
                break;
            case "primary":
                firstPeer.Hangup();
                await secondEnded.Task.WaitAsync(TimeSpan.FromSeconds(5));
                break;
            case "shutdown":
                await fixture.Runtime.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(10));
                await secondEnded.Task.WaitAsync(TimeSpan.FromSeconds(5));
                break;
        }

        await UntilAsync(() => Call(secondary).State is CallState.Ended or CallState.Failed);
        await UntilAsync(() => fixture.Runtime.GetConsultationCallId(primary) is null);
        if (outcome is "primary" or "shutdown")
        {
            Assert.AreEqual(outcome == "shutdown" ? CallState.Failed : CallState.Ended, Call(primary).State);
        }
        else
        {
            await UntilAsync(() => Call(primary).State == CallState.Connected);
            Assert.IsTrue(firstPeer.IsCallActive);
            await fixture.Runtime.HangUpAsync(primary);
        }
        await UntilAsync(() => fixture.Media.Created == fixture.Media.Closed);
        Assert.IsFalse(fixture.Runtime.IsConferenceActive(primary));
        Assert.AreEqual(fixture.Media.ConferencesCreated, fixture.Media.ConferencesClosed);
        Assert.AreEqual(outcome == "shutdown" ? RegistrationState.Stopped : RegistrationState.Registered, fixture.Runtime.Registration.State);
    }
}
