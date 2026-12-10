using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using CSCore.CoreAudioAPI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SIPSorcery.Media;
using SIPSorcery.Net;
using SIPSorcery.SIP.App;
using SIPSorceryMedia.Abstractions;
using WawiCallPro.Audio;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Telephony.Sip;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Security;

namespace WawiCallPro.App.Tests;

[TestClass]
public sealed class ConversationDeviceRecoveryTests
{
    private static readonly AudioFormat Pcmu = new(SDPWellKnownMediaFormatsEnum.PCMU);

    [TestMethod]
    public async Task ConversationOutputFadesInWithoutChangingTheObservedPcm()
    {
        using var codec = new AudioEncoder();
        await using var observed = new PcmObservingAudioEncoder(codec);
        var observer = new ReceivedPcmProbe();
        await using var subscription = observed.Subscribe(observer);
        var output = new ConversationPlaybackEncoder(observed);
        var silence = codec.EncodeAudio(new short[160], Pcmu);
        Assert.IsTrue(output.DecodeAudio(silence, Pcmu).All(sample => sample == 0));

        var packet = codec.EncodeAudio(Enumerable.Repeat((short)12000, 80).ToArray(), Pcmu);
        var expected = codec.DecodeAudio(packet, Pcmu);
        var first = output.DecodeAudio(packet, Pcmu);
        CollectionAssert.AreEqual(expected, observer.Samples);
        Assert.AreEqual((short)0, first[0]);
        Assert.IsTrue(first[^1] > 0 && first[^1] < expected[^1]);

        var second = output.DecodeAudio(packet, Pcmu);
        Assert.IsTrue(second[0] > first[^1]);
        Assert.AreEqual(expected[^1], second[^1]);
        CollectionAssert.AreEqual(expected, observer.Samples);
        CollectionAssert.AreEqual(expected, output.DecodeAudio(packet, Pcmu));
    }

    private sealed class ReceivedPcmProbe : IConversationPcmObserver
    {
        public short[] Samples { get; private set; } = [];

        public bool TryObserve(ConversationAudioSide side, int sampleRate, int channels, ReadOnlySpan<short> samples)
        {
            if (side == ConversationAudioSide.Received) Samples = samples.ToArray();
            return true;
        }
    }

    [TestMethod]
    public async Task AutomaticSipBindAdvertisesAReachableAudioAddressInAnOutgoingOffer()
    {
        using var services = new ServiceCollection().AddAudioConversion().AddLogging().BuildServiceProvider();
        var factory = new WindowsSipMediaSessionFactory(services.GetRequiredService<ISipRtpPcmBridgeFactory>());
        await using var owned = factory.Create(new SipAccountOptions(), new());

        var offer = owned.Session.CreateOffer(null);
        Assert.IsTrue(IPAddress.TryParse(offer.Connection.ConnectionAddress, out var advertised));
        Assert.AreNotEqual(IPAddress.Any, advertised);
        Assert.AreNotEqual(IPAddress.IPv6Any, advertised);
        Assert.IsTrue(offer.Media.Single(media => media.Media == SDPMediaTypesEnum.audio).Port > 0);

        using var peer = new VoIPMediaSession(format => format.Codec == AudioCodecsEnum.PCMU);
        Assert.AreEqual(SetDescriptionResultEnum.OK, peer.SetRemoteDescription(SdpType.offer, offer));
        Assert.AreEqual(SetDescriptionResultEnum.OK, owned.Session.SetRemoteDescription(SdpType.answer, peer.CreateAnswer(advertised)));
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ((VoIPMediaSession)owned.Session).OnRtpPacketReceived += (_, media, _) =>
        {
            if (media == SDPMediaTypesEnum.audio) received.TrySetResult();
        };
        await peer.Start();
        peer.SendAudio(160, new AudioEncoder().EncodeAudio(new short[160], Pcmu));
        await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    [DataRow("127.0.0.1", false)]
    [DataRow("127.0.0.1", true)]
    [DataRow("::1", false)]
    [DataRow("::1", true)]
    public async Task SipRtpReturnRouteFollowsTheConfiguredPolicyForATranslatedSourcePort(string address, bool followSource)
    {
        var local = IPAddress.Parse(address);
        using var services = new ServiceCollection().AddAudioConversion().AddLogging().BuildServiceProvider();
        var factory = new WindowsSipMediaSessionFactory(services.GetRequiredService<ISipRtpPcmBridgeFactory>());
        await using var owned = factory.Create(new SipAccountOptions
        {
            Connection = new() { BindAddress = address, AcceptRtpFromAny = followSource, CodecOrder = "PCMU" }
        }, new());
        var media = (VoIPMediaSession)owned.Session;
        var offer = media.CreateOffer(local);
        Assert.AreEqual(local, IPAddress.Parse(offer.Connection.ConnectionAddress));
        using var peer = new VoIPMediaSession(format => format.Codec == AudioCodecsEnum.PCMU);
        Assert.AreEqual(SetDescriptionResultEnum.OK, peer.SetRemoteDescription(SdpType.offer, offer));
        var answer = peer.CreateAnswer(local);
        var peerAudio = answer.Media.Single(item => item.Media == SDPMediaTypesEnum.audio);
        peerAudio.SsrcAttributes.Clear();
        Assert.AreEqual(SetDescriptionResultEnum.OK, media.SetRemoteDescription(SdpType.answer, answer));
        Assert.AreEqual(new IPEndPoint(local, peerAudio.Port), media.AudioStream.DestinationEndPoint);

        using var translated = new UdpClient(new IPEndPoint(local, 0));
        var translatedSource = (IPEndPoint)translated.Client.LocalEndPoint!;
        var incoming = new TaskCompletionSource<IPEndPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        media.OnRtpPacketReceived += (source, kind, packet) =>
        {
            if (kind == SDPMediaTypesEnum.audio && packet.Header.SyncSource == 12345) incoming.TrySetResult(source);
        };
        var rtp = new RTPPacket(160);
        rtp.Header.SyncSource = 12345;
        rtp.Header.SequenceNumber = 1;
        rtp.Header.Timestamp = 160;
        var bytes = rtp.GetBytes();
        var destination = new IPEndPoint(local, offer.Media.Single(item => item.Media == SDPMediaTypesEnum.audio).Port);
        await translated.SendAsync(bytes, bytes.Length, destination);
        Assert.AreEqual(translatedSource, await incoming.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(followSource ? translatedSource : new IPEndPoint(local, peerAudio.Port), media.AudioStream.DestinationEndPoint);
    }

    [TestMethod]
    [DataRow("PCMA, PCMU", true, new[] { 8, 0 })]
    [DataRow("G722, PCMU, PCMA", false, new[] { 9, 0, 8 })]
    [DataRow("PCMU", true, new[] { 0 })]
    public async Task SipProfileCodecOrderControlsOutgoingSdp(string codecOrder, bool enableG722, int[] expectedPayloads)
    {
        using var services = new ServiceCollection().AddAudioConversion().AddLogging().BuildServiceProvider();
        var factory = new WindowsSipMediaSessionFactory(services.GetRequiredService<ISipRtpPcmBridgeFactory>());
        var account = new SipAccountOptions
        {
            Connection = new() { BindAddress = "127.0.0.1", CodecOrder = codecOrder, EnableG722 = enableG722 }
        };
        await using var owned = factory.Create(account, new());
        var offer = owned.Session.CreateOffer(IPAddress.Loopback);
        var audio = offer.Media.Single(media => media.Media == SDPMediaTypesEnum.audio);
        CollectionAssert.AreEqual(expectedPayloads, audio.MediaFormats.Keys.Where(payload => payload is 0 or 8 or 9).ToArray());
    }

    [TestMethod]
    public void LivePeaksScaleWithVolumeAndExpireWhenAudioStops()
    {
        var clock = new PeakClock();
        var peaks = new ConversationPcmPeaks(clock);
        peaks.TryObserve(ConversationAudioSide.Sent, 8000, 1, [short.MinValue]);
        peaks.TryObserve(ConversationAudioSide.Received, 8000, 1, [16384]);
        Assert.AreEqual(100, peaks.MicrophonePercent);
        Assert.AreEqual(20, peaks.PlaybackPercent(40));
        Assert.AreEqual(0, peaks.PlaybackPercent(0));
        clock.Ticks = TimeSpan.FromMilliseconds(400).Ticks;
        Assert.AreEqual(0, peaks.MicrophonePercent);
        Assert.AreEqual(0, peaks.PlaybackPercent(100));
    }

    private sealed class PeakClock : TimeProvider
    {
        internal long Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Ticks;
    }

    [TestMethod]
    public async Task ConferenceMixesThreeVoicesAcrossDifferentSrtpCodecsAndRecoversDevices()
    {
        var root = Path.Combine(Path.GetTempPath(), "wcp-conference-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new ConfigurationStore(new ConfigurationLocation(root), new ApplicationOptionsValidator(new WindowsUserSecretProtector()));
            await settings.SaveAsync(new() { Devices = new() { CaptureDeviceId = "mic-a", PlaybackDeviceId = "speaker-a" } });
            var configuration = new ApplicationConfigurationService(settings);
            await configuration.StartAsync(CancellationToken.None);
            using var services = new ServiceCollection().AddAudioConversion().AddLogging().BuildServiceProvider();
            var hardware = new Hardware();
            var factory = new WindowsSipMediaSessionFactory(services.GetRequiredService<ISipRtpPcmBridgeFactory>(), hardware,
                configuration, TimeProvider.System, NullLogger.Instance);
            var account = new SipAccountOptions
            {
                Transport = SipTransport.Tls,
                Connection = new() { BindAddress = "127.0.0.1", RequireSrtp = true }
            };
            await using var first = factory.Create(account, configuration.Current.Options.Devices);
            await using var second = factory.Create(account, configuration.Current.Options.Devices);
            using var firstPeer = CreatePeer(AudioCodecsEnum.PCMA);
            using var secondPeer = CreatePeer(AudioCodecsEnum.G722);
            await ConnectAsync(first, firstPeer);
            await ConnectAsync(second, secondPeer);
            await using var conference = await factory.JoinAsync(first, second);
            await UntilAsync(() => hardware.Current("speaker-a")?.Format.Equals(ConversationPlaybackEncoder.ConferenceFormat) == true
                && hardware.Devices.Count(device => !device.Closed && device.Id == "mic-a") == 1
                && hardware.Devices.Count(device => !device.Closed && device.Id == "speaker-a") == 1);
            var playback = hardware.Current("speaker-a")!;
            var microphone = hardware.Devices.Single(device => !device.Closed && device.Id == "mic-a");

            var firstMix = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondMix = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var localMix = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var firstDecoder = new AudioEncoder();
            using var secondDecoder = new AudioEncoder();
            firstPeer.OnAudioFrameReceived += frame =>
            {
                if (ContainsMix(firstDecoder.DecodeAudio(frame.EncodedAudio, frame.AudioFormat), frame.AudioFormat.ClockRate, 350, 1400, 800))
                    firstMix.TrySetResult();
            };
            secondPeer.OnAudioFrameReceived += frame =>
            {
                if (ContainsMix(secondDecoder.DecodeAudio(frame.EncodedAudio, frame.AudioFormat), frame.AudioFormat.ClockRate, 350, 800, 1400))
                    secondMix.TrySetResult();
            };
            playback.ConferencePcm = samples =>
            {
                if (ContainsMix(samples, 16000, 800, 1400, 350)) localMix.TrySetResult();
            };
            using var firstEncoder = new AudioEncoder();
            using var secondEncoder = new AudioEncoder();
            var formatA = firstPeer.AudioStream.NegotiatedFormat.ToAudioFormat();
            var formatB = secondPeer.AudioStream.NegotiatedFormat.ToAudioFormat();
            Assert.AreEqual(AudioCodecsEnum.PCMA, formatA.Codec);
            Assert.AreEqual(AudioCodecsEnum.G722, formatB.Codec);
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
            for (var frame = 0; frame < 150 && !(firstMix.Task.IsCompleted && secondMix.Task.IsCompleted && localMix.Task.IsCompleted); frame++)
            {
                await timer.WaitForNextTickAsync();
                microphone.Send(Tone(microphone.Format.ClockRate, 350));
                firstPeer.SendAudio(160, firstEncoder.EncodeAudio(Tone(8000, 800), formatA));
                secondPeer.SendAudio(160, secondEncoder.EncodeAudio(Tone(16000, 1400), formatB));
            }
            Assert.IsTrue(firstMix.Task.IsCompleted, "PCMA peer hears only microphone and G.722 peer.");
            Assert.IsTrue(secondMix.Task.IsCompleted, "G.722 peer hears only microphone and PCMA peer.");
            Assert.IsTrue(localMix.Task.IsCompleted, "Local playback hears only both peers.");

            var snapshot = await settings.LoadAsync();
            await settings.SaveAsync(snapshot.Options with { Devices = snapshot.Options.Devices with
                { CaptureDeviceId = "mic-b", PlaybackDeviceId = "speaker-b" } }, snapshot);
            await UntilAsync(() => microphone.Closed && playback.Closed && hardware.Current("mic-b")?.Running == true
                && hardware.Current("speaker-b")?.Format.Equals(ConversationPlaybackEncoder.ConferenceFormat) == true);
            Assert.AreEqual(2, hardware.Devices.Count(device => !device.Closed));
            Assert.IsTrue(firstPeer.IsSecureContextReady() && secondPeer.IsSecureContextReady());

            var mixedPlayback = hardware.Current("speaker-b")!;
            var remainingPackets = 0;
            secondPeer.OnAudioFrameReceived += _ => Interlocked.Increment(ref remainingPackets);
            await conference.DisposeAsync();
            await first.DisposeAsync();
            await UntilAsync(() => mixedPlayback.Closed && hardware.Current("mic-b") is { Running: true, Closed: false }
                && hardware.Current("speaker-b") is { Closed: false } output
                && !output.Format.Equals(ConversationPlaybackEncoder.ConferenceFormat));
            var remainingPlayback = hardware.Current("speaker-b")!;
            var packetsBefore = Volatile.Read(ref remainingPackets);
            var remainingCapture = hardware.Current("mic-b")!;
            remainingCapture.Send(Tone(remainingCapture.Format.ClockRate, 350));
            secondPeer.SendAudio(160, secondEncoder.EncodeAudio(Tone(16000, 1400), formatB));
            await UntilAsync(() => Volatile.Read(ref remainingPackets) > packetsBefore && Volatile.Read(ref remainingPlayback.Received) > 0);
            Assert.IsTrue(secondPeer.IsSecureContextReady());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }

        static VoIPMediaSession CreatePeer(AudioCodecsEnum codec)
        {
            var session = new VoIPMediaSession(WindowsSipMediaSessionFactory.CreateMediaConfig(
                new SipConnectionOptions { BindAddress = "127.0.0.1", RequireSrtp = true }, new MediaEndPoints()));
            // Supply a source track so the peer can inject encoded test audio without a native device.
            using var encoder = new AudioEncoder();
            session.addTrack(new MediaStreamTrack(encoder.SupportedFormats.Single(format => format.Codec == codec)));
            return session;
        }

        static async Task ConnectAsync(ISipMediaSession owner, VoIPMediaSession peer)
        {
            var session = (VoIPMediaSession)owner.Session;
            Assert.AreEqual(SetDescriptionResultEnum.OK, peer.SetRemoteDescription(SdpType.offer, session.CreateOffer(IPAddress.Loopback)));
            Assert.AreEqual(SetDescriptionResultEnum.OK, session.SetRemoteDescription(SdpType.answer, peer.CreateAnswer(IPAddress.Loopback)));
            await peer.Start();
            await session.Start();
            owner.ApplyPlaybackSettings();
            Assert.IsTrue(session.IsSecureContextReady() && peer.IsSecureContextReady());
            // Prime the peer's sending format without advancing either stateful test encoder.
            peer.SendAudio(160, []);
        }

        static short[] Tone(int rate, int frequency) => Enumerable.Range(0, rate / 50)
            .Select(i => (short)(8000 * Math.Sin(Math.Tau * frequency * i / rate))).ToArray();

        static bool ContainsMix(short[] samples, int rate, int first, int second, int excluded)
        {
            if (samples.Length < rate / 50) return false;
            return Magnitude(first) > 1600 && Magnitude(second) > 1600 && Magnitude(excluded) < 800;

            double Magnitude(int frequency)
            {
                double cos = 0, sin = 0;
                for (var i = 0; i < samples.Length; i++)
                {
                    var phase = Math.Tau * frequency * i / rate;
                    cos += samples[i] * Math.Cos(phase);
                    sin += samples[i] * Math.Sin(phase);
                }
                return 2 * Math.Sqrt(cos * cos + sin * sin) / samples.Length;
            }
        }
    }

    [TestMethod]
    public async Task SavedDevicesSwitchAndRecoverDuringOneRtpSession()
    {
        var root = Path.Combine(Path.GetTempPath(), "wcp-device-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new ConfigurationStore(new ConfigurationLocation(root), new ApplicationOptionsValidator(new WindowsUserSecretProtector()));
            await settings.SaveAsync(new() { Devices = new() { CaptureDeviceId = "mic-a", PlaybackDeviceId = "speaker-a", PlaybackVolumePercent = 35 } });
            var configuration = new ApplicationConfigurationService(settings);
            await configuration.StartAsync(CancellationToken.None);
            using var services = new ServiceCollection().AddAudioConversion().AddLogging().BuildServiceProvider();
            var hardware = new Hardware();
            var factory = new WindowsSipMediaSessionFactory(services.GetRequiredService<ISipRtpPcmBridgeFactory>(), hardware,
                configuration, TimeProvider.System, NullLogger.Instance);
            var account = new SipAccountOptions { Connection = new() { BindAddress = "127.0.0.1" } };
            await using var owned = (ISipPcmMediaSession)factory.Create(account, configuration.Current.Options.Devices);
            var media = (VoIPMediaSession)owned.Session;
            var stableSource = media.Media.AudioSource;
            var stableSink = media.Media.AudioSink;
            using var peer = new VoIPMediaSession(format => format.Codec == AudioCodecsEnum.PCMU);
            var peerPackets = new ConcurrentQueue<RTPPacket>();
            peer.OnRtpPacketReceived += (_, kind, packet) => { if (kind == SDPMediaTypesEnum.audio) peerPackets.Enqueue(packet); };
            var observed = new PcmProbe();
            await using var subscription = owned.PcmSource.Subscribe(observed);

            Assert.AreEqual(SetDescriptionResultEnum.OK, peer.SetRemoteDescription(SdpType.offer, media.CreateOffer(IPAddress.Loopback)));
            Assert.AreEqual(SetDescriptionResultEnum.OK, media.SetRemoteDescription(SdpType.answer, peer.CreateAnswer(IPAddress.Loopback)));
            await peer.Start();
            await media.Start();
            owned.ApplyPlaybackSettings();
            await UntilAsync(() => hardware.Current("mic-a")?.Running == true && hardware.Current("speaker-a")?.Running == true);
            var originalCapture = hardware.Current("mic-a")!;
            var originalRender = hardware.Current("speaker-a")!;
            Assert.AreEqual(0.35F, originalRender.Volume);
            originalCapture.Send();
            peer.SendAudio(160, new AudioEncoder().EncodeAudio(Enumerable.Repeat((short)16000, 160).ToArray(), Pcmu));
            await UntilAsync(() => peerPackets.Count >= 1 && Volatile.Read(ref originalRender.Received) >= 1);
            var controls = owned.ConversationAudio!;
            Assert.IsTrue(controls.GetAudio().MicrophonePeakPercent > 0);
            Assert.IsTrue(controls.GetAudio().PlaybackPeakPercent > 0);
            controls.SetPlaybackVolume(62);
            Assert.AreEqual(0.62F, originalRender.Volume);

            var snapshot = await settings.LoadAsync();
            await settings.SaveAsync(snapshot.Options with { Devices = snapshot.Options.Devices with { CaptureDeviceId = "mic-b", PlaybackDeviceId = "speaker-b" } }, snapshot);
            await UntilAsync(() => originalCapture.Closed && originalRender.Closed);
            Assert.AreSame(stableSource, media.Media.AudioSource);
            Assert.AreSame(stableSink, media.Media.AudioSink);
            var nextRender = hardware.Current("speaker-b")!;
            var nextCapture = hardware.Current("mic-b")!;
            Assert.AreEqual(0.62F, nextRender.Volume);
            nextCapture.Send();
            peer.SendAudio(160, new AudioEncoder().EncodeAudio(new short[160], Pcmu));
            await UntilAsync(() => peerPackets.Count >= 2 && Volatile.Read(ref nextRender.Received) >= 1);

            hardware.MarkMissing("speaker-b");
            await UntilAsync(() => nextRender.Closed);
            var receivedBefore = Volatile.Read(ref observed.Received);
            peer.SendAudio(160, new AudioEncoder().EncodeAudio(new short[160], Pcmu));
            nextCapture.Send();
            await UntilAsync(() => Volatile.Read(ref observed.Received) > receivedBefore && peerPackets.Count >= 3);
            Assert.IsFalse(nextCapture.Closed);

            hardware.MarkAvailable("speaker-b");
            await UntilAsync(() => hardware.Current("speaker-b") is { Running: true } current && !ReferenceEquals(current, nextRender));
            var recoveredRender = hardware.Current("speaker-b")!;
            Assert.AreEqual(0.62F, recoveredRender.Volume);
            peer.SendAudio(160, new AudioEncoder().EncodeAudio(new short[160], Pcmu));
            await UntilAsync(() => Volatile.Read(ref recoveredRender.Received) >= 1);

            // A stopped WASAPI stream also needs a new device lease while Windows still lists it as active.
            nextCapture.Running = false;
            await UntilAsync(() => nextCapture.Closed && hardware.Current("mic-b")?.Running == true);
            hardware.Current("mic-b")!.Send();
            await UntilAsync(() => peerPackets.Count >= 4);
            var activeMicrophone = hardware.Current("mic-b")!;
            controls.SetMicrophoneMuted(true);
            Assert.IsTrue(activeMicrophone.Closed);
            Assert.IsTrue(controls.GetAudio().MicrophoneMuted);
            Assert.AreEqual(0, controls.GetAudio().MicrophonePeakPercent);
            await Task.Delay(TimeSpan.FromMilliseconds(1200));
            Assert.AreSame(activeMicrophone, hardware.Current("mic-b"));
            controls.SetMicrophoneMuted(false);
            await UntilAsync(() => hardware.Current("mic-b")?.Running == true);
            hardware.Current("mic-b")!.Send();
            await UntilAsync(() => peerPackets.Count >= 5);
            Assert.HasCount(1, peerPackets.Select(packet => packet.Header.SyncSource).Distinct().ToArray());
            Assert.IsFalse(media.IsClosed);

            await owned.DisposeAsync();
            Assert.IsTrue(hardware.Devices.All(device => device.Closed));
            Assert.IsNull(await subscription.Completion);
            await configuration.StopAsync(CancellationToken.None);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [TestMethod]
    public async Task ActiveConversationUsesSavedFallbackAndReturnsToPreferredDevice()
    {
        var hardware = new Hardware();
        var selection = new ConversationDeviceSelection("mic-a", "speaker-a")
        {
            CaptureHistory = [new("mic-b", "Mic B")],
            PlaybackHistory = [new("speaker-b", "Speaker B")]
        };
        await using var encoder = new PcmObservingAudioEncoder(new AudioEncoder());
        await using var audio = new RecoveringConversationAudio(hardware, () => selection, encoder, new(), false,
            TimeProvider.System, NullLogger.Instance);
        audio.SetAudioSourceFormat(Pcmu);
        audio.SetAudioSinkFormat(Pcmu);
        await audio.StartAudio();
        await audio.StartAudioSink();
        audio.RefreshDevices();
        hardware.MarkMissing("mic-a");
        hardware.MarkMissing("speaker-a");
        audio.RefreshDevices();
        Assert.IsTrue(hardware.Current("mic-a")!.Closed);
        Assert.IsTrue(hardware.Current("speaker-a")!.Closed);
        Assert.IsTrue(hardware.Current("mic-b")!.Running);
        Assert.IsTrue(hardware.Current("speaker-b")!.Running);

        hardware.MarkAvailable("mic-a");
        hardware.MarkAvailable("speaker-a");
        audio.RefreshDevices();
        Assert.IsTrue(hardware.Current("mic-b")!.Closed);
        Assert.IsTrue(hardware.Current("speaker-b")!.Closed);
        Assert.IsTrue(hardware.Current("mic-a")!.Running);
        Assert.IsTrue(hardware.Current("speaker-a")!.Running);
    }

    [TestMethod]
    public async Task FailedReplacementKeepsWorkingDevicesAndHeldMicrophoneStaysStopped()
    {
        var hardware = new Hardware();
        var selection = new ConversationDeviceSelection("mic-a", "speaker-a");
        await using var encoder = new PcmObservingAudioEncoder(new AudioEncoder());
        await using var audio = new RecoveringConversationAudio(hardware, () => selection, encoder, new(), false, TimeProvider.System, NullLogger.Instance);
        audio.SetAudioSourceFormat(Pcmu);
        audio.SetAudioSinkFormat(Pcmu);
        await audio.StartAudio();
        await audio.StartAudioSink();
        audio.RefreshDevices();
        var originalCapture = hardware.Current("mic-a")!;
        var originalRender = hardware.Current("speaker-a")!;

        selection = new("mic-b", "speaker-b");
        hardware.FailOpen = true;
        audio.RefreshDevices();
        Assert.IsTrue(originalCapture.Running);
        Assert.IsTrue(originalRender.Running);
        hardware.FailOpen = false;

        await audio.PauseAudio();
        audio.RefreshDevices();
        var heldCapture = hardware.Current("mic-b")!;
        Assert.IsTrue(originalCapture.Closed);
        Assert.IsTrue(originalRender.Closed);
        Assert.IsFalse(heldCapture.Running);
        await audio.ResumeAudio();
        Assert.IsTrue(heldCapture.Running);
        await audio.PauseAudio();
        audio.SetMicrophoneMuted(true);
        await audio.ResumeAudio();
        audio.RefreshDevices();
        Assert.AreSame(heldCapture, hardware.Current("mic-b"));
        Assert.IsTrue(heldCapture.Closed);
    }

    [TestMethod]
    public async Task SavedConversationVolumesApplyAndSurviveDeviceRecovery()
    {
        var hardware = new Hardware();
        var selection = new ConversationDeviceSelection("mic-a", "speaker-a");
        await using var encoder = new PcmObservingAudioEncoder(new AudioEncoder());
        await using var audio = new RecoveringConversationAudio(hardware, () => selection, encoder,
            new() { MicrophoneVolumePercent = 45, PlaybackVolumePercent = 75 }, false, TimeProvider.System, NullLogger.Instance);
        audio.SetAudioSourceFormat(Pcmu);
        audio.SetAudioSinkFormat(Pcmu);
        await audio.StartAudio();
        await audio.StartAudioSink();
        audio.RefreshDevices();
        Assert.AreEqual(0.45F, hardware.Current("mic-a")!.Volume);
        Assert.AreEqual(0.75F, hardware.Current("speaker-a")!.Volume);

        selection = selection with { MicrophoneVolumePercent = 25, PlaybackVolumePercent = 65 };
        audio.RefreshDevices();
        Assert.AreEqual(0.25F, hardware.Current("mic-a")!.Volume);
        Assert.AreEqual(0.65F, hardware.Current("speaker-a")!.Volume);

        audio.SetPlaybackVolume(35);
        audio.SetMicrophoneVolume(55);
        audio.RefreshDevices();
        Assert.AreEqual(55, audio.GetAudio().MicrophoneVolumePercent);
        Assert.AreEqual(0.55F, hardware.Current("mic-a")!.Volume);
        hardware.MarkMissing("mic-a");
        hardware.MarkMissing("speaker-a");
        audio.RefreshDevices();
        hardware.MarkAvailable("mic-a");
        hardware.MarkAvailable("speaker-a");
        audio.RefreshDevices();
        Assert.AreEqual(0.55F, hardware.Current("mic-a")!.Volume);
        Assert.AreEqual(0.35F, hardware.Current("speaker-a")!.Volume);
    }

    [TestMethod]
    public async Task ReceivedCodecCanDifferFromTheInitialPlaybackFormat()
    {
        var hardware = new Hardware();
        var selection = new ConversationDeviceSelection(null, "speaker-a");
        await using var encoder = new PcmObservingAudioEncoder(new AudioEncoder());
        await using var audio = new RecoveringConversationAudio(hardware, () => selection, encoder,
            new(), true, TimeProvider.System, NullLogger.Instance);
        audio.EnableNegotiatedAudio(Pcmu);
        audio.RefreshDevices();
        var initial = hardware.Current("speaker-a")!;
        var actualFormat = new AudioFormat(SDPWellKnownMediaFormatsEnum.G722);
        var payload = new AudioEncoder().EncodeAudio(Enumerable.Repeat((short)16000, 320).ToArray(), actualFormat);

        audio.GotEncodedMediaFrame(new(0, actualFormat, 20, payload));
        audio.RefreshDevices();
        audio.GotEncodedMediaFrame(new(0, actualFormat, 20, payload));

        var current = hardware.Current("speaker-a")!;
        Assert.IsTrue(initial.Closed);
        Assert.AreEqual(1, current.Received);
    }

    [TestMethod]
    public async Task ReceiveKeepsPlayingAndObservingRtpWhileTheReplacementIsOpening()
    {
        var hardware = new Hardware();
        var selection = new ConversationDeviceSelection(null, "speaker-a");
        await using var encoder = new PcmObservingAudioEncoder(new AudioEncoder());
        var probe = new PcmProbe();
        await using var subscription = encoder.Subscribe(probe);
        await using var audio = new RecoveringConversationAudio(hardware, () => selection, encoder,
            new(), true, TimeProvider.System, NullLogger.Instance);
        audio.SetAudioSinkFormat(Pcmu);
        await audio.StartAudioSink();
        audio.RefreshDevices();
        var initial = hardware.Current("speaker-a")!;

        var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        hardware.Opening = (id, format) =>
        {
            if (id != "speaker-b" || !format.Equals(Pcmu)) return;
            opening.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(8))) throw new TimeoutException();
        };
        selection = new(null, "speaker-b");
        var switching = Task.Run(audio.RefreshDevices);
        using var codec = new AudioEncoder();
        var pcmu = codec.EncodeAudio(new short[160], Pcmu);
        var g722 = new AudioFormat(SDPWellKnownMediaFormatsEnum.G722);
        var g722Payload = codec.EncodeAudio(new short[320], g722);
        Task? playbackReady;
        try
        {
            await opening.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Run(() =>
            {
                encoder.DeliverReceivedFrame(new(1, 1, 0, 8000), new(0, Pcmu, 20, pcmu), audio);
                encoder.DeliverReceivedFrame(new(1, 2, 160, 8000), new(0, g722, 20, g722Payload), audio);
            }).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.IsFalse(switching.IsCompleted);
            Assert.AreEqual(1, initial.Received);
            Assert.AreEqual(2, probe.Received);
            playbackReady = audio.ReadPlaybackBindingForRecording().WhenReady;
            Assert.IsNotNull(playbackReady);
            Assert.IsFalse(playbackReady.IsCompleted);
        }
        finally
        {
            release.Set();
            await switching;
        }

        audio.RefreshDevices();
        await playbackReady.WaitAsync(TimeSpan.FromSeconds(2));
        var binding = audio.ReadPlaybackBindingForRecording();
        Assert.IsNull(binding.WhenReady);
        Assert.AreEqual("speaker-b", binding.DeviceId);
        var current = hardware.Current("speaker-b")!;
        Assert.IsTrue(hardware.Devices.Single(device => device.Id == "speaker-b" && device.Format.Equals(Pcmu)).Closed);
        Assert.AreEqual(g722, current.Format);
        encoder.DeliverReceivedFrame(new(1, 3, 320, 8000), new(0, g722, 20, g722Payload), audio);
        Assert.AreEqual(1, current.Received);
        Assert.AreEqual(3, probe.Received);
    }

    [TestMethod]
    public async Task SipMediaCloseReleasesPlaybackWithoutInvalidatingTheRecording()
    {
        var hardware = new Hardware();
        var selection = new ConversationDeviceSelection(null, "speaker-a");
        await using var encoder = new PcmObservingAudioEncoder(new AudioEncoder());
        await using var audio = new RecoveringConversationAudio(hardware, () => selection, encoder,
            new(), false, TimeProvider.System, NullLogger.Instance);
        var session = new VoIPMediaSession(new MediaEndPoints { AudioSource = audio, AudioSink = audio });
        audio.SetAudioSinkFormat(Pcmu);
        await audio.StartAudioSink();
        audio.RefreshDevices();
        var binding = audio.ReadPlaybackBinding();
        var speaker = hardware.Current("speaker-a")!;

        session.Close("Call ended");
        await UntilAsync(() => speaker.Closed);

        Assert.IsFalse(binding.Changed.IsCancellationRequested);
        Assert.Throws<PcmRecordingException>(() => audio.ReadPlaybackBinding());
    }

    [TestMethod]
    public async Task NativeMutedPlaybackSwitchesBetweenTwoDevicesAndRecovers()
    {
        if (Environment.GetEnvironmentVariable("WCP_VERIFY_RECORDING_OUTPUT_DEVICE") != "1")
            Assert.Inconclusive("Native WASAPI output is opt-in.");

        using var enumerator = new MMDeviceEnumerator();
        using var devices = enumerator.EnumAudioEndpoints(DataFlow.Render, DeviceState.Active);
        var ids = new List<string>();
        foreach (var device in devices)
        {
            using (device) ids.Add(device.DeviceID);
        }
        if (ids.Count < 2) Assert.Inconclusive("Two active WASAPI render endpoints are required.");

        var hardware = new NativePlaybackProbe();
        await using var encoder = new PcmObservingAudioEncoder(new AudioEncoder());
        var selection = new ConversationDeviceSelection(null, ids[0]);
        await using var audio = new RecoveringConversationAudio(hardware, () => selection, encoder,
            new() { PlaybackVolumePercent = 0, MicrophoneMuted = true }, false, TimeProvider.System, NullLogger.Instance);
        audio.SetAudioSinkFormat(Pcmu);
        await audio.StartAudioSink();
        audio.RefreshDevices();
        var initial = audio.ReadPlaybackBinding();
        Assert.AreEqual(ids[0], initial.DeviceId);

        selection = selection with { PlaybackId = ids[1] };
        audio.RefreshDevices();
        var switched = audio.ReadPlaybackBinding();
        Assert.AreEqual(ids[1], switched.DeviceId);
        Assert.IsTrue(initial.Changed.IsCancellationRequested);
        audio.GotEncodedMediaFrame(new(0, Pcmu, 20, new AudioEncoder().EncodeAudio(new short[160], Pcmu)));

        hardware.Missing = ids[1];
        audio.RefreshDevices();
        Assert.IsTrue(switched.Changed.IsCancellationRequested);
        Assert.Throws<PcmRecordingException>(() => audio.ReadPlaybackBinding());
        hardware.Missing = null;
        audio.RefreshDevices();
        var recovered = audio.ReadPlaybackBinding();
        Assert.AreEqual(ids[1], recovered.DeviceId);
        await audio.DisposeAsync();
        Assert.IsTrue(recovered.Changed.IsCancellationRequested);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while (!condition()) await Task.Delay(15, timeout.Token);
    }

    private sealed class PcmProbe : IReceivedRtpPcmObserver
    {
        internal int Received;
        public bool TryObserve(ConversationAudioSide side, int sampleRate, int channels, ReadOnlySpan<short> samples) => true;
        public bool TryObserveReceived(RtpPcmPacketPosition packet, int sampleRate, int channels, ReadOnlySpan<short> samples)
        {
            Interlocked.Increment(ref Received);
            return true;
        }
    }

    private sealed class Hardware : IConversationAudioHardware
    {
        internal bool FailOpen;
        internal Action<string, AudioFormat>? Opening;
        internal readonly ConcurrentQueue<Device> Devices = new();
        private readonly ConcurrentDictionary<string, bool> _missing = new(StringComparer.Ordinal);
        internal Device? Current(string id) => Devices.LastOrDefault(device => device.Id == id);
        internal void MarkMissing(string id) => _missing[id] = true;
        internal void MarkAvailable(string id) => _missing.TryRemove(id, out _);
        public string? Resolve(string? preferred, ConversationAudioDirection direction) =>
            preferred is not null && !_missing.ContainsKey(preferred) ? preferred : null;
        public IConversationAudioDevice Open(string id, ConversationAudioDirection direction, PcmObservingAudioEncoder encoder, AudioFormat format)
        {
            Opening?.Invoke(id, format);
            if (FailOpen) throw new InvalidOperationException("Synthetic unavailable device");
            var device = new Device(id, encoder, format) { Running = direction == ConversationAudioDirection.Playback };
            Devices.Enqueue(device);
            return device;
        }
    }

    private sealed class NativePlaybackProbe : IConversationAudioHardware
    {
        private readonly ConversationAudioHardware _native = new();
        internal volatile string? Missing;
        public string? Resolve(string? preferred, ConversationAudioDirection direction) =>
            preferred == Missing ? null : _native.Resolve(preferred, direction);
        public IConversationAudioDevice Open(string id, ConversationAudioDirection direction, PcmObservingAudioEncoder encoder, AudioFormat format) =>
            _native.Open(id, direction, encoder, format);
    }

    private sealed class Device(string id, PcmObservingAudioEncoder encoder, AudioFormat format) : IConversationAudioDevice, IAudioSource, IAudioSink
    {
        private readonly ConversationPlaybackEncoder _playback = new(encoder);
        internal string Id => id;
        internal AudioFormat Format => format;
        internal volatile bool Running;
        internal volatile bool Closed;
        internal int Received;
        internal float Volume;
        internal Action<short[]>? ConferencePcm;
        bool IConversationAudioDevice.Running => Running;
        public IAudioSource Source => this;
        public IAudioSink Sink => this;
        public void SetVolume(float volume) => Volume = volume;
        public void Dispose() { Running = false; Closed = true; }
        internal void Send() => OnAudioSourceEncodedSample?.Invoke(160, encoder.EncodeAudio(Enumerable.Repeat((short)16000, 160).ToArray(), format));
        internal void Send(short[] samples) => OnAudioSourceEncodedSample?.Invoke(160, encoder.EncodeAudio(samples, format));
        public event EncodedSampleDelegate? OnAudioSourceEncodedSample;
        public event Action<EncodedAudioFrame>? OnAudioSourceEncodedFrameReady { add { } remove { } }
        public event RawAudioSampleDelegate? OnAudioSourceRawSample { add { } remove { } }
        public event SourceErrorDelegate? OnAudioSourceError { add { } remove { } }
        public event SourceErrorDelegate? OnAudioSinkError { add { } remove { } }
        public Task StartAudio() { Running = true; return Task.CompletedTask; }
        public Task ResumeAudio() => StartAudio();
        public Task PauseAudio() { Running = false; return Task.CompletedTask; }
        public Task CloseAudio() => PauseAudio();
        public Task StartAudioSink() => StartAudio();
        public Task ResumeAudioSink() => ResumeAudio();
        public Task PauseAudioSink() => PauseAudio();
        public Task CloseAudioSink() => PauseAudio();
        public bool IsAudioSourcePaused() => !Running;
        public bool HasEncodedAudioSubscribers() => OnAudioSourceEncodedSample is not null;
        public List<AudioFormat> GetAudioSourceFormats() => [format];
        public List<AudioFormat> GetAudioSinkFormats() => [format];
        public void RestrictFormats(Func<AudioFormat, bool> filter) { }
        public void SetAudioSourceFormat(AudioFormat audioFormat) { }
        public void SetAudioSinkFormat(AudioFormat audioFormat) { }
        public void ExternalAudioSourceRawSample(AudioSamplingRatesEnum samplingRate, uint durationMilliseconds, short[] sample) => throw new NotSupportedException();
        public void GotAudioRtp(IPEndPoint endpoint, uint ssrc, uint sequence, uint timestamp, int payloadId, bool marker, byte[] payload) => throw new NotSupportedException();
        public void GotEncodedMediaFrame(EncodedAudioFrame frame)
        {
            if (format.Equals(ConversationPlaybackEncoder.ConferenceFormat))
                ConferencePcm?.Invoke(_playback.DecodeAudio(frame.EncodedAudio, frame.AudioFormat));
            else encoder.DecodeAudio(frame.EncodedAudio, frame.AudioFormat);
            Interlocked.Increment(ref Received);
        }
    }
}
