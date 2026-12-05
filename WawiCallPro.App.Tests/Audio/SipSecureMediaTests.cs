using System.Net;
using SIPSorcery.Media;
using SIPSorcery.Net;
using SIPSorcery.SIP;
using SIPSorcery.SIP.App;
using SIPSorceryMedia.Abstractions;
using WawiCallPro.Audio;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Tests;

[TestClass]
public sealed class SipSecureMediaTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task IsolatedSipCallNegotiatesSrtpAndCarriesAudioInBothDirections(bool outgoing)
    {
        var callerTransport = new SIPTransport();
        var calleeTransport = new SIPTransport();
        try
        {
            callerTransport.AddSIPChannel(new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0)));
            var channel = new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0));
            calleeTransport.AddSIPChannel(channel);
            using var caller = new SIPUserAgent(callerTransport, null);
            using var callee = new SIPUserAgent(calleeTransport, null);
            using var appMedia = CreateMedia(true, 42000, 42100);
            using var peerMedia = CreateMedia(true);
            var receiveAtApp = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var receiveAtPeer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            appMedia.OnRtpPacketReceived += (_, _, packet) =>
            {
                if (packet.Payload.AsSpan().SequenceEqual(new byte[] { 0x80, 0x81, 0x82 })) receiveAtApp.TrySetResult();
            };
            peerMedia.OnRtpPacketReceived += (_, _, packet) =>
            {
                if (packet.Payload.AsSpan().SequenceEqual(new byte[] { 0x90, 0x91, 0x92 })) receiveAtPeer.TrySetResult();
            };
            var answered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            callee.OnIncomingCall += async (agent, request) =>
            {
                try { answered.TrySetResult(await agent.Answer(agent.AcceptCall(request), outgoing ? peerMedia : appMedia)); }
                catch (Exception error) { answered.TrySetException(error); }
            };
            var connected = await caller.Call($"sip:loopback@127.0.0.1:{channel.ListeningSIPEndPoint.Port}", null, null,
                outgoing ? appMedia : peerMedia, 5).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.IsTrue(connected);
            Assert.IsTrue(await answered.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.IsTrue(appMedia.IsSecureContextReady());
            Assert.IsTrue(peerMedia.IsSecureContextReady());
            var appChannel = appMedia.AudioStream.GetRTPChannel();
            Assert.IsTrue(appChannel.RTPPort is >= 42000 and < 42100);
            Assert.AreEqual(0, appChannel.RTPPort % 2);
            Assert.AreEqual(appChannel.RTPPort + 1, appChannel.ControlPort);
            Assert.IsTrue(appChannel.ControlPort <= 42100);
            appMedia.SendAudio(160, [0x90, 0x91, 0x92]);
            peerMedia.SendAudio(160, [0x80, 0x81, 0x82]);
            await Task.WhenAll(receiveAtApp.Task, receiveAtPeer.Task).WaitAsync(TimeSpan.FromSeconds(5));
            caller.Hangup();
        }
        finally
        {
            callerTransport.Shutdown();
            calleeTransport.Shutdown();
        }
    }

    [TestMethod]
    public void RequiredSrtpRejectsPlainRtpOffersAndAnswers()
    {
        using var required = CreateMedia(true);
        using var clear = CreateMedia(false);
        Assert.AreEqual(SetDescriptionResultEnum.CryptoNegotiationFailed,
            required.SetRemoteDescription(SdpType.offer, clear.CreateOffer(IPAddress.Loopback)));

        using var outgoing = CreateMedia(true);
        Assert.AreEqual("RTP/SAVP", outgoing.CreateOffer(IPAddress.Loopback).Media.Single().Transport);
        Assert.AreEqual(SetDescriptionResultEnum.CryptoNegotiationFailed,
            outgoing.SetRemoteDescription(SdpType.answer, clear.CreateOffer(IPAddress.Loopback)));
    }

    private static ConversationVoipMediaSession CreateMedia(bool required, int portFrom = 0, int portTo = 0)
    {
        var connection = new SipConnectionOptions
        {
            BindAddress = "127.0.0.1",
            RequireSrtp = required,
            RtpPortFrom = portFrom,
            RtpPortTo = portTo
        };
        var media = new ConversationVoipMediaSession(WindowsSipMediaSessionFactory.CreateMediaConfig(
            connection, new MediaEndPoints()));
        media.addTrack(new MediaStreamTrack(new AudioFormat(SDPWellKnownMediaFormatsEnum.PCMU)));
        return media;
    }
}
