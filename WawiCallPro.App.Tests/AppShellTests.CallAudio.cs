using System.Collections.Immutable;
using DevExpress.XtraEditors;
using Microsoft.Extensions.DependencyInjection;
using Quantarix.DevExpressExtensions.Controls;
using WawiCallPro.App.Diagnostics;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task GlobalMuteShortcutOnlyChangesTheConnectedCall()
    {
        var call = CommandCall() with { Direction = CallDirection.Incoming };
        var phone = new CallAudioDouble(call with { State = CallState.Ended });
        return WithWorkspace(async (workspace, services, _) =>
        {
            using var main = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
            main.PrepareForBackgroundRun();
            main.Show();
            await main.PendingCallUpdates;
            await main.ObserveCallAsync(call with { State = CallState.Connected, Revision = call.Revision + 1 });
            main.ExecuteHotkey(AppHotkeyAction.ToggleMicrophoneMute, IntPtr.Zero);
            Assert.IsTrue(phone.Audio.MicrophoneMuted);
            var dialog = main.OwnedForms.OfType<FrmCallerLookup>().Single();
            Assert.AreEqual("Stumm aufheben", Field<SimpleButton>(Field<CallControlPanel>(dialog, "callControls"), "muteMicrophone").Text);
            await main.ObserveCallAsync(call with { State = CallState.Held, Revision = call.Revision + 2 });
            main.ExecuteHotkey(AppHotkeyAction.ToggleMicrophoneMute, IntPtr.Zero);
            Assert.IsTrue(phone.Audio.MicrophoneMuted);
            await main.PrepareToCloseAsync();
        }, phone);
    }

    [TestMethod]
    public Task AudioMeterShowsTheCurrentLevelByDefaultAndKeepsHistoryOnlyInRollingMode() => RunStaAsync(() =>
    {
        using var meter = new AudioLevelMeter { Size = new(128, 16) };
        Assert.AreEqual(AudioLevelMeterRenderMode.Static, meter.RenderMode);
        var silence = RenderPixels();

        meter.Position = 50;
        var halfLevel = RenderPixels();
        Assert.IsFalse(silence.SequenceEqual(halfLevel));
        meter.Position = 100;
        meter.Position = 50;
        CollectionAssert.AreEqual(halfLevel, RenderPixels());
        meter.Position = 0;
        CollectionAssert.AreEqual(silence, RenderPixels());

        meter.RenderMode = AudioLevelMeterRenderMode.Rolling;
        meter.Position = 100;
        meter.Position = 0;
        Assert.IsFalse(silence.SequenceEqual(RenderPixels()));
        meter.Clear();
        CollectionAssert.AreEqual(silence, RenderPixels());

        meter.RenderMode = AudioLevelMeterRenderMode.Static;
        meter.SetSpectrum([0, 0, 0, 0]);
        var silentSpectrum = RenderPixels();
        meter.SetSpectrum([80, 0, 0, 0]);
        var lowerBand = RenderPixels();
        Assert.IsFalse(silentSpectrum.SequenceEqual(lowerBand));
        meter.Position = 100;
        CollectionAssert.AreEqual(lowerBand, RenderPixels());
        meter.SetSpectrum([0, 0, 0, 80]);
        Assert.IsFalse(lowerBand.SequenceEqual(RenderPixels()));
        meter.Clear();
        CollectionAssert.AreEqual(silentSpectrum, RenderPixels());
        return Task.CompletedTask;

        int[] RenderPixels()
        {
            using var bitmap = new Bitmap(meter.Width, meter.Height);
            meter.DrawToBitmap(bitmap, new Rectangle(Point.Empty, meter.Size));
            return Enumerable.Range(0, bitmap.Width * bitmap.Height)
                .Select(index => bitmap.GetPixel(index % bitmap.Width, index / bitmap.Width).ToArgb()).ToArray();
        }
    });

    [TestMethod]
    public Task CallAudioControlsUseTheActiveCallAndRenderInBothHosts() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var output = Path.Combine(RenderOutput(), "call-audio");
        Directory.CreateDirectory(output);
        var originalFont = WindowsFormsSettings.DefaultFont;
        var originalAppearance = DevExpress.Utils.AppearanceObject.DefaultFont;
        var look = DevExpress.LookAndFeel.UserLookAndFeel.Default;
        var originalSkin = look.ActiveSkinName;
        var originalPalette = look.ActiveSvgPaletteName;
        try
        {
            foreach (var (fontSize, scale, width, height, skin) in new[]
                { (10F, 1F, 1120, 550, "Basic"), (16F, 1F, 650, 690, "Office 2019 Black"), (10F, 1.5F, 780, 630, "Basic") })
            {
                if (skin == "Basic") look.SetSkinStyle(skin, "Blue Dark"); else look.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = DevExpress.Utils.AppearanceObject.DefaultFont = font;
                using var dialog = new FrmCallerLookup { Font = font, ClientSize = new Size(width, height) };
                dialog.PrepareForBackgroundRun();
                var call = CommandCall() with { State = CallState.Connected };
                var service = new CallAudioDouble(call);
                dialog.BindCall(call, (_, _) => Task.CompletedTask);
                var panel = Field<CallControlPanel>(dialog, "callControls");
                panel.Bind(service, call);
                dialog.Show();
                dialog.ClientSize = new(width, height);
                using var detailsHost = new FrmCallerLookup { Font = font, Text = "Gesprächsdetails" };
                detailsHost.PrepareForBackgroundRun();
                using var callerLayout = detailsHost.Controls[0];
                detailsHost.Controls.Remove(callerLayout);
                using var details = new CallDetailsPage { Font = font, Dock = DockStyle.Fill };
                detailsHost.Controls.Add(details);
                details.BringToFront();
                var detailsPanel = Field<CallControlPanel>(details, "callControls");
                detailsPanel.Bind(service, call);
                detailsHost.Show();
                detailsHost.MinimumSize = Size.Empty;
                detailsHost.ClientSize = new(width, height);
                if (scale != 1F) { dialog.Scale(new SizeF(scale, scale)); detailsHost.Scale(new SizeF(scale, scale)); }
                details.PerformLayout(); dialog.PerformLayout();
                CheckTableBounds(panel); CheckTableBounds(detailsPanel);
                foreach (var controls in new[] { panel, detailsPanel })
                {
                    var answer = Field<SimpleButton>(controls, "answerButton");
                    var end = Field<SimpleButton>(controls, "endButton");
                    var hold = Field<SimpleButton>(controls, "holdButton");
                    var record = Field<SimpleButton>(controls, "recordingButton");
                    var slider = Field<TrackBarControl>(controls, "conversationVolume");
                    var microphoneSlider = Field<TrackBarControl>(controls, "microphoneVolume");
                    var label = Field<LabelControl>(controls, "volumeLabel");
                    var microphoneLabel = Field<LabelControl>(controls, "microphoneLabel");
                    var muteButton = Field<SimpleButton>(controls, "muteMicrophone");
                    var keypad = Field<SimpleButton>(controls, "dtmfOne");
                    var table = Field<TableLayoutPanel>(controls, "layout");
                    var microphone = Field<Quantarix.DevExpressExtensions.Controls.AudioLevelMeter>(controls, "microphonePeak");
                    var playback = Field<Quantarix.DevExpressExtensions.Controls.AudioLevelMeter>(controls, "playbackPeak");
                    Assert.AreSame(table, answer.Parent);
                    Assert.AreSame(table, slider.Parent);
                    Assert.AreSame(table, keypad.Parent);
                    Assert.IsFalse(table.Controls.OfType<TableLayoutPanel>().Any());
                    Assert.AreEqual(answer.Size, end.Size);
                    Assert.AreEqual(answer.Size, record.Size);
                    Assert.AreEqual(answer.Top, end.Top);
                    Assert.AreEqual(hold.Top, record.Top);
                    Assert.AreEqual(answer.Left, hold.Left);
                    Assert.AreEqual(answer.Left, label.Left);
                    Assert.AreEqual(end.Left, muteButton.Left);
                    Assert.AreEqual(end.Left, record.Left);
                    Assert.AreEqual(answer.Left, slider.Left);
                    Assert.AreEqual(end.Left, microphoneSlider.Left);
                    Assert.AreEqual(slider.Top, microphoneSlider.Top);
                    Assert.AreEqual(label.Top, microphoneLabel.Top);
                    Assert.AreEqual(microphoneSlider.Left, microphoneLabel.Left);
                    Assert.AreEqual(end.Width, slider.Width);
                    Assert.AreEqual(microphoneSlider.Left, microphone.Left);
                    Assert.AreEqual(slider.Left, playback.Left);
                    Assert.AreEqual(microphone.Top, playback.Top);
                    Assert.IsGreaterThan(slider.Bottom, playback.Top);
                    Assert.AreEqual(slider.Width, microphone.Width);
                    Assert.AreEqual(slider.Width, playback.Width);
                    Assert.IsTrue(microphone.Visible && playback.Visible);
                    Assert.AreEqual(65, playback.Position);
                    Assert.IsTrue(keypad.Visible && keypad.Enabled);
                    Assert.IsTrue(keypad.Right <= keypad.Parent!.ClientSize.Width,
                        $"{width}/{fontSize}/{scale}: {keypad.Bounds} in {keypad.Parent.ClientSize}");
                }

                var volume = Field<TrackBarControl>(panel, "conversationVolume");
                var microphoneVolume = Field<TrackBarControl>(detailsPanel, "microphoneVolume");
                var mute = Field<SimpleButton>(detailsPanel, "muteMicrophone");
                Assert.AreEqual(75, volume.Value);
                Assert.AreEqual(80, microphoneVolume.Value);
                volume.Value = 40;
                microphoneVolume.Value = 55;
                mute.PerformClick();
                panel.Observe(call);
                Assert.AreEqual(new ConversationAudioSnapshot(40, true, 0, 65) { MicrophoneVolumePercent = 55 }, service.Audio);
                Assert.AreEqual(55, Field<TrackBarControl>(panel, "microphoneVolume").Value);
                Assert.AreEqual("Stumm aufheben", Field<SimpleButton>(panel, "muteMicrophone").Text);

                var prefix = $"{typeof(MainForm).Assembly.GetName().Name}-{fontSize:0}-{scale:0.0}";
                using (var callerImage = UiAudit.Capture(dialog)) callerImage.Save(Path.Combine(output, prefix + "-caller.png"));
                using (var detailsImage = UiAudit.Capture(detailsHost)) detailsImage.Save(Path.Combine(output, prefix + "-details.png"));

                var firstKey = Field<SimpleButton>(panel, "dtmfOne");
                var keypadBounds = firstKey.Bounds;
                var actionBounds = Field<SimpleButton>(panel, "answerButton").Bounds;
                panel.Observe(call with { State = CallState.Held, Revision = call.Revision + 1 });
                Assert.IsFalse(firstKey.Enabled);
                Assert.AreEqual(keypadBounds, firstKey.Bounds, $"{width}/{fontSize}/{scale}");
                Assert.AreEqual(actionBounds, Field<SimpleButton>(panel, "answerButton").Bounds);
                panel.Observe(call with { State = CallState.Ended, Revision = call.Revision + 2 });
                Assert.IsTrue(firstKey.Visible);
                Assert.IsTrue(Field<Quantarix.DevExpressExtensions.Controls.AudioLevelMeter>(panel, "playbackPeak").Visible);
                Assert.AreEqual(0, Field<Quantarix.DevExpressExtensions.Controls.AudioLevelMeter>(panel, "playbackPeak").Position);
                Assert.IsFalse(volume.Enabled);
                Assert.IsFalse(Field<TrackBarControl>(panel, "microphoneVolume").Enabled);
                Assert.IsFalse(Field<System.Windows.Forms.Timer>(panel, "audioTimer").Enabled);
                Assert.AreEqual(keypadBounds, firstKey.Bounds);
                await detailsPanel.StopAsync();
                await dialog.StopAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = originalFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = originalAppearance;
            if (string.IsNullOrEmpty(originalPalette)) look.SetSkinStyle(originalSkin); else look.SetSkinStyle(originalSkin, originalPalette);
        }
    });

    private sealed class CallAudioDouble(CallSnapshot call) : ITelephonyService, IConversationAudioService
    {
        internal ConversationAudioSnapshot Audio { get; set; } = new(75, false, 43, 65) { MicrophoneVolumePercent = 80 };
        public ConversationAudioSnapshot? GetAudio(Guid callId) => callId == call.Id ? Audio : null;
        public Task SetPlaybackVolumeAsync(Guid callId, int percent, CancellationToken token)
        { Assert.AreEqual(call.Id, callId); Audio = Audio with { PlaybackVolumePercent = percent }; return Task.CompletedTask; }
        public Task SetMicrophoneMutedAsync(Guid callId, bool muted, CancellationToken token)
        { Assert.AreEqual(call.Id, callId); Audio = Audio with { MicrophoneMuted = muted, MicrophonePeakPercent = muted ? 0 : 43 }; return Task.CompletedTask; }
        public Task SetMicrophoneVolumeAsync(Guid callId, int percent, CancellationToken token)
        { Assert.AreEqual(call.Id, callId); Audio = Audio with { MicrophoneVolumePercent = percent }; return Task.CompletedTask; }
        public RegistrationSnapshot Registration { get; } = new(RegistrationState.Registered, DateTimeOffset.UtcNow);
        public ImmutableArray<CallSnapshot> GetCalls() => [call];
        public event EventHandler<RegistrationChangedEventArgs>? RegistrationChanged { add { } remove { } }
        public event EventHandler<CallChangedEventArgs>? CallChanged { add { } remove { } }
        public Task<Guid> DialAsync(CompanyKey company, string destination, CancellationToken token) => throw new NotSupportedException();
        public Task AnswerAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public Task RejectAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public Task HangUpAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public Task HoldAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public Task ResumeAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public Task TransferAsync(Guid callId, string destination, CancellationToken token) => throw new NotSupportedException();
        public Task SendDtmfAsync(Guid callId, char digit, CancellationToken token) => throw new NotSupportedException();
    }
}
