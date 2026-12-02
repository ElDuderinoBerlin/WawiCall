using Microsoft.Extensions.DependencyInjection;
using SIPSorcery.Media;
using SIPSorceryMedia.Abstractions;
using WawiCallPro.Audio;
using WawiCallPro.ConsoleApp;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.Console.Tests;

public sealed partial class ReceivedRtpPcmTests
{
    [TestMethod]
    [DataRow(SDPWellKnownMediaFormatsEnum.PCMA)]
    [DataRow(SDPWellKnownMediaFormatsEnum.PCMU)]
    [DataRow(SDPWellKnownMediaFormatsEnum.G722)]
    public async Task ReorderedBurstReachesCscoreAtRtpIntervalsWithItsOriginalMetadata(SDPWellKnownMediaFormatsEnum codec)
    {
        var clock = new DeadlineClock();
        await using var fixture = new Fixture(codec, CreateFactory(clock), pacePlayback: true);
        var observer = new Observer();
        await using var subscription = fixture.Tap.Subscribe(observer);
        var encoder = new AudioEncoder();
        var baseline = new AudioEncoder();
        var samplesPerPacket = fixture.Format.ClockRate / 50;
        var payloads = Enumerable.Range(0, 3)
            .Select(index => encoder.EncodeAudio(Samples(samplesPerPacket, index), fixture.Format)).ToArray();
        var expected = payloads.SelectMany(payload => baseline.DecodeAudio(payload, fixture.Format)).ToArray();
        var positions = Enumerable.Range(0, 3)
            .Select(index => new RtpPcmPacketPosition(17, unchecked((ushort)(ushort.MaxValue + index)),
                unchecked(uint.MaxValue - 159 + (uint)(index * 160)), 8000)).ToArray();
        foreach (var index in new[] { 0, 2, 2, 1 }) fixture.Dispatch(positions[index], payloads[index]);

        clock.Advance(TimeSpan.FromMilliseconds(59));
        Assert.AreEqual(0, fixture.Decoder.Decodes);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.AreEqual(1, fixture.Decoder.Decodes);
        clock.Advance(TimeSpan.FromMilliseconds(19));
        Assert.AreEqual(1, fixture.Decoder.Decodes);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.AreEqual(2, fixture.Decoder.Decodes);
        clock.Advance(TimeSpan.FromMilliseconds(20));
        Assert.AreEqual(3, fixture.Decoder.Decodes);

        CollectionAssert.AreEqual(positions, observer.Frames.Select(frame => frame.Position).ToArray());
        Assert.IsTrue(observer.Frames.All(frame => frame.Rate == fixture.Format.ClockRate));
        CollectionAssert.AreEqual(expected, fixture.ReadPlayback(expected.Length));
        Assert.IsFalse(subscription.Completion.IsCompleted);
    }

    [TestMethod]
    public async Task StalledTimerDoesNotDumpTheQueueIntoCscoreAndCloseStillDrains()
    {
        var clock = new DeadlineClock();
        await using var fixture = new Fixture(SDPWellKnownMediaFormatsEnum.PCMA, CreateFactory(clock), pacePlayback: true);
        var observer = new Observer();
        await using var subscription = fixture.Tap.Subscribe(observer);
        var payload = new AudioEncoder().EncodeAudio(Samples(160, 0), fixture.Format);
        for (ushort index = 0; index < 3; index++)
            fixture.Dispatch(new(17, index, (uint)(index * 160), 8000), payload);

        clock.Advance(TimeSpan.FromMilliseconds(150));
        Assert.AreEqual(1, fixture.Decoder.Decodes);
        clock.Advance(TimeSpan.FromMilliseconds(9));
        Assert.AreEqual(1, fixture.Decoder.Decodes);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.AreEqual(2, fixture.Decoder.Decodes);

        await fixture.Bridge.DisposeAsync();
        Assert.AreEqual(3, fixture.Decoder.Decodes);
        Assert.IsTrue(clock.TimerDisposed);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.AreEqual(3, fixture.Decoder.Decodes);
    }

    [TestMethod]
    public async Task LiveRecordingStartsAfterSubscriptionAndUsesArrivalInsteadOfPlayoutTime()
    {
        var clock = new DeadlineClock();
        await using var fixture = new Fixture(SDPWellKnownMediaFormatsEnum.PCMA, CreateFactory(clock), pacePlayback: true);
        var samples = Samples(160, 0);
        var payload = new AudioEncoder().EncodeAudio(samples, fixture.Format);
        fixture.Dispatch(new(17, 10, 1000, 8000), payload);
        clock.Advance(TimeSpan.FromMilliseconds(5));
        await using var recording = new LiveRecordingPreparation(fixture.Tap, clock);
        recording.TryObserveSent(new(18, 2000, 8000, 160), 8000, 1, samples);
        clock.Advance(TimeSpan.FromMilliseconds(15));
        fixture.Dispatch(new(17, 11, 1160, 8000), payload);

        clock.Advance(TimeSpan.FromMilliseconds(40));
        Assert.IsFalse(recording.Ready.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(20));
        Assert.IsTrue(recording.Ready.IsCompletedSuccessfully);
        var request = recording.CreateRequest(new(Guid.NewGuid(), Guid.NewGuid(), "unused.wav"));
        Assert.AreEqual((ushort)11, request.Received.SequenceNumber);
        Assert.AreEqual(1160u, request.Received.Timestamp);
        Assert.AreEqual(TimeSpan.FromMilliseconds(15), request.Received.RecordingOffset);
    }

    [TestMethod]
    public async Task RecordingStopKeepsQueuedRtpWithoutIncludingPacketsThatArrivedAfterStop()
    {
        var clock = new DeadlineClock();
        await using var fixture = new Fixture(SDPWellKnownMediaFormatsEnum.PCMA, CreateFactory(clock), pacePlayback: true);
        using var files = new RecordedFiles();
        using var host = ConsoleCompositionRoot.Build(loadPlugins: false);
        await using var preparation = new LiveRecordingPreparation(fixture.Tap, clock);
        var encoder = new AudioEncoder();
        var samples = Samples(160, 0);
        var payload = encoder.EncodeAudio(samples, fixture.Format);
        var decoded = encoder.DecodeAudio(payload, fixture.Format);
        preparation.TryObserveSent(new(18, 2000, 8000, 160), 8000, 1, samples);
        fixture.Dispatch(new(17, 10, 1000, 8000), payload);
        clock.Advance(TimeSpan.FromMilliseconds(20));
        fixture.Dispatch(new(17, 12, 1320, 8000), payload);
        clock.Advance(TimeSpan.FromMilliseconds(40));
        await preparation.Ready;
        var request = files.Request(8000);
        var duplex = host.Services.GetRequiredService<IDuplexPcmRecordingFactory>();
        var recording = await duplex.StartAsync(preparation, preparation.CreateRequest(request));
        await using var live = new LivePcmRecording(preparation, recording, request, new CancellationTokenSource());

        clock.Advance(TimeSpan.FromMilliseconds(10));
        var stop = live.StopAsync();
        Assert.IsFalse(stop.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        fixture.Dispatch(new(17, 11, 1160, 8000), payload);
        clock.Advance(TimeSpan.FromMilliseconds(9));
        Assert.AreEqual(2, fixture.Decoder.Decodes);
        Assert.IsFalse(stop.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(20));

        var result = await stop.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(TimeSpan.FromMilliseconds(70), result.Wave.Duration);
        var right = files.Read(8000, 560).Where((_, index) => index % 2 == 1).ToArray();
        CollectionAssert.AreEqual(decoded, right[..160]);
        Assert.IsTrue(right[160..320].All(sample => sample == 0));
        CollectionAssert.AreEqual(decoded, right[320..480]);
    }

    [TestMethod]
    public async Task RecordingStopDoesNotPublishWhenQueuedPacketsCannotPlayBeforeItsDeadline()
    {
        var clock = new DeadlineClock();
        await using var fixture = new Fixture(SDPWellKnownMediaFormatsEnum.PCMA, CreateFactory(clock), pacePlayback: true);
        using var files = new RecordedFiles();
        using var host = ConsoleCompositionRoot.Build(loadPlugins: false);
        await using var preparation = new LiveRecordingPreparation(fixture.Tap, clock);
        var samples = Samples(160, 0);
        var payload = new AudioEncoder().EncodeAudio(samples, fixture.Format);
        preparation.TryObserveSent(new(18, 2000, 8000, 160), 8000, 1, samples);
        for (ushort index = 0; index < 3; index++)
            fixture.Dispatch(new(17, index, (uint)(1000 + index * 160), 8000), payload);
        clock.Advance(TimeSpan.FromMilliseconds(60));
        await preparation.Ready;
        var request = files.Request(8000);
        var duplex = host.Services.GetRequiredService<IDuplexPcmRecordingFactory>();
        var recording = await duplex.StartAsync(preparation, preparation.CreateRequest(request));
        var live = new LivePcmRecording(preparation, recording, request, new CancellationTokenSource());

        var stop = live.StopAsync();
        Assert.IsFalse(stop.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(500));

        var failure = await Assert.ThrowsExactlyAsync<PcmRecordingException>(() => stop.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(PcmRecordingFailure.TimelineConflict, failure.Failure);
        await Assert.ThrowsExactlyAsync<PcmRecordingException>(() => live.DisposeAsync().AsTask());
        Assert.IsFalse(File.Exists(files.Output));
    }
}
