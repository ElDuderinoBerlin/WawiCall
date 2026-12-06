using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraTab;
using WawiCallPro.App.Views;
using WawiCallPro.App.Hosting;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Tests;

public partial class AppShellTests
{
    [TestMethod]
    public Task RecordingSourceSettingSavesReloadsAndRendersWithoutOpeningCaptureDevices() => WithWorkspace(async (workspace, _, _) =>
    {
        AppUiStartup.Apply();
        var oldFont = WindowsFormsSettings.DefaultFont; var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var oldPalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        try
        {
            foreach (var (size, skin) in new[] { (10F, "Basic"), (16F, "Office 2019 Black") })
            {
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", size);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var settings = new FrmSettings(workspace); settings.PrepareForBackgroundRun();
                settings.Font = font; settings.ConfigureAudioDevices(new AudioCatalogDouble());
                settings.MinimumSize = Size.Empty; settings.ClientSize = new Size(760, 780);
                settings.Show();
                var page = Field<SettingsPage>(settings, "settingsPage"); await page.ReloadAsync();
                settings.SelectAutomationTab("settings-audio");
                var editor = Field<ComboBoxEdit>(page, "recordingSourceEdit");
                editor.SelectedIndex = 0;
                Assert.Contains("empfangene Stimme", editor.ToolTip);
                editor.SelectedIndex = 1;
                Assert.Contains("anderer Programme", editor.ToolTip);
                Assert.Contains("Gilt für neue Gespräche", editor.ToolTip);
                Assert.AreEqual(RecordingReceiveSource.PlaybackLoopback, page.ReadOptions().Devices.RecordingReceiveSource);
                await page.SaveAsync(CancellationToken.None);
                await page.ReloadAsync();
                Assert.AreEqual(1, editor.SelectedIndex);
                Assert.AreEqual(RecordingReceiveSource.PlaybackLoopback, (await workspace.Settings.LoadAsync()).Options.Devices.RecordingReceiveSource);
                settings.SelectAutomationTab("settings-audio-levels");
                var saveOnCallEnd = Field<CheckEdit>(page, "saveRecordingOnCallEndEdit");
                Assert.IsTrue(saveOnCallEnd.Checked);
                saveOnCallEnd.Checked = false;
                Assert.IsTrue(page.HasUnsavedChanges());
                await page.SaveAsync(CancellationToken.None);
                await page.ReloadAsync();
                Assert.IsFalse(saveOnCallEnd.Checked);
                Assert.IsFalse((await workspace.Settings.LoadAsync()).Options.Devices.SaveRecordingOnCallEnd);
                saveOnCallEnd.Checked = true;
                await page.SaveAsync(CancellationToken.None);
                settings.PerformLayout(); Application.DoEvents(); CheckTableBounds(settings);
                var recordingOutput = Path.Combine(RenderOutput(), "recording-source"); Directory.CreateDirectory(recordingOutput);
                using (var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings))
                    bitmap.Save(Path.Combine(recordingOutput, $"AutoSave-{skin}-{size}.png"), System.Drawing.Imaging.ImageFormat.Png);
                settings.SelectAutomationTab("settings-audio");
                settings.PerformLayout(); Application.DoEvents(); CheckTableBounds(settings);
                var output = Path.Combine(RenderOutput(), "recording-source"); Directory.CreateDirectory(output);
                using (var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings))
                    bitmap.Save(Path.Combine(output, $"Loopback-{skin}-{size}.png"), System.Drawing.Imaging.ImageFormat.Png);
                settings.Scale(new SizeF(1.5F, 1.5F)); settings.PerformLayout(); Application.DoEvents(); CheckTableBounds(settings);
                Assert.AreEqual(1, editor.SelectedIndex);
                using (var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings))
                    bitmap.Save(Path.Combine(output, $"Loopback-{skin}-{size}-scaled.png"), System.Drawing.Imaging.ImageFormat.Png);
                foreach (var (target, tabName, controlName) in new[]
                {
                    ("settings-audio", "audioDevicesTab", "audioSelfTestButton"),
                    ("settings-audio-levels", "audioLevelsTab", "rtpStartBufferEdit")
                })
                {
                    settings.SelectAutomationTab(target);
                    var previousHeight = settings.Height;
                    settings.Height = settings.MinimumSize.Height;
                    settings.PerformLayout(); Application.DoEvents();
                    var tab = Field<XtraTabPage>(page, tabName);
                    if (target == "settings-audio") Assert.IsLessThan(previousHeight, settings.Height);
                    Assert.IsTrue(tab.VerticalScroll.Visible, tabName);
                    var lastControl = Field<Control>(page, controlName);
                    tab.ScrollControlIntoView(lastControl);
                    Application.DoEvents();
                    Assert.IsTrue(tab.RectangleToScreen(tab.ClientRectangle).Contains(lastControl.RectangleToScreen(lastControl.ClientRectangle)), controlName);
                    var footer = Field<TableLayoutPanel>(page, "footer");
                    Assert.AreEqual(page.ClientSize.Height, footer.Bottom);
                    using var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings);
                    bitmap.Save(Path.Combine(output, $"{tabName}-{skin}-{size}-minimum.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                await settings.StopAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance;
            if (string.IsNullOrEmpty(oldPalette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin);
            else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin, oldPalette);
        }
    });
}
