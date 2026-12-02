using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.Core.Audio;

/// <summary>Maps one RTP clock to monotonic release times without altering the media timestamps.</summary>
internal sealed class RtpAudioPlayoutClock(TimeProvider clock, int rtpClockRate, TimeSpan? initialDelay)
{
    private static readonly TimeSpan DefaultDelay = TimeSpan.FromMilliseconds(60);
    private static readonly TimeSpan MaximumFrameSpacing = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan RebufferThreshold = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan MinimumCatchUpSpacing = TimeSpan.FromMilliseconds(1);
    private long? _origin;
    private TimeSpan _previousArrival;
    private uint _previousTimestamp;
    private double _jitterMilliseconds;
    private Delivery? _lastDelivery;

    internal TimeSpan ObserveArrival(uint timestamp, long arrival)
    {
        if (_origin is { } origin)
        {
            var elapsed = clock.GetElapsedTime(origin, arrival);
            var mediaSpacing = MediaSpacing(_previousTimestamp, timestamp);
            if (elapsed < _previousArrival) return RebufferDelay;
            if (elapsed - _previousArrival <= MaximumFrameSpacing && mediaSpacing.Duration() <= MaximumFrameSpacing)
            {
                // RFC 3550 section 6.4.1 smoothing, applied to unique accepted audio packets.
                var variation = Math.Abs((elapsed - _previousArrival - mediaSpacing).TotalMilliseconds);
                _jitterMilliseconds += (variation - _jitterMilliseconds) / 16;
            }
            _previousArrival = elapsed;
        }
        else
        {
            _origin = arrival;
        }
        _previousTimestamp = timestamp;
        return RebufferDelay;
    }

    private TimeSpan RebufferDelay => TimeSpan.FromMilliseconds(Math.Clamp(40 + 4 * _jitterMilliseconds, 40, 120));

    internal TimeSpan GetRemaining(uint timestamp, long arrival, TimeSpan targetDelay, long now)
    {
        var elapsed = clock.GetElapsedTime(_origin!.Value, now);
        var arrivalElapsed = clock.GetElapsedTime(_origin.Value, arrival);
        var schedule = Plan(timestamp, arrivalElapsed, targetDelay);
        var delay = schedule.Effective - elapsed;
        return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
    }

    internal RtpAudioPlayoutSchedule Deliver(uint timestamp, long arrival, TimeSpan targetDelay, long now)
    {
        var arrivalElapsed = clock.GetElapsedTime(_origin!.Value, arrival);
        var schedule = Plan(timestamp, arrivalElapsed, targetDelay);
        _lastDelivery = new(timestamp, schedule.Nominal, schedule.Effective, clock.GetElapsedTime(_origin.Value, now));
        return new(schedule.Nominal - arrivalElapsed, schedule.Effective - arrivalElapsed, schedule.Phase);
    }

    private (TimeSpan Nominal, TimeSpan Effective, RtpAudioPlayoutPhase Phase) Plan(uint timestamp, TimeSpan arrival, TimeSpan targetDelay)
    {
        var (nominal, phase) = GetDueTime(timestamp, arrival, targetDelay);
        var due = nominal;
        if (_lastDelivery is { } last)
        {
            // Advance catch-up from the planned deadline so repeated timer lateness cannot accumulate.
            var spacing = MediaSpacing(last.Timestamp, timestamp);
            var catchUpSpacing = IsContinuous(spacing) ? spacing / 2 : MinimumCatchUpSpacing;
            var nextCatchUp = last.Effective + catchUpSpacing;
            if (due < nextCatchUp) due = nextCatchUp;

            // Even far behind the timeline, keep a short gap instead of flushing every overdue frame at once.
            var minimumGap = last.Actual + MinimumCatchUpSpacing;
            if (due < minimumGap) due = minimumGap;
        }
        return (nominal, due, phase);
    }

    private (TimeSpan Due, RtpAudioPlayoutPhase Phase) GetDueTime(uint timestamp, TimeSpan arrival, TimeSpan targetDelay)
    {
        if (_lastDelivery is not { } last) return (arrival + (initialDelay ?? DefaultDelay), RtpAudioPlayoutPhase.Start);

        var spacing = MediaSpacing(last.Timestamp, timestamp);
        var due = last.Due + spacing;
        if (!IsContinuous(spacing) || arrival - due > RebufferThreshold)
        {
            // Hold the offset steady within a run. Rebuffer after a discontinuity or underrun.
            return (arrival + targetDelay, RtpAudioPlayoutPhase.Rebuffer);
        }

        return (due, RtpAudioPlayoutPhase.Steady);
    }

    private static bool IsContinuous(TimeSpan spacing) => spacing > TimeSpan.Zero && spacing <= MaximumFrameSpacing;

    private TimeSpan MediaSpacing(uint previous, uint current) =>
        TimeSpan.FromSeconds((double)unchecked((int)(current - previous)) / rtpClockRate);

    private sealed record Delivery(uint Timestamp, TimeSpan Due, TimeSpan Effective, TimeSpan Actual);
}
