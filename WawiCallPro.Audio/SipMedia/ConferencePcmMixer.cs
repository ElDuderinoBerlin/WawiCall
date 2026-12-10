namespace WawiCallPro.Audio;

/// <summary>Three independently buffered inputs and a mix-minus output for each listener.</summary>
internal sealed class ConferencePcmMixer
{
    internal const int SampleRate = 16000;
    internal const int FrameMilliseconds = 20;
    internal const int FrameSamples = SampleRate * FrameMilliseconds / 1000;

    private readonly Input[] _inputs = [new(), new(), new()];
    private readonly short[][] _frames = [new short[FrameSamples], new short[FrameSamples], new short[FrameSamples]];

    internal void Write(int participant, int rate, int channels, ReadOnlySpan<short> samples) =>
        _inputs[participant].Write(rate, channels, samples);

    internal void Read(Span<short> local, Span<short> first, Span<short> second, bool microphoneEnabled = true)
    {
        for (var input = 0; input < _inputs.Length; input++) _inputs[input].Read(_frames[input]);
        if (!microphoneEnabled) _frames[0].AsSpan().Clear();
        for (var i = 0; i < FrameSamples; i++)
        {
            var microphone = _frames[0][i];
            var caller = _frames[1][i];
            var other = _frames[2][i];
            // A fixed half-gain leaves headroom even if both contributing signals peak together.
            local[i] = (short)((caller + other) / 2);
            first[i] = (short)((microphone + other) / 2);
            second[i] = (short)((microphone + caller) / 2);
        }
    }

    private sealed class Input
    {
        // The network inputs are already paced by their RTP buffers. Bound the extra queue
        // and drop the oldest samples if clocks drift or the playout worker is delayed.
        private readonly short[] _samples = new short[3 * FrameSamples];
        private readonly Lock _gate = new();
        private int _read;
        private int _count;
        private short? _lastNarrowbandSample;

        internal void Write(int rate, int channels, ReadOnlySpan<short> samples)
        {
            if (rate is not (8000 or SampleRate) || channels is not (1 or 2) || samples.Length % channels != 0) return;
            lock (_gate)
            {
                for (var offset = 0; offset < samples.Length; offset += channels)
                {
                    var mono = channels == 1 ? samples[offset] : (short)((samples[offset] + samples[offset + 1]) / 2);
                    if (rate == 8000)
                    {
                        Append(_lastNarrowbandSample is { } previous ? (short)((previous + mono) / 2) : mono);
                        _lastNarrowbandSample = mono;
                    }
                    else _lastNarrowbandSample = null;
                    Append(mono);
                }
            }
        }

        private void Append(short sample)
        {
            var write = (_read + _count) % _samples.Length;
            _samples[write] = sample;
            if (_count == _samples.Length) _read = (_read + 1) % _samples.Length;
            else _count++;
        }

        internal void Read(Span<short> output)
        {
            lock (_gate)
            {
                var count = Math.Min(output.Length, _count);
                var head = Math.Min(count, _samples.Length - _read);
                _samples.AsSpan(_read, head).CopyTo(output);
                _samples.AsSpan(0, count - head).CopyTo(output[head..]);
                output[count..].Clear();
                _count -= count;
                _read = (_read + count) % _samples.Length;
                if (count < output.Length) _lastNarrowbandSample = null;
            }
        }
    }
}
