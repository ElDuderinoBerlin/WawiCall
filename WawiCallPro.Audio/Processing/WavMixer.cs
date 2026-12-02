using System.Buffers.Binary;
using CSCore;
using CSCore.Codecs.WAV;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.Audio;

// WAV path from WawiCallPro_old/TestCSCoreRecording/WavMixer and SimpleMixer.
// The recording worker supplies verified, time-aligned sources and owns publication.
internal static partial class WavMixer
{
    internal static long WriteMono(IWaveSource sent, IWaveSource received, Stream output, CancellationToken token)
    {
        using var sentSamples = sent.ToSampleSource();
        using var receivedSamples = received.ToSampleSource();
        using var mixer = new SimpleMixer(sentSamples, receivedSamples) { DisposeBaseSources = false };
        using var writer = new WaveWriter(output, sent.WaveFormat);
        var samples = new float[1024];
        var pcm = new byte[samples.Length * sizeof(short)];
        long clipped = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var count = mixer.Read(samples, 0, samples.Length);
            if (count == 0) return clipped;
            for (var i = 0; i < count; i++)
            {
                // Undo CSCore's PCM16-to-float scaling before saturating the sum.
                var sample = (int)(samples[i] * 32768f);
                if (sample is < short.MinValue or > short.MaxValue) clipped++;
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * sizeof(short)), (short)Math.Clamp(sample, short.MinValue, short.MaxValue));
            }
            writer.Write(pcm, 0, count * sizeof(short));
        }
    }
}
