using CSCore;
using CSCore.Codecs.RAW;
using CSCore.Streams;
using DtmfTone = DtmfDetection.DtmfTone;

namespace WawiCallPro.Audio;

internal static class DtmfToneGenerator
{
    internal static IWaveSource CreateTone(char digit)
    {
        var tone = digit switch
        {
            '0' => DtmfTone.Zero, '1' => DtmfTone.One, '2' => DtmfTone.Two, '3' => DtmfTone.Three,
            '4' => DtmfTone.Four, '5' => DtmfTone.Five, '6' => DtmfTone.Six, '7' => DtmfTone.Seven,
            '8' => DtmfTone.Eight, '9' => DtmfTone.Nine, '*' => DtmfTone.Star, '#' => DtmfTone.Hash,
            'A' => DtmfTone.A, 'B' => DtmfTone.B, 'C' => DtmfTone.C, 'D' => DtmfTone.D,
            _ => throw new ArgumentOutOfRangeException(nameof(digit))
        };
        var format = new WaveFormat(8000, 16, 1);
        const int onMilliseconds = 200;
        const int offMilliseconds = 100;
        var soundingBytes = format.BytesPerSecond * onMilliseconds / 1000;
        var pcm = new byte[format.BytesPerSecond * (onMilliseconds + offMilliseconds) / 1000];

        // The original generator mixed two CSCore sine sources at half amplitude and appended silence.
        var low = new SineGenerator(tone.LowTone, 0.5, 0).ChangeSampleRate(format.SampleRate);
        var high = new SineGenerator(tone.HighTone, 0.5, 0).ChangeSampleRate(format.SampleRate);
        using var mixed = new SimpleMixer(low, high).ToWaveSource(16);
        for (var written = 0; written < soundingBytes;)
        {
            var read = mixed.Read(pcm, written, soundingBytes - written);
            if (read == 0) break;
            written += read;
        }
        return new RawDataReader(new MemoryStream(pcm, writable: false), format);
    }
}
