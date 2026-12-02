using Microsoft.Extensions.Logging.Abstractions;
using SIPSorcery.Media;
using SIPSorceryMedia.Abstractions;
using WawiCallPro.Audio;
using WawiCallPro.Core.Audio;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.Console.Tests;

public sealed partial class ReceivedRtpPcmTests
{
    [TestMethod]
    [DataRow(40)]
    [DataRow(60)]
    public async Task PlaybackTraceCorrelatesArrivalDeadlineAndCodecEntryAndReportsPacketGaps(int initialMilliseconds)
    {
        var clock = new DeadlineClock();
        var trace = new ReceiveTrace();
        var initial = TimeSpan.FromMilliseconds(initialMilliseconds);
        var factory = new SipRtpPcmBridgeFactory(new RtpAudioPacketBufferFactory(clock), clock,
            NullLogger<SipRtpPcmBridgeFactory>.Instance)
        {
            InitialPlayoutDelay = initial,
            ReceiveDiagnostics = trace
        };
        await using var fixture = new Fixture(SDPWellKnownMediaFormatsEnum.PCMA, factory, pacePlayback: true);
        fixture.Decoder.BeforeDecode = () => clock.AdvanceWithoutTimer(TimeSpan.FromMilliseconds(2));
        var payload = new AudioEncoder().EncodeAudio(Samples(160, 0), fixture.Format);
        fixture.Dispatch(new(17, 10, 1000, 8000), payload);
        clock.Advance(TimeSpan.FromMilliseconds(10));
        fixture.Dispatch(new(17, 12, 1320, 8000), payload);
        fixture.Dispatch(new(17, 12, 1320, 8000), payload);

        clock.Advance(TimeSpan.FromMilliseconds(initialMilliseconds - 5));
        var firstHandoff = trace.Handoffs.Single();
        Assert.AreEqual(0L, firstHandoff.ArrivalTimestamp);
        Assert.AreEqual(new RtpAudioPlayoutSchedule(initial, initial, RtpAudioPlayoutPhase.Start), firstHandoff.Schedule);
        Assert.AreEqual(initial + TimeSpan.FromMilliseconds(5), TimeSpan.FromTicks(firstHandoff.DecoderTimestamp));
        Assert.AreEqual(initial + TimeSpan.FromMilliseconds(7), TimeSpan.FromTicks(clock.GetTimestamp()));

        clock.Advance(TimeSpan.FromMilliseconds(33));
        fixture.Dispatch(new(17, 11, 1160, 8000), payload);
        fixture.Dispatch(new(17, 13, 1480, 8000), payload);
        Assert.HasCount(2, trace.Handoffs);
        var secondHandoff = trace.Handoffs[1];
        Assert.AreEqual(TimeSpan.FromMilliseconds(10).Ticks, secondHandoff.ArrivalTimestamp);
        Assert.AreEqual(new RtpAudioPlayoutSchedule(initial + TimeSpan.FromMilliseconds(30),
            initial + TimeSpan.FromMilliseconds(30), RtpAudioPlayoutPhase.Steady), secondHandoff.Schedule);
        Assert.AreEqual(initial + TimeSpan.FromMilliseconds(40), TimeSpan.FromTicks(secondHandoff.DecoderTimestamp));

        await fixture.Bridge.DisposeAsync();
        CollectionAssert.AreEqual(new[] { RtpAudioEnqueueResult.Accepted, RtpAudioEnqueueResult.Accepted,
            RtpAudioEnqueueResult.Duplicate, RtpAudioEnqueueResult.Late, RtpAudioEnqueueResult.Accepted },
            trace.Arrivals.Select(row => row.Result!.Value).ToArray());
        Assert.HasCount(3, trace.Handoffs);
        Assert.IsNull(trace.Handoffs[2].Schedule);
        Assert.AreEqual(new RtpAudioReceiveSummary(1, 1, 1, 0, 0, null), trace.Summary);
    }

    [TestMethod]
    [DataRow(40, RtpAudioEnqueueResult.Late, 1L)]
    [DataRow(60, RtpAudioEnqueueResult.Accepted, 0L)]
    public async Task EarlierPlayoutCanTurnAReorderedPacketIntoALatePacket(int initialMilliseconds,
        RtpAudioEnqueueResult expected, long missing)
    {
        var clock = new DeadlineClock();
        var trace = new ReceiveTrace();
        var factory = new SipRtpPcmBridgeFactory(new RtpAudioPacketBufferFactory(clock), clock,
            NullLogger<SipRtpPcmBridgeFactory>.Instance)
        {
            InitialPlayoutDelay = TimeSpan.FromMilliseconds(initialMilliseconds),
            ReceiveDiagnostics = trace
        };
        await using var fixture = new Fixture(SDPWellKnownMediaFormatsEnum.PCMA, factory, pacePlayback: true);
        var payload = new AudioEncoder().EncodeAudio(Samples(160, 0), fixture.Format);
        fixture.Dispatch(new(17, 10, 1000, 8000), payload);
        clock.Advance(TimeSpan.FromMilliseconds(35));
        fixture.Dispatch(new(17, 12, 1320, 8000), payload);
        clock.Advance(TimeSpan.FromMilliseconds(initialMilliseconds - 35));
        clock.Advance(TimeSpan.FromMilliseconds(85 - initialMilliseconds));
        fixture.Dispatch(new(17, 11, 1160, 8000), payload);

        Assert.AreEqual(expected, trace.Arrivals.Last().Result);
        await fixture.Bridge.DisposeAsync();
        Assert.AreEqual(missing, trace.Summary!.Value.MissingSequences);
    }

    private sealed class ReceiveTrace : IRtpAudioReceiveDiagnostics
    {
        internal List<RtpAudioArrival> Arrivals { get; } = [];
        internal List<RtpAudioDecoderHandoff> Handoffs { get; } = [];
        internal RtpAudioReceiveSummary? Summary { get; private set; }
        public void OnArrival(RtpAudioArrival arrival) => Arrivals.Add(arrival);
        public void OnDecoderHandoff(RtpAudioDecoderHandoff handoff) => Handoffs.Add(handoff);
        public void OnCompleted(RtpAudioReceiveSummary summary) => Summary = summary;
    }
}
