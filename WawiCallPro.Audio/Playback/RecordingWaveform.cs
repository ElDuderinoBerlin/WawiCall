using System.Collections.Immutable;
using CSCore;

namespace WawiCallPro.Audio;

/// <summary>Metadata and levels distributed evenly over the duration of a verified recording.</summary>
public sealed record HistoryRecordingPreview(HistoryPlaybackMedia Media, ImmutableArray<int> Levels);

internal static class RecordingWaveform
{
    private const int MaximumPoints = 2048;

    internal static ImmutableArray<int> Read(ISampleSource source, CancellationToken token)
    {
        var format = source.WaveFormat;
        var channels = format.Channels;
        var frames = source.Length / channels;
        if (frames == 0) return [];

        var framesPerWindow = Math.Max(1, format.SampleRate / 50);
        var pointCount = (int)Math.Clamp((frames - 1) / framesPerWindow + 1, 1, MaximumPoints);
        var levels = new int[pointCount];
        var buffer = new float[framesPerWindow * channels];
        var position = 0L;
        for (var point = 0; point < levels.Length; point++)
        {
            var end = (point + 1L) * frames / pointCount;
            while (position < end)
            {
                token.ThrowIfCancellationRequested();
                var count = (int)Math.Min(end - position, framesPerWindow) * channels;
                var read = source.Read(buffer, 0, count);
                if (read == 0) return ImmutableArray.Create(levels);

                // Average sample energy across channels so opposite stereo phases cannot cancel.
                double energy = 0;
                foreach (var sample in buffer.AsSpan(0, read)) energy += sample * (double)sample;
                var decibels = 10 * Math.Log10(energy / read);
                var level = (int)Math.Round(Math.Clamp((decibels + 55) / 45, 0, 1) * 100);
                levels[point] = Math.Max(levels[point], level);
                position += read / channels;
            }
        }
        return ImmutableArray.Create(levels);
    }
}
