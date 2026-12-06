using DevExpress.XtraEditors;
using WawiCallPro.App.Views;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task CallTabTitleSettingsValidateSaveAndRestoreThePattern() => WithWorkspace(async (workspace, _, _) =>
    {
        using var settings = new FrmSettings(workspace);
        settings.PrepareForBackgroundRun();
        await settings.PrepareAsync();
        settings.Show();

        var page = Field<SettingsPage>(settings, "settingsPage");
        page.SelectAutomationTab("settings-appearance");
        var edit = Field<TextEdit>(page, "callTabTitleEdit");
        Assert.AreEqual(CallTabTitlePattern.Default, edit.Text);
        Assert.HasCount(0, page.Controls.Find("callTabTitlePreview", true));

        edit.Text = "{Mandatnt}";
        Assert.IsFalse(string.IsNullOrWhiteSpace(edit.ErrorText));
        edit.Text = "{Zeit} · {Kunde}";
        Assert.AreEqual("", edit.ErrorText);
        await page.SaveAsync(default);
        Assert.AreEqual(edit.Text, (await workspace.Settings.LoadAsync()).Options.User.CallTabTitle);

        Field<SimpleButton>(page, "callTabTitleReset").PerformClick();
        Assert.AreEqual(CallTabTitlePattern.Default, edit.Text);
        if (workspace.Application.ProductLine == "Pro")
        {
            page.SelectAutomationTab("settings-customer-cache");
            var cache = Field<SpinEdit>(page, "partyBusinessCacheEdit");
            var policy = new PluginConnectionConfiguration(workspace.Configuration, workspace.Secrets);
            Assert.AreEqual(0m, cache.Value);
            Field<SimpleButton>(page, "partyBusinessCachePreset").PerformClick();
            await page.SaveAsync(default);
            Assert.AreEqual(15, (await workspace.Settings.LoadAsync()).Options.User.PartyBusinessCacheMinutes);
            var resetVersion = policy.BusinessCache.ResetVersion;
            cache.Value = 20;
            await page.SaveAsync(default);
            Assert.AreEqual(20, policy.BusinessCache.Minutes);
            Assert.AreEqual(resetVersion, policy.BusinessCache.ResetVersion);
            cache.Value = 0;
            await page.SaveAsync(default);
            Assert.AreEqual(0, (await workspace.Settings.LoadAsync()).Options.User.PartyBusinessCacheMinutes);
            Assert.AreEqual(resetVersion + 1, policy.BusinessCache.ResetVersion);
        }
        await settings.StopAsync();
    });

    [TestMethod]
    public Task AppearanceFontPreviewsAndPersistsOnlyWhenSaved() => WithWorkspace(async (workspace, _, _) =>
    {
        using var settings = new FrmSettings(workspace);
        settings.PrepareForBackgroundRun();
        await settings.PrepareAsync();
        settings.Show();
        var page = Field<SettingsPage>(settings, "settingsPage");
        page.SelectAutomationTab("settings-appearance");
        var family = Field<FontEdit>(page, "fontFamilyEdit");
        var size = Field<SpinEdit>(page, "fontSizeEdit");
        var originalFont = WindowsFormsSettings.DefaultFont;
        family.EditValue = "Consolas";
        size.Value = 13.5m;
        Assert.AreEqual("Consolas", family.Properties.Appearance.Font.Name);
        Assert.AreEqual(13.5F, family.Properties.Appearance.Font.SizeInPoints);
        Assert.AreSame(originalFont, WindowsFormsSettings.DefaultFont);
        Assert.IsFalse((await workspace.Settings.LoadAsync()).Options.User.UiFontConfigured);

        var offeredRestart = false;
        await page.SaveAndOfferRestartAsync(() => { offeredRestart = true; return false; }, default);
        var saved = await workspace.Settings.LoadAsync();
        Assert.IsTrue(offeredRestart);
        Assert.IsTrue(saved.Options.User.UiFontConfigured);
        Assert.AreEqual("Consolas", saved.Options.User.FontFamily);
        Assert.AreEqual(13.5F, saved.Options.User.FontSize);
        page.Apply(saved);
        Assert.AreEqual("Consolas", family.Text);
        Assert.AreEqual(13.5m, size.Value);

        family.EditValue = "Segoe UI";
        size.Value = 9;
        Assert.IsTrue(page.ReadOptions().User.UiFontConfigured);
        await settings.StopAsync();
    });
}
