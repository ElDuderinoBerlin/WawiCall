using DevExpress.XtraEditors;
using Microsoft.Win32;
using WawiCallPro.App.Diagnostics;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task RecentDialNumbersMatchEquivalentFormatsAndApplyTheSavedLimit() => WithWorkspace(async (workspace, _, _) =>
    {
        AppUiStartup.Apply();
        var keyPath = @"Software\WawiCallPro.Tests\RecentDialNumbers\" + Guid.NewGuid().ToString("N");
        var state = new AppUiState(workspace.Application, new(false), keyPath);
        try
        {
            var secrets = workspace.Secrets;
            using var font = new Font("Segoe UI", 16);
            using var form = new FrmSettings(workspace) { Font = font };
            form.ConfigureLayoutPersistence(state);
            form.PrepareForBackgroundRun();
            form.ClientSize = new Size(755, 650);
            form.Show();
            var page = Field<SettingsPage>(form, "settingsPage");
            await page.ReloadAsync();
            page.SelectAutomationTab("settings-call-window");
            var count = Field<SpinEdit>(page, "recentDialNumberCountEdit");
            Assert.AreEqual(20m, count.Value);
            Assert.IsGreaterThan(40, count.Width);

            state.RememberDialNumber(secrets, 20, "030 555-0100", "DE");
            state.RememberDialNumber(secrets, 20, "0405550100", "DE");
            state.RememberDialNumber(secrets, 20, "0049305550100", "DE");
            var recent = state.ReadRecentDialNumbers(secrets, 20);
            CollectionAssert.AreEqual(new[] { "0049305550100", "0405550100" }, recent.Select(item => item.Number).ToArray());
            StringAssert.Contains(recent[0].SearchText, "030555");
            StringAssert.Contains(recent[0].SearchText, "+4930555");

            count.Value = 1;
            await page.SaveAsync(CancellationToken.None);
            Assert.AreEqual(1, (await workspace.Settings.LoadAsync()).Options.User.RecentDialNumberCount);
            Assert.HasCount(1, state.ReadRecentDialNumbers(secrets, 20));
            form.PerformLayout();
            Application.DoEvents();
            CheckTableBounds(form);
            var output = RenderOutput();
            Directory.CreateDirectory(output);
            using var frame = UiAudit.Capture(form);
            frame.Save(Path.Combine(output, "RecentDialNumberSettings.png"));

            count.Value = 0;
            await page.SaveAsync(CancellationToken.None);
            Assert.IsEmpty(state.ReadRecentDialNumbers(secrets, 20));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(keyPath, false); }
    });
}
