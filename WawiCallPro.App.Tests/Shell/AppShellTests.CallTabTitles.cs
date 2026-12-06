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
}
