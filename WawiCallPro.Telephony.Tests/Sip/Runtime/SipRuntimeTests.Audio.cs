using System.Net;
using System.Net.Sockets;
using System.Text;
using SIPSorcery.SIP;
using SIPSorcery.SIP.App;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Telephony.Sip;

namespace WawiCallPro.Telephony.Tests;

public sealed partial class SipRuntimeTests
{
    [TestMethod]
    public async Task HoldUsesItsOwnReinviteDeadlineAndRequiresConfirmation()
    {
        await using var fixture = await Fixture.CreateAsync();
        var clock = new HoldDeadlineClock();
        fixture.Clock = clock;
        await fixture.RestartAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var transport = new SIPTransport();
        var channel = new HoldResponseChannel();
        transport.AddSIPChannel(channel);
        using var peer = new SIPUserAgent(transport, null, false);
        using var media = new TestMedia();
        var calling = peer.Call(fixture.Destination, "caller", "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().SingleOrDefault()?.State == CallState.Ringing);
        var id = fixture.Runtime.GetCalls().Single().Id;
        await fixture.Runtime.AnswerAsync(id);
        Assert.IsTrue(await calling.WaitAsync(TimeSpan.FromSeconds(5)));
        channel.SuppressInviteResponse = true;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var hold = fixture.Runtime.HoldAsync(id, deadline.Token);
        var expire = await clock.Expiry.Task.WaitAsync(deadline.Token);
        await channel.Suppressed.Task.WaitAsync(deadline.Token);
        Assert.IsFalse(hold.IsCompleted);
        expire();
        var failure = await Assert.ThrowsExactlyAsync<TelephonyException>(() => hold);
        Assert.AreEqual("HoldTimedOut", failure.Code);
        Assert.AreEqual(CallState.Connected, fixture.Runtime.GetCalls().Single().State);
    }

    private sealed class HoldDeadlineClock : TimeProvider
    {
        internal readonly TaskCompletionSource<Action> Expiry = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != TimeSpan.FromSeconds(15) || period != Timeout.InfiniteTimeSpan)
                return base.CreateTimer(callback, state, dueTime, period);
            var timer = base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
            Expiry.TrySetResult(() => callback(state));
            return timer;
        }
    }

    private sealed class HoldResponseChannel() : SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0))
    {
        internal volatile bool SuppressInviteResponse;
        internal readonly TaskCompletionSource Suppressed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task<SocketError> SendAsync(SIPEndPoint destination, byte[] buffer, bool canInitiateConnection, string? connectionIdHint)
        {
            if (SuppressInviteResponse)
            {
                var message = Encoding.UTF8.GetString(buffer);
                if (message.StartsWith("SIP/2.0 200 ", StringComparison.Ordinal) && message.Contains(" INVITE\r\n", StringComparison.Ordinal))
                {
                    Suppressed.TrySetResult();
                    return Task.FromResult(SocketError.Success);
                }
            }
            return base.SendAsync(destination, buffer, canInitiateConnection, connectionIdHint);
        }
    }

    [TestMethod]
    public async Task AudioCommandsTargetOnlyTheConnectedOrHeldCall()
    {
        await using var fixture = await Fixture.CreateAsync();
        var audio = new TestConversationAudio();
        fixture.Media.Wrap = inner => new MediaWithAudio(inner, audio);
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var peer = new SIPUserAgent();
        using var media = new TestMedia();
        var calling = peer.Call(fixture.Destination, "caller", "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().SingleOrDefault()?.State == CallState.Ringing);
        var id = fixture.Runtime.GetCalls().Single().Id;
        Assert.IsNull(fixture.Runtime.GetAudio(id));
        await Assert.ThrowsAsync<TelephonyException>(() => fixture.Runtime.SetMicrophoneMutedAsync(id, true));
        await fixture.Runtime.AnswerAsync(id);
        Assert.IsTrue(await calling.WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAsync<TelephonyException>(() => fixture.Runtime.SetPlaybackVolumeAsync(Guid.NewGuid(), 70));
        await fixture.Runtime.SetPlaybackVolumeAsync(id, 70);
        await fixture.Runtime.SetMicrophoneVolumeAsync(id, 55);
        await fixture.Runtime.HoldAsync(id);
        await fixture.Runtime.SetMicrophoneMutedAsync(id, true);
        Assert.AreEqual(new ConversationAudioSnapshot(70, true, 0, 0) { MicrophoneVolumePercent = 55 }, fixture.Runtime.GetAudio(id));
        await fixture.Runtime.ResumeAsync(id);
        await fixture.Runtime.HangUpAsync(id);
        Assert.IsNull(fixture.Runtime.GetAudio(id));
        await Assert.ThrowsAsync<TelephonyException>(() => fixture.Runtime.SetMicrophoneMutedAsync(id, false));
    }

    private sealed class MediaWithAudio(ISipMediaSession inner, ISipConversationAudio audio) : ISipMediaSession
    {
        public IMediaSession Session => inner.Session;
        public ISipConversationAudio ConversationAudio => audio;
        public void ApplyPlaybackSettings() => inner.ApplyPlaybackSettings();
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class TestConversationAudio : ISipConversationAudio
    {
        private ConversationAudioSnapshot _state = new(100, false, 0, 0);
        public ConversationAudioSnapshot GetAudio() => _state;
        public void SetPlaybackVolume(int percent) => _state = _state with { PlaybackVolumePercent = percent };
        public void SetMicrophoneVolume(int percent) => _state = _state with { MicrophoneVolumePercent = percent };
        public void SetMicrophoneMuted(bool muted) => _state = _state with { MicrophoneMuted = muted };
    }
}
