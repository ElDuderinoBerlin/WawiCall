using CSCore;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Utilities.Persistence;

namespace WawiCallPro.Audio;

internal static partial class WavMixer
{
    // The legacy WavMixer opens each input, mixes from time zero, and renders through CSCore.
    // Normalize before mixing, then reuse the checked Media Foundation encoders for compressed targets.
    internal static async Task MixFilesAsync(IReadOnlyList<string> sources, string destination,
        IRecordingFormatConverters encoders, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var paths = sources.Select(Path.GetFullPath).ToArray();
        var target = Path.GetFullPath(destination);
        if (paths.Length < 2)
            throw new AudioFileConversionException("Mindestens zwei Audiodateien auswählen.");
        if (paths.Any(path => Path.GetExtension(path).ToLowerInvariant() is not (".wav" or ".mp3" or ".wma")))
            throw new AudioFileConversionException("WAV-, MP3- oder WMA-Dateien als Quellen auswählen.");
        if (paths.Contains(target, StringComparer.OrdinalIgnoreCase) || File.Exists(target) || Directory.Exists(target))
            throw new AudioFileConversionException("Eine neue Zieldatei wählen. Vorhandene Dateien bleiben erhalten.");

        var format = Path.GetExtension(target).ToLowerInvariant() switch
        {
            ".wav" => RecordingArtifactFormat.Wave,
            ".mp3" => RecordingArtifactFormat.Mp3,
            ".wma" => RecordingArtifactFormat.Wma,
            _ => throw new AudioFileConversionException("Als Zielformat WAV, MP3 oder WMA wählen.")
        };
        var converter = format == RecordingArtifactFormat.Wave ? null : encoders.GetConverter(format);
        const int defaultRate = 44100;
        const int defaultChannels = 2;
        Mp3EncodingFormat? encoding = null;
        if (converter is not null)
        {
            var available = await converter.GetSupportedFormatsAsync(token).ConfigureAwait(false);
            encoding = available.OrderByDescending(item => item.Channels)
                .ThenBy(item => Math.Abs(item.SampleRate - defaultRate))
                .ThenBy(item => Math.Abs(item.BitRate - 192000))
                .FirstOrDefault() ?? throw new AudioFileConversionException("Für dieses Zielformat ist kein Windows-Encoder verfügbar.");
        }

        var wave = converter is null ? target
            : Path.Combine(Path.GetDirectoryName(target)!, $".wawi-mix-{Guid.NewGuid():N}.wav");
        await Task.Run(() => RenderFiles(paths, wave, encoding?.SampleRate ?? defaultRate,
            encoding?.Channels ?? defaultChannels, token), token).ConfigureAwait(false);
        if (converter is null) return;
        try { await converter.ConvertAsync(new(wave, target, encoding!), token).ConfigureAwait(false); }
        finally { File.Delete(wave); }
    }

    private static void RenderFiles(string[] paths, string destination, int sampleRate, int channels, CancellationToken token)
    {
        var inputs = new List<Input>();
        try
        {
            foreach (var path in paths)
            {
                token.ThrowIfCancellationRequested();
                inputs.Add(Input.Open(path, sampleRate, channels, token));
            }
            using var mixer = new SimpleMixer(inputs.Select(input => input.Samples).ToArray()) { DisposeBaseSources = false };
            using var pcm = new ClippedSamples(mixer) { DisposeBaseSource = false }.ToWaveSource(16);
            AudioFileConversion.WriteWave(pcm, destination, alaw: false, progress: null, token);
        }
        finally
        {
            foreach (var input in inputs) input.Dispose();
        }
    }

    private sealed class Input(Stream file, ISampleSource samples) : IDisposable
    {
        internal ISampleSource Samples => samples;

        internal static Input Open(string path, int sampleRate, int channels, CancellationToken token)
        {
            var file = File.OpenRead(path);
            IAudioSource? owned = null;
            try
            {
                var wave = AudioFileConversion.Open(file, path, token);
                owned = wave;
                if (wave.WaveFormat.Channels is not (1 or 2))
                    throw new AudioFileConversionException("Die Quelldateien müssen Mono- oder Stereo-Audio enthalten.");
                var samples = wave.ToSampleSource();
                owned = samples;
                samples = channels == 1 ? samples.ToMono() : samples.ToStereo();
                owned = samples;
                samples = samples.ChangeSampleRate(sampleRate);
                return new Input(file, samples);
            }
            catch
            {
                try { owned?.Dispose(); }
                finally { file.Dispose(); }
                throw;
            }
        }

        public void Dispose()
        {
            try { samples.Dispose(); }
            finally { file.Dispose(); }
        }
    }

    private sealed class ClippedSamples(ISampleSource source) : SampleAggregatorBase(source)
    {
        public override int Read(float[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            for (var index = offset; index < offset + read; index++)
                buffer[index] = Math.Clamp(buffer[index], -1F, 1F);
            return read;
        }
    }
}
