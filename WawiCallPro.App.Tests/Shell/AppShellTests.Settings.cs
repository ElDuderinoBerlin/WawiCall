using System.Drawing.Imaging;
using DevExpress.Utils;
using DevExpress.XtraEditors;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task SettingsCancelAndWindowCloseDiscardUnsavedLoggingEdits(bool useButton) => WithWorkspace(async (workspace, services, plugin) =>
    {
        var initial = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(initial.Options, initial);
        var file = services.GetRequiredService<ConfigurationLocation>().FilePath;
        var before = await File.ReadAllBytesAsync(file);
        using var form = new FrmSettings(workspace);
        form.PrepareForBackgroundRun(); form.Show();
        var page = Field<SettingsPage>(form, "settingsPage"); await page.ReloadAsync();
        Assert.IsFalse(page.HasUnsavedChanges());
        var confirmations = 0;
        form.ConfirmUnsavedChanges = () => { confirmations++; return DialogResult.No; };
        Field<ComboBoxEdit>(page, "logLevelEdit").SelectedIndex = (int)LogLevel.Critical;
        Field<TextEdit>(page, "logDirectoryEdit").Text = Path.Combine(workspace.Paths.RootDirectory, "discarded");
        if (useButton) Field<SimpleButton>(page, "cancelButton").PerformClick(); else form.Close();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (form.Visible && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.IsFalse(form.Visible);
        Assert.AreEqual(1, confirmations);
        CollectionAssert.AreEqual(before, await File.ReadAllBytesAsync(file));
    });

    [TestMethod]
    public Task SettingsLoggingRoundTripsReloadsAndLeavesRunningConfigurationUnchanged() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new FrmSettings(workspace);
        var page = Field<SettingsPage>(form, "settingsPage");
        await page.ReloadAsync();
        var level = Field<ComboBoxEdit>(page, "logLevelEdit");
        var directory = Field<TextEdit>(page, "logDirectoryEdit");
        var enabled = Field<CheckEdit>(page, "loggingEnabledEdit");
        Assert.IsTrue(enabled.Checked);
        Assert.AreEqual((int)LogLevel.Information, level.SelectedIndex);
        Assert.AreEqual(workspace.Paths.LogsDirectory, directory.Text);
        level.SelectedIndex = (int)LogLevel.Debug;
        directory.Text = Path.Combine(workspace.Paths.RootDirectory, "custom-logs");
        enabled.Checked = false;
        Assert.IsFalse(level.Enabled); Assert.IsFalse(directory.Enabled);
        Assert.IsFalse(Field<SimpleButton>(page, "logDirectoryBrowseButton").Enabled);
        await page.SaveAsync(default);
        var saved = await workspace.Settings.LoadAsync();
        Assert.AreEqual(LogLevel.Debug, saved.Options.User.LogLevel);
        Assert.IsFalse(saved.Options.User.LoggingEnabled);
        Assert.IsTrue(workspace.Configuration.Current.Options.User.LoggingEnabled);
        Assert.AreEqual(directory.Text, saved.Options.User.LogDirectory);
        Assert.AreEqual(LogLevel.Information, workspace.Configuration.Current.Options.User.LogLevel);
        level.SelectedIndex = (int)LogLevel.Error;
        directory.Text = "relative";
        await Assert.ThrowsExactlyAsync<ConfigurationException>(() => page.SaveAsync(default));
        await page.ReloadAsync();
        Assert.IsFalse(enabled.Checked);
        enabled.Checked = true;
        Assert.IsTrue(level.Enabled); Assert.IsTrue(directory.Enabled);
        Assert.AreEqual((int)LogLevel.Debug, level.SelectedIndex);
        Assert.AreEqual(saved.Options.User.LogDirectory, directory.Text);
        directory.Text = "";
        await page.SaveAsync(default);
        Assert.IsNull((await workspace.Settings.LoadAsync()).Options.User.LogDirectory);
        Assert.AreEqual(workspace.Paths.LogsDirectory, directory.Text);
    });

    [TestMethod]
    public Task SettingsToolTipsApplyImmediatelyToStandardAndCustomControllers() => WithWorkspace(async (workspace, _, _) =>
    {
        AppUiStartup.Apply();
        var standard = ToolTipController.DefaultController;
        var previous = standard.Active;
        AppToolTips.SetEnabled(true);
        try
        {
            using var form = new FrmSettings(workspace);
            var page = Field<SettingsPage>(form, "settingsPage");
            await page.ReloadAsync();
            var toggle = Field<CheckEdit>(page, "showToolTipsEdit");
            var recordingSource = Field<ComboBoxEdit>(page, "recordingSourceEdit");
            var recording = recordingSource.ToolTipController;
            using var components = new System.ComponentModel.Container();
            using var list = new ListBoxControl();
            LogListBoxToolTipHelper.Attach(list, components);
            var log = list.ToolTipController;

            Assert.IsTrue(toggle.Checked);
            Assert.AreEqual(ToolTipType.SuperTip, standard.ToolTipType);
            Assert.AreEqual(ToolTipType.SuperTip, recording.ToolTipType);
            Assert.AreEqual(ToolTipType.SuperTip, log.ToolTipType);
            toggle.Checked = false;
            Assert.IsTrue(standard.Active);
            await page.SaveAsync(default);

            Assert.IsFalse(standard.Active);
            Assert.IsFalse(recording.Active);
            Assert.IsFalse(log.Active);
            Assert.IsFalse((await workspace.Settings.LoadAsync()).Options.User.ShowToolTips);
            await page.ReloadAsync();
            Assert.IsFalse(toggle.Checked);

            using var newForm = new FrmSettings(workspace);
            var newPage = Field<SettingsPage>(newForm, "settingsPage");
            var newController = Field<ComboBoxEdit>(newPage, "recordingSourceEdit").ToolTipController;
            Assert.IsFalse(newController.Active);
            toggle.Checked = true;
            await page.SaveAsync(default);
            Assert.IsTrue(standard.Active);
            Assert.IsTrue(recording.Active);
            Assert.IsTrue(log.Active);
            Assert.IsTrue(newController.Active);
        }
        finally
        {
            AppToolTips.SetEnabled(previous);
        }
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task SettingsSaveClosesOnlyAfterSuccessfulPersistence(bool invalid) => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new FrmSettings(workspace);
        form.ConfirmUnsavedChanges = () => DialogResult.No;
        form.PrepareForBackgroundRun(); form.Show();
        var page = Field<SettingsPage>(form, "settingsPage");
        await page.ReloadAsync();
        Field<TextEdit>(page, "logDirectoryEdit").Text = invalid ? "relative" : Path.Combine(workspace.Paths.RootDirectory, "selected-logs");
        Field<SimpleButton>(page, "saveButton").PerformClick();
        await WaitForOperationAsync(page);
        if (invalid)
        {
            Assert.IsTrue(form.Visible);
            Assert.AreEqual(DialogResult.None, form.DialogResult);
            Assert.IsNull((await workspace.Settings.LoadAsync()).Options.User.LogDirectory);
            Field<SimpleButton>(page, "cancelButton").PerformClick();
        }
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (form.Visible && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.IsFalse(form.Visible);
        Assert.AreEqual(invalid ? DialogResult.Cancel : DialogResult.OK, form.DialogResult);
        if (!invalid) Assert.AreEqual(Path.Combine(workspace.Paths.RootDirectory, "selected-logs"), (await workspace.Settings.LoadAsync()).Options.User.LogDirectory);
    });

    [TestMethod]
    public Task SettingsWindowCloseCanCancelThenSaveAfterCorrectingInvalidInput() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new FrmSettings(workspace);
        form.PrepareForBackgroundRun();
        Assert.IsTrue(await form.PrepareAsync());
        var page = Field<SettingsPage>(form, "settingsPage");
        var directory = Field<TextEdit>(page, "logDirectoryEdit");
        var verified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task VerifyAsync()
        {
            try
            {
                directory.Text = "relative";
                form.ConfirmUnsavedChanges = () => DialogResult.Cancel;
                form.Close();
                Assert.IsTrue(form.Visible);
                Assert.AreEqual("relative", directory.Text);
                form.ConfirmUnsavedChanges = () => DialogResult.Yes;
                form.Close();
                await WaitForOperationAsync(page);
                Assert.IsTrue(form.Visible);
                Assert.IsNull((await workspace.Settings.LoadAsync()).Options.User.LogDirectory);
                directory.Text = Path.Combine(workspace.Paths.RootDirectory, "selected-by-close");
                form.Close();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                while (form.Visible) await Task.Delay(10, timeout.Token);
                Assert.AreEqual(DialogResult.OK, form.DialogResult);
                Assert.AreEqual(Path.Combine(workspace.Paths.RootDirectory, "selected-by-close"),
                    (await workspace.Settings.LoadAsync()).Options.User.LogDirectory);
                verified.SetResult();
            }
            catch (Exception error)
            {
                verified.SetException(error);
                form.Dispose();
            }
        }
        _ = form.Handle;
        form.BeginInvoke(new Action(() => _ = VerifyAsync()));
        form.ShowDialog();
        await verified.Task;
    });

    [TestMethod]
    public Task SettingsDirtyCheckUsesEffectiveValuesAndDetectsChangesOnMultipleTabs() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var initial = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(initial.Options with
        {
            SipAccount = new()
            {
                Server = "sip.example.test", Username = "test",
                Password = workspace.Secrets.Protect("test-only", SipAccountOptions.PasswordPurpose)
            },
            AutomaticMp3 = new() { Enabled = true, SinceUtc = DateTimeOffset.UtcNow },
            MailAccounts = [new() { Id = Guid.NewGuid(), DisplayName = "Testpostfach", Enabled = false }]
        }, initial);
        using var form = new FrmSettings(workspace);
        Assert.IsTrue(await form.PrepareAsync());
        var page = Field<SettingsPage>(form, "settingsPage");
        Assert.IsFalse(page.HasUnsavedChanges());
        var sip = Field<TextEdit>(page, "serverEdit");
        sip.Text = "changed.example.test";
        Assert.IsTrue(page.HasUnsavedChanges());
        sip.Text = "sip.example.test";
        Assert.IsFalse(page.HasUnsavedChanges());
        var format = Field<ComboBoxEdit>(page, "recordingFormatEdit");
        var savedFormat = format.SelectedIndex;
        format.SelectedIndex = 0;
        Assert.IsTrue(page.HasUnsavedChanges());
        format.SelectedIndex = savedFormat;
        Assert.IsFalse(page.HasUnsavedChanges());
        var mail = Field<MailSettingsPage>(page, "mailSettingsPage");
        Field<TextEdit>(mail, "nameEdit").Text = "Anderes Postfach";
        Assert.IsTrue(page.HasUnsavedChanges());
        await form.StopAsync();
    });

    [TestMethod]
    public Task SettingsCloseLogsFailedCleanupAndStillCloses() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new FrmSettings(workspace);
        form.ConfirmUnsavedChanges = () => throw new AssertFailedException("An untouched dialog must close without confirmation.");
        form.PrepareForBackgroundRun();
        Assert.IsTrue(await form.PrepareAsync());
        form.Show();
        var page = Field<SettingsPage>(form, "settingsPage");
        var failure = Task.FromException(new InvalidOperationException("simulated background failure"));
        typeof(SettingsPage).GetField("_audioDeviceRefresh", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(page, failure);
        form.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (form.Visible) await Task.Delay(10, timeout.Token);
        Assert.AreEqual(WawiCallPro.Utilities.Operations.OperationEvent.SettingsCloseFailed, page.LastSettingsNotice);
    });

    [TestMethod]
    [DataRow(10F)]
    [DataRow(16F)]
    public Task SettingsFooterStaysCompactAfterMinimizeAndRestore(float fontSize) => WithWorkspace(async (workspace, _, _) =>
    {
        using var font = new Font("Segoe UI", fontSize);
        using var form = new FrmSettings(workspace);
        form.PrepareForBackgroundRun();
        form.Font = font;
        await form.PrepareAsync();
        form.SelectAutomationTab("settings-hotkeys");
        form.Show();
        await Task.Yield();

        var page = Field<SettingsPage>(form, "settingsPage");
        var footer = Field<TableLayoutPanel>(page, "footer");
        var buttons = new[] { "importButton", "exportButton", "saveButton", "cancelButton" }
            .Select(name => Field<SimpleButton>(page, name)).ToArray();
        foreach (var width in new[] { 980, 680, 980 })
        {
            form.ClientSize = new Size(width, 700);
            form.WindowState = FormWindowState.Minimized;
            await Task.Yield();
            form.WindowState = FormWindowState.Normal;
            await Task.Yield();

            var available = footer.ClientSize.Width - footer.Padding.Horizontal;
            var cellWidth = buttons.Max(button => button.Width + button.Margin.Horizontal);
            var rows = available >= 4 * cellWidth ? 1 : available >= 2 * cellWidth ? 2 : 4;
            var expectedHeight = footer.Padding.Vertical + rows * buttons.Max(button => button.Height + button.Margin.Vertical);
            Assert.AreEqual(expectedHeight, footer.Height,
                $"Footer is {footer.Height}px at client width {form.ClientSize.Width}px.");
            Assert.AreEqual(page.ClientSize.Height, footer.Bottom);
            Assert.AreEqual(footer.Top, form.SettingsTabs.Bottom);
            foreach (var button in buttons)
                Assert.IsTrue(footer.ClientRectangle.Contains(footer.RectangleToClient(button.RectangleToScreen(button.ClientRectangle))), button.Name);
        }
        var output = Path.Combine(RenderOutput(), "settings-footer");
        Directory.CreateDirectory(output);
        using var screenshot = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
        screenshot.Save(Path.Combine(output, $"restored-{fontSize:0}.png"), ImageFormat.Png);
        await form.StopAsync();
    });

    [TestMethod]
    public Task SettingsGeneralAndFooterRenderLikeReferenceWithoutVisibleWindows() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var oldFont = WindowsFormsSettings.DefaultFont; var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var oldPalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        var output = Path.Combine(".artifacts", "settings-reference", workspace.Application.ProductLine);
        Directory.CreateDirectory(output);
        try
        {
            foreach (var populated in new[] { false, true })
            foreach (var (width, fontSize, scale, skin) in new[] { (980, 10F, 1F, "Basic"), (760, 16F, 1F, "Office 2019 Black"), (980, 10F, 1.5F, "Basic") })
            {
                if (skin == "Basic") DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin, "Blue Dark");
                else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var form = new FrmSettings(workspace);
                form.PrepareForBackgroundRun(); form.Font = font;
                _ = form.Handle; form.MinimumSize = Size.Empty; form.ClientSize = new(width, 700);
                var page = Field<SettingsPage>(form, "settingsPage");
                var current = workspace.Configuration.Current;
                page.Apply(current with { Options = current.Options with { User = current.Options.User with
                {
                    LoggingEnabled = !populated,
                    LogLevel = populated ? LogLevel.Debug : LogLevel.Information,
                    LogDirectory = populated ? @"C:\Users\Beispiel\AppData\Local\WawiCallPro\Eigene Protokolle" : null
                } } });
                CreateHandles(form);
                if (scale != 1F) form.Scale(new SizeF(scale, scale));
                form.PerformLayout(); Application.DoEvents(); CheckTableBounds(form);
                if (workspace.Application.ProductLine == "Pro")
                {
                    var cache = Field<SpinEdit>(page, "partyBusinessCacheEdit");
                    Assert.IsTrue(cache.Width >= 90 && cache.Right <= cache.Parent!.ClientSize.Width);
                }
                var save = Field<SimpleButton>(page, "saveButton"); var cancel = Field<SimpleButton>(page, "cancelButton");
                Assert.AreEqual(save.Size, cancel.Size); Assert.AreEqual(save.Top, cancel.Top);
                Assert.AreEqual(Field<TextEdit>(page, "logDirectoryEdit").Left, Field<ComboBoxEdit>(page, "logLevelEdit").Left);
                Assert.AreEqual(2, Field<TableLayoutPanel>(page, "footer").Controls.Count);
                Assert.AreEqual(2, Field<TableLayoutPanel>(page, "transferActions").Controls.Count);
                Assert.AreEqual(1, Field<TableLayoutPanel>(form, "layout").RowCount);
                Assert.IsFalse(form.Visible);
                using var shot = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                shot.Save(Path.Combine(output, $"general-{populated}-{width}-{fontSize:0}-{scale:0.0}-{skin}.png"), ImageFormat.Png);
                if (!populated && width == 980 && scale == 1F)
                {
                    foreach (var field in new[] { "sipTab", "pluginTab", "databaseTab" })
                    {
                        form.SettingsTabs.SelectedTabPage = Field<DevExpress.XtraTab.XtraTabPage>(page, field);
                        CreateHandles(form); form.PerformLayout(); CheckTableBounds(form);
                        using var extra = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                        extra.Save(Path.Combine(output, field + ".png"), ImageFormat.Png);
                    }
                }
                await form.StopAsync();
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
