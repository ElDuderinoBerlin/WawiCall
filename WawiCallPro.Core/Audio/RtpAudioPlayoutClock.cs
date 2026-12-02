namespace WawiCallPro.Core.Audio;

/// <summary>Maps one RTP clock to monotonic release times without altering the media timestamps.</summary>
internal sealed class RtpAudioPlayoutClock(TimeProvider clock, int rtpClockRate)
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
        var due = GetDueTime(timestamp, arrival, targetDelay);
        if (_lastDelivery is { } last)
        {
            // A stalled callback can catch up gradually without dumping the queue into the sink.
            var spacing = MediaSpacing(last.Timestamp, timestamp);
            var catchUpSpacing = IsContinuous(spacing) ? spacing / 2 : MinimumCatchUpSpacing;
            var earliest = last.Actual + (catchUpSpacing > MinimumCatchUpSpacing ? catchUpSpacing : MinimumCatchUpSpacing);
            if (due < earliest) due = earliest;
        }
        var delay = due - elapsed;
        return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
    }

    internal void Deliver(uint timestamp, long arrival, TimeSpan targetDelay, long now)
    {
        var elapsed = clock.GetElapsedTime(_origin!.Value, now);
        _lastDelivery = new(timestamp, GetDueTime(timestamp, arrival, targetDelay), elapsed);
    }

    private TimeSpan GetDueTime(uint timestamp, long arrivalTimestamp, TimeSpan targetDelay)
    {
        var arrival = clock.GetElapsedTime(_origin!.Value, arrivalTimestamp);
        if (_lastDelivery is not { } last) return arrival + DefaultDelay;

        var spacing = MediaSpacing(last.Timestamp, timestamp);
        var due = last.Due + spacing;
        if (!IsContinuous(spacing) || arrival - due > RebufferThreshold)
        {
            // Hold the offset steady within a run. Rebuffer after a discontinuity or underrun.
            due = arrival + targetDelay;
        }

        return due;
    }

    private static bool IsContinuous(TimeSpan spacing) => spacing > TimeSpan.Zero && spacing <= MaximumFrameSpacing;

    private TimeSpan MediaSpacing(uint previous, uint current) =>
        TimeSpan.FromSeconds((double)unchecked((int)(current - previous)) / rtpClockRate);

    private sealed record Delivery(uint Timestamp, TimeSpan Due, TimeSpan Actual);
}
