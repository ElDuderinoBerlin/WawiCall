using System.Drawing.Imaging;
using DevExpress.XtraEditors;
using WawiCallPro.App.Diagnostics;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task AutoAnswerSettingsRoundTripAndRenderAtLargeFont() => WithWorkspace(async (workspace, _, _) =>
    {
        AppUiStartup.Apply();
        using var font = new Font("Segoe UI", 16);
        using var form = new FrmSettings(workspace) { Font = font };
        form.PrepareForBackgroundRun();
        form.ClientSize = new Size(755, 650);
        form.Show();
        var page = Field<SettingsPage>(form, "settingsPage");
        await page.ReloadAsync();
        page.SelectAutomationTab("settings-auto-answer");
        var rings = Field<SpinEdit>(page, "autoAnswerRings");
        var region = Field<TextEdit>(page, "autoAnswerRegion");
        var patterns = Field<MemoEdit>(page, "autoAnswerPatterns");
        Assert.AreEqual(0m, rings.Value);
        Assert.AreEqual("DE", region.Text);
        Assert.AreEqual("", patterns.Text);
        Assert.IsGreaterThan(40, rings.Width);
        Assert.IsGreaterThan(40, region.Width);
        Capture("empty");

        rings.Value = 2;
        patterns.Text = $" +49301234?? {Environment.NewLine}+4940*{Environment.NewLine}+4940*";
        var rule = page.ReadOptions().IncomingCalls;
        Assert.AreEqual(2, rule.RingsBeforeAnswer);
        CollectionAssert.AreEqual(new[] { "+49301234??", "+4940*" }, rule.CallerPatterns.ToArray());
        var current = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(current.Options with { IncomingCalls = rule }, current);
        await page.ReloadAsync();
        Assert.AreEqual(2m, rings.Value);
        Assert.AreEqual($"+49301234??{Environment.NewLine}+4940*", patterns.Text);
        Capture("filled");

        void Capture(string state)
        {
            form.PerformLayout();
            Application.DoEvents();
            CheckTableBounds(form);
            var destination = RenderOutput();
            Directory.CreateDirectory(destination);
            using var frame = UiAudit.Capture(form);
            frame.Save(Path.Combine(destination, $"AutoAnswer-{state}.png"), ImageFormat.Png);
        }
    });
}
