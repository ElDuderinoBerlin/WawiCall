using System.Net;
using SIPSorcery.SIP;
using SIPSorcery.SIP.App;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Telephony.Sip;

namespace WawiCallPro.Telephony.Tests;

public sealed partial class SipRuntimeTests
{
    /// <summary>
    /// The peer answers while the local hangup is already requested: the Connected observation is queued
    /// before the end request. The call must still end (as a completed conversation) instead of staying connected.
    /// </summary>
    [TestMethod]
    public async Task HangUpRacingWithTheRemoteAnswerEndsTheCallAsCompleted()
    {
        await using var fixture = await Fixture.CreateAsync();
        var answerApplied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Media.Wrap = inner => new AnswerSignalMedia(inner, () => answerApplied.TrySetResult());
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var peerTransport = new SIPTransport();
        var peerChannel = new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0));
        peerTransport.AddSIPChannel(peerChannel);
        using var peer = new SIPUserAgent(peerTransport, null, true);
        using var peerMedia = new TestMedia();
        var allowAnswer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        peer.OnIncomingCall += async (agent, request) =>
        {
            var incoming = agent.AcceptCall(request);
            incoming.Progress(SIPResponseStatusCodesEnum.Ringing, null, null, null, null);
            await allowAnswer.Task;
            await agent.Answer(incoming, peerMedia.Session);
        };

        // Hold the serialized event loop while the call is ringing so that later observations queue up in order.
        using var loopGate = new ManualResetEventSlim(false);
        var ringingPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Runtime.CallChanged += (_, change) =>
        {
            if (change.Call.State != CallState.Ringing) return;
            ringingPublished.TrySetResult();
            loopGate.Wait(TimeSpan.FromSeconds(8));
        };
        var id = await fixture.Runtime.DialAsync(new CompanyKey(LexwareProductLine.Pro, "isolated-sip", "1"),
            "sip:peer@127.0.0.1:" + peerChannel.Port);
        Task? hangUp = null;
        try
        {
            await ringingPublished.Task.WaitAsync(TimeSpan.FromSeconds(8));
            allowAnswer.TrySetResult();
            // The user agent reported the answer, so Connected is already queued behind the held Ringing event.
            await answerApplied.Task.WaitAsync(TimeSpan.FromSeconds(8));
            hangUp = fixture.Runtime.HangUpAsync(id);
            await Task.Delay(300);
            Assert.IsFalse(hangUp.IsCompleted, "The end request has to wait behind the queued Connected observation.");
        }
        finally { loopGate.Set(); }

        await hangUp.WaitAsync(TimeSpan.FromSeconds(8));
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Ended);
        Assert.AreEqual(CallEndReason.Completed, fixture.Runtime.GetCalls().Single().EndReason);
        await UntilAsync(() => fixture.Media.Created == fixture.Media.Closed);
    }

    private sealed class AnswerSignalMedia(ISipMediaSession inner, Action answered) : ISipMediaSession
    {
        public IMediaSession Session => inner.Session;
        public ISipConversationAudio? ConversationAudio => inner.ConversationAudio;
        public void ApplyPlaybackSettings()
        {
            inner.ApplyPlaybackSettings();
            answered();
        }
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
