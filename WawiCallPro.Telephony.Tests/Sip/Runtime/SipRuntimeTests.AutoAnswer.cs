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
        var clock = new AutoAnswerClock();
        if (shouldAnswer)
        {
            fixture.Clock = clock;
            await fixture.RestartAsync();
        }
        await fixture.SetIncomingCallsAsync(new() { RingsBeforeAnswer = 1, CallerPatterns = [pattern] });
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);

        using var peer = registeredProxy ? new SIPUserAgent(fixture.RegistrarTransport, null, false) : new SIPUserAgent();
        using var media = new TestMedia();
        var incoming = peer.Call(fixture.Destination, caller, "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().SingleOrDefault()?.State == CallState.Ringing);
        if (shouldAnswer)
        {
            var completeRing = await clock.RingElapsed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsFalse(incoming.IsCompleted, "Auto-answer must wait for the first ring cycle.");
            completeRing();
            Assert.IsTrue(await incoming.WaitAsync(TimeSpan.FromSeconds(5)));
            await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Connected);
            var connected = fixture.Runtime.GetCalls().Single();
            Assert.IsGreaterThanOrEqualTo(TimeSpan.FromSeconds(IncomingCallSettings.SecondsPerRing),
                connected.AnsweredAtUtc!.Value - connected.StartedAtUtc);
            await fixture.Runtime.HangUpAsync(connected.Id);
        }
        else
        {
            Assert.IsFalse(incoming.IsCompleted, "The call should still be ringing.");
            await Task.Delay(TimeSpan.FromSeconds(IncomingCallSettings.SecondsPerRing) + TimeSpan.FromMilliseconds(350));
            Assert.AreEqual(CallState.Ringing, fixture.Runtime.GetCalls().Single().State);
            await fixture.Runtime.RejectAsync(fixture.Runtime.GetCalls().Single().Id);
        }
    }

    private sealed class AutoAnswerClock : TimeProvider
    {
        private static readonly TimeSpan RingCycle = TimeSpan.FromSeconds(IncomingCallSettings.SecondsPerRing);
        private long _utcTicks = DateTimeOffset.UtcNow.UtcTicks;
        internal readonly TaskCompletionSource<Action> RingElapsed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != RingCycle || period != Timeout.InfiniteTimeSpan)
                return base.CreateTimer(callback, state, dueTime, period);

            var timer = base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
            RingElapsed.TrySetResult(() =>
            {
                Interlocked.Add(ref _utcTicks, dueTime.Ticks);
                callback(state);
            });
            return timer;
        }
    }
}
