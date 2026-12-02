using System.Drawing.Imaging;
using CSCore;
using CSCore.Codecs.WAV;
using DevExpress.XtraBars;
using DevExpress.XtraBars.Ribbon;
using DevExpress.Utils;
using DevExpress.XtraEditors;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Audio;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Utilities.Persistence;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task AudioMixCombinesThreeFormatsAndDecodesAllThreeDestinations() => WithWorkspace(async (workspace, services, _) =>
    {
        var audio = services.GetRequiredService<IAudioFileConversion>();
        var encoders = services.GetRequiredService<IRecordingFormatConverters>();
        var folder = workspace.Paths.RootDirectory;
        Directory.CreateDirectory(folder);
        var wave = Path.Combine(folder, "first.wav");
        WriteMixTone(wave, 8000, 1, 400, 1.0);
        var mp3 = await EncodeAsync(RecordingArtifactFormat.Mp3, 16000, 1, 600, 1.0);
        var wma = await EncodeAsync(RecordingArtifactFormat.Wma, 44100, 2, 900, 1.8);
        string[] sources = [wave, mp3, wma];
        var originals = await Task.WhenAll(sources.Select(path => File.ReadAllBytesAsync(path)));

        foreach (var extension in new[] { "wav", "mp3", "wma" })
        {
            var destination = Path.Combine(folder, $"mix.{extension}");
            await audio.MixAsync(sources, destination, default);
            using var input = File.OpenRead(destination);
            using var decoded = AudioFileConversion.Open(input, destination, default).ToSampleSource();
            var rate = decoded.WaveFormat.SampleRate;
            var channels = decoded.WaveFormat.Channels;
            var buffer = new float[rate * channels * 3];
            var length = 0;
            while (length < buffer.Length)
            {
                var read = decoded.Read(buffer, length, buffer.Length - length);
                if (read == 0) break;
                length += read;
            }
            var frames = length / channels;
            var duration = frames / (double)rate;
            Assert.IsTrue(duration is > 1.65 and < 2.1, $"{extension}: {duration:F3} s ({frames} frames at {rate} Hz)");
            foreach (var frequency in new[] { 400, 600, 900 })
                Assert.IsGreaterThan(0.04, Amplitude(frequency, 0.25, 0.75), $"{extension}: {frequency} Hz");
            Assert.IsGreaterThan(0.04, Amplitude(900, 1.25, 1.55), $"{extension}: tail of longest source");
            Assert.IsLessThan(0.015, Amplitude(400, 1.25, 1.55), $"{extension}: the shorter source must have ended");

            double Amplitude(int frequency, double start, double finish)
            {
                var from = (int)(rate * start);
                var to = (int)(rate * finish);
                double sin = 0, cos = 0;
                for (var frame = from; frame < to; frame++)
                {
                    var phase = Math.Tau * frequency * frame / rate;
                    sin += buffer[frame * channels] * Math.Sin(phase);
                    cos += buffer[frame * channels] * Math.Cos(phase);
                }
                return 2 * Math.Sqrt(sin * sin + cos * cos) / (to - from);
            }
        }

        for (var index = 0; index < sources.Length; index++)
            CollectionAssert.AreEqual(originals[index], await File.ReadAllBytesAsync(sources[index]));
        await Assert.ThrowsExactlyAsync<AudioFileConversionException>(() => audio.MixAsync(sources, wave, default));
        var cancelled = Path.Combine(folder, "cancelled.wma");
        await Assert.ThrowsAsync<OperationCanceledException>(() => audio.MixAsync(sources, cancelled, new(true)));
        Assert.IsFalse(File.Exists(cancelled));
        Assert.IsEmpty(Directory.GetFiles(folder, ".wawi-mix-*"));

        async Task<string> EncodeAsync(RecordingArtifactFormat format, int rate, int channels, int frequency, double seconds)
        {
            var source = Path.Combine(folder, $"encode-{format}.wav");
            var target = Path.Combine(folder, "source." + format.Extension());
            WriteMixTone(source, rate, channels, frequency, seconds);
            var encoder = encoders.GetConverter(format);
            var profile = (await encoder.GetSupportedFormatsAsync()).First(item => item.SampleRate == rate && item.Channels == channels);
            await encoder.ConvertAsync(new(source, target, profile));
            return target;
        }
    }, configure: services => services.AddAudioConversion());

    [TestMethod]
    public Task ConcurrentWmaEncodesRetainAudioPackets() => WithWorkspace(async (workspace, services, _) =>
    {
        var folder = workspace.Paths.RootDirectory;
        Directory.CreateDirectory(folder);
        var wave = Path.Combine(folder, "input.wav");
        WriteMixTone(wave, 44100, 2, 900, 1.8);
        var encoder = services.GetRequiredService<IRecordingFormatConverters>().GetConverter(RecordingArtifactFormat.Wma);
        var profile = (await encoder.GetSupportedFormatsAsync()).First(item => item.SampleRate == 44100 && item.Channels == 2);

        await Parallel.ForEachAsync(Enumerable.Range(0, 48), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (index, token) =>
        {
            var path = Path.Combine(folder, $"encoded-{index}.wma");
            await encoder.ConvertAsync(new(wave, path, profile), token);
            using var input = File.OpenRead(path);
            using var decoded = AudioFileConversion.Open(input, path, token);
            var buffer = new byte[16 * 1024];
            long bytes = 0;
            int read;
            while ((read = decoded.Read(buffer, 0, buffer.Length)) != 0) bytes += read;
            var duration = bytes / (double)decoded.WaveFormat.BytesPerSecond;
            Assert.IsTrue(duration is > 1.65 and < 2.1, $"WMA {index}: {duration:F3} s ({bytes} decoded bytes)");
        });
    }, configure: services => services.AddAudioConversion());

    [TestMethod]
    public Task AudioMixDialogOpensFromAudioRibbonAndRendersAtLargeFont() => WithWorkspace(async (workspace, services, _) =>
    {
        AppUiStartup.Apply();
        using var main = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        main.PrepareForBackgroundRun();
        var page = Field<RibbonPage>(main, "audioRibbon");
        var entry = Field<BarButtonItem>(main, "audioMixItem");
        Assert.IsTrue(page.Groups.Cast<RibbonPageGroup>().Any(group => group.ItemLinks.Any(link => link.Item == entry)));
        Assert.IsNotNull(entry.ImageOptions.SvgImage);
        using var dialog = main.CreateAudioMixDialog();
        using var font = new Font("Segoe UI", 16);
        dialog.Font = font;
        dialog.ClientSize = new Size(690, 460);
        dialog.Show();
        var mix = Field<SimpleButton>(dialog, "mix");
        var target = Field<TextEdit>(dialog, "target");
        var format = Field<ComboBoxEdit>(dialog, "format");
        Assert.IsFalse(mix.Enabled);
        Capture("empty");
        var folder = workspace.Paths.RootDirectory;
        Directory.CreateDirectory(folder);
        var first = Path.Combine(folder, "first.wav");
        var second = Path.Combine(folder, "second.wav");
        WriteMixTone(first, 8000, 1, 400, 0.5);
        WriteMixTone(second, 16000, 2, 600, 0.7);
        dialog.AddSources([first, second, first]);
        Assert.HasCount(2, Field<ListBoxControl>(dialog, "sources").Items);
        Assert.IsTrue(mix.Enabled);
        format.SelectedIndex = 1;
        Assert.EndsWith(".mp3", target.Text);
        await dialog.MixAsync();
        Assert.IsTrue(File.Exists(target.Text));
        Assert.AreEqual("MP3-Datei gespeichert.", Field<LabelControl>(dialog, "status").Text);
        Capture("populated");
        var look = DevExpress.LookAndFeel.UserLookAndFeel.Default;
        var skin = look.ActiveSkinName;
        var palette = look.ActiveSvgPaletteName;
        var windowsFont = WindowsFormsSettings.DefaultFont;
        var appearanceFont = AppearanceObject.DefaultFont;
        try
        {
            look.SetSkinStyle("Office 2019 Black");
            WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
            using var scaled = new FrmAudioMix(services.GetRequiredService<IAudioFileConversion>(), null)
                { Font = font, ClientSize = new Size(780, 490) };
            scaled.PrepareForBackgroundRun();
            scaled.AddSources([first, second]);
            scaled.Show();
            scaled.Scale(new SizeF(1.5F, 1.5F));
            scaled.PerformLayout();
            Application.DoEvents();
            CheckTableBounds(scaled);
            using var frame = Diagnostics.UiAudit.Capture(scaled);
            frame.Save(Path.Combine(RenderOutput(), "AudioMix-dark-large.png"), ImageFormat.Png);
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = windowsFont;
            AppearanceObject.DefaultFont = appearanceFont;
            if (string.IsNullOrEmpty(palette)) look.SetSkinStyle(skin); else look.SetSkinStyle(skin, palette);
        }

        void Capture(string state)
        {
            dialog.PerformLayout();
            Application.DoEvents();
            CheckTableBounds(dialog);
            Directory.CreateDirectory(RenderOutput());
            using var frame = Diagnostics.UiAudit.Capture(dialog);
            frame.Save(Path.Combine(RenderOutput(), $"AudioMix-{state}.png"), ImageFormat.Png);
        }
    }, configure: services => services.AddAudioConversion());

    private static void WriteMixTone(string path, int rate, int channels, int frequency, double seconds)
    {
        using var writer = new WaveWriter(path, new WaveFormat(rate, 16, channels));
        var samples = new short[(int)(rate * seconds) * channels];
        for (var index = 0; index < samples.Length; index++)
            samples[index] = (short)(5000 * Math.Sin(Math.Tau * frequency * (index / channels) / rate));
        var bytes = new byte[samples.Length * sizeof(short)];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        writer.Write(bytes, 0, bytes.Length);
    }
}
