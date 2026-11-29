#if LX_PRO
using System.Collections.Immutable;
using System.ComponentModel;
using System.Reflection;
using System.Drawing.Imaging;
using DevExpress.LookAndFeel;
using DevExpress.XtraEditors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Plugins;
using WawiCallPro.Plugin.Windows;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Plugins;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    private static void CheckLexwareEditorAlignment(Control exported, Control connection)
    {
        var company = FindCompanyEdit(exported);
        var left = company.PointToScreen(Point.Empty).X;
        Assert.IsTrue(company.Width <= company.LogicalToDeviceUnits(300));
        foreach (var name in new[] { "usernameEdit", "passwordEdit", "clientKeyEdit" })
        {
            var editor = Field<TextEdit>(connection, name);
            var a = (TableLayoutPanel)company.Parent!;
            var b = (TableLayoutPanel)editor.Parent!;
            Assert.AreEqual(left, editor.PointToScreen(Point.Empty).X, $"{name}: company={a.PointToScreen(Point.Empty).X} {a.Padding.Left} {company.Margin.Left} {string.Join(",", a.GetColumnWidths())}, connection={b.PointToScreen(Point.Empty).X} {b.Padding.Left} {editor.Margin.Left} {string.Join(",", b.GetColumnWidths())}");
            Assert.AreEqual(company.Width, editor.Width, name);
        }
    }

    [TestMethod]
    public Task RealProConnectionEditorLoadsFromPluginValidatesAndRendersInCentralSettings() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "WawiCallProSolution.sln"))) root = root.Parent;
        Assert.IsNotNull(root);
        var configuration = typeof(MainForm).Assembly.GetCustomAttribute<System.Reflection.AssemblyConfigurationAttribute>()!.Configuration;
        var directory = Path.Combine(root.FullName, "WawiCallPro.App", "bin", configuration, "net11.0-windows10.0.19041.0", "plugins", "WawiCallPro.Plugins.Lexware.Pro");
        Assert.IsFalse(Directory.GetFiles(directory, "DevExpress.*.dll").Any(), "The plugin must use the host UI assemblies.");
        await using var session = services.GetRequiredService<IPluginSessionFactory>().CreateTrusted();
        await ((ISelectedPluginSession)session).LoadSelectedAsync(directory);
        var provider = session.GetPlugins().Single() as IWawiCallPluginSettings;
        Assert.IsNotNull(provider);
        plugin.SettingsFactory = context =>
        {
            var view = provider.CreateConnectionSettings(context);
            var property = view.View.GetType().GetProperty("Directories", BindingFlags.NonPublic | BindingFlags.Instance)!;
            property.SetValue(view.View, new PreviewFactoryDouble(workspace.Directory));
            view.Reload(context);
            return view;
        };
        plugin.ConnectionSettingsTitle = provider.ConnectionSettingsTitle;
        var oldSkin = UserLookAndFeel.Default.ActiveSkinName;
        var oldPalette = UserLookAndFeel.Default.ActiveSvgPaletteName;
        using var appearance = Registry.CurrentUser.OpenSubKey(@"Software\WawiCallPro\Pro\App\v1");
        var preferredSkin = appearance?.GetValue("Skin") as string ?? oldSkin;
        var preferredPalette = appearance?.GetValue("Palette") as string ?? oldPalette;
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearance = DevExpress.Utils.AppearanceObject.DefaultFont;
        var firstEditor = true;
        try
        {
            foreach (var (skin, palette, fontSize, scale) in new[]
            {
                ("Basic", "", 9F, 1F), ("Basic", "", 16F, 1F),
                ("Office 2019 Black", "", 9F, 1F), ("Office 2019 Black", "", 16F, 1F),
                (preferredSkin, preferredPalette, 9F, 1.25F), (preferredSkin, preferredPalette, 9F, 1.5F)
            })
            {
                if (string.IsNullOrEmpty(palette)) UserLookAndFeel.Default.SetSkinStyle(skin);
                else UserLookAndFeel.Default.SetSkinStyle(skin, palette);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = DevExpress.Utils.AppearanceObject.DefaultFont = font;
                using var form = new FrmSettings(workspace);
                form.PrepareForBackgroundRun(); form.Font = font; form.Show();
                var page = Field<SettingsPage>(form, "settingsPage"); await page.ReloadAsync();
                form.SelectAutomationTab("settings-wawi"); Application.DoEvents();
                Assert.AreEqual("Lexware", page.SettingsTabs.SelectedTabPage.Text);
                var exported = Field<Control?>(page, "_pluginSettingsControl"); Assert.IsNotNull(exported);
                Assert.AreEqual("LexwareSettingsPage", exported.GetType().Name);
                var companies = Field<PluginCompanySettingsPage>(exported, "companyPage");
                var editor = Field<Control>(exported, "connectionPage");
                var output = Path.Combine(RenderOutput(), "pro-connection-editor"); Directory.CreateDirectory(output);
                Assert.IsTrue(typeof(XtraUserControl).IsAssignableFrom(editor.GetType()), "Default-context DevExpress type identity must be preserved.");
                Assert.AreEqual(skin, ((XtraUserControl)editor).LookAndFeel.ActiveSkinName);
                using (var designInstance = (Control)Activator.CreateInstance(editor.GetType())!) Assert.IsFalse(designInstance.IsHandleCreated);
                var manager = new System.Resources.ResourceManager(editor.GetType());
                try { Assert.IsNotNull(manager.GetResourceSet(System.Globalization.CultureInfo.InvariantCulture, true, false)); }
                finally { manager.ReleaseAllResources(); }
                if (firstEditor)
                {
                    using var emptyPicture = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                    emptyPicture.Save(Path.Combine(output, "dialog-new-empty.png"), ImageFormat.Png);
                }
                Field<CheckEdit>(editor, "enabledEdit").Checked = true;
                Assert.IsEmpty(editor.Controls.Find("apiUrlEdit", true));
                Field<TextEdit>(editor, "usernameEdit").Text = "test-api";
                if (firstEditor)
                {
                    Assert.AreEqual(PluginSettingsIssue.PasswordRequired, Assert.ThrowsExactly<PluginSettingsValidationException>(() => page.ReadOptions()).Issue);
                    var testButton = Field<SimpleButton>(editor, "testAccessButton");
                    var testStatus = Field<LabelControl>(editor, "hintLabel");
                    Assert.IsTrue(testButton.Enabled);
                    testButton.PerformClick();
                    await AppComTelephonyTests.Until(() => testStatus.Text.Contains("konnte nicht bestätigt", StringComparison.Ordinal));
                    Field<TextEdit>(editor, "passwordEdit").Text = "isolated-only-secret";
                    Field<TextEdit>(editor, "clientKeyEdit").Text = Guid.NewGuid().ToString("B");
                    var source = (TestDirectory)workspace.Directory;
                    var logs = services.GetRequiredService<LogWindowService>();
                    source.ReadCatalog = _ => throw new AccessTimeoutDouble();
                    try
                    {
                        testButton.PerformClick();
                        await AppComTelephonyTests.Until(() => logs.Drain().Any(row =>
                            row.Message.Contains("Zeitlimit beim API-Aufruf", StringComparison.Ordinal)
                            && !row.Message.Contains("synthetic-private-source", StringComparison.Ordinal)));
                    }
                    finally { source.ReadCatalog = null; }
                    testButton.PerformClick();
                    await AppComTelephonyTests.Until(() => testStatus.Text.Contains("erfolgreich", StringComparison.Ordinal));
                    Assert.IsNull((await workspace.Settings.LoadAsync()).Options.Erp.Pro);
                    var context = Field<WawiCallPro.App.Hosting.PluginSettingsPageContext>(page, "_pluginPageContext");
                    await Field<PluginCompanySettingsPage>(exported, "companyPage").LoadAsync();
                    context.StageSelection((await workspace.Directory.GetCompaniesAsync())[0].Key);
                    await page.SaveAsync(CancellationToken.None);
                    Assert.IsNotNull(workspace.Companies.Current.Company);
                    context.StageSelection(null);
                    firstEditor = false;
                }
                Field<TextEdit>(editor, "passwordEdit").Text = "isolated-only-secret";
                Field<TextEdit>(editor, "clientKeyEdit").Text = Guid.NewGuid().ToString("B");
                Assert.IsTrue(Field<TextEdit>(editor, "passwordEdit").Properties.UseSystemPasswordChar);
                Assert.IsTrue(Field<TextEdit>(editor, "clientKeyEdit").Properties.UseSystemPasswordChar);
                var expected = page.ReadOptions(); Assert.IsNotNull(expected.Erp.Pro?.Password);
                var clientKeyText = Field<TextEdit>(editor, "clientKeyEdit").Text;
                Assert.IsNotNull(page.ReadOptions().Erp.Pro!.Password);
                Field<TextEdit>(editor, "clientKeyEdit").Text = clientKeyText;
                Field<TextEdit>(editor, "usernameEdit").Text = "white space";
                Assert.AreEqual(PluginSettingsIssue.UsernameRequired, Assert.ThrowsExactly<PluginSettingsValidationException>(() => page.ReadOptions()).Issue);
                Field<TextEdit>(editor, "usernameEdit").Text = "test-api";
                Field<TextEdit>(editor, "clientKeyEdit").Text = "invalid-key";
                Assert.AreEqual(PluginSettingsIssue.InvalidClientKey, Assert.ThrowsExactly<PluginSettingsValidationException>(() => page.ReadOptions()).Issue);
                Field<TextEdit>(editor, "clientKeyEdit").Text = Guid.NewGuid().ToString("B");
                form.ClientSize = new Size(900, 740); form.PerformLayout(); Application.DoEvents();
                CheckTableBounds(editor);
                CheckLexwareEditorAlignment(exported, editor);
                using (var picture = new Bitmap(exported.Width, exported.Height))
                {
                    exported.DrawToBitmap(picture, exported.ClientRectangle);
                    picture.Save(Path.Combine(output, $"editor-{skin.Replace(' ', '-')}-{fontSize}.png"), ImageFormat.Png);
                }
                foreach (var name in new[] { "saveButton", "cancelButton", "importButton", "exportButton" })
                {
                    var button = Field<SimpleButton>(page, name);
                    Assert.IsTrue(form.ClientRectangle.Contains(form.RectangleToClient(button.RectangleToScreen(button.ClientRectangle))), name);
                }
                using (var picture = WawiCallPro.App.Diagnostics.UiAudit.Capture(form))
                    picture.Save(Path.Combine(output, $"dialog-{skin.Replace(' ', '-')}-{fontSize}.png"), ImageFormat.Png);
                if (fontSize == 16F)
                {
                    var tab = page.SettingsTabs.SelectedTabPage;
                    var hint = Field<LabelControl>(editor, "hintLabel");
                    tab.ScrollControlIntoView(hint); Application.DoEvents();
                    using var scrolledPicture = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                    scrolledPicture.Save(Path.Combine(output, $"dialog-{skin.Replace(' ', '-')}-16-scrolled.png"), ImageFormat.Png);
                    Assert.IsTrue(tab.ClientRectangle.Contains(tab.RectangleToClient(hint.RectangleToScreen(hint.ClientRectangle))), $"All content must remain reachable. Tab={tab.ClientRectangle}; Hint={tab.RectangleToClient(hint.RectangleToScreen(hint.ClientRectangle))}; Scroll={tab.AutoScrollPosition}; Display={tab.DisplayRectangle}; Vertical={tab.VerticalScroll.Visible}");
                }
                await File.WriteAllTextAsync(Path.Combine(output, $"metadata-{skin.Replace(' ', '-')}-{fontSize}.json"),
                    System.Text.Json.JsonSerializer.Serialize(new { FontSize = fontSize, DeviceDpi = editor.DeviceDpi,
                        EditorSize = editor.Size, DialogSize = form.ClientSize, PasswordMasked = Field<TextEdit>(editor, "passwordEdit").Properties.UseSystemPasswordChar,
                        ClientKeyMasked = Field<TextEdit>(editor, "clientKeyEdit").Properties.UseSystemPasswordChar, SharedHostUiTypes = true }));
                if (scale != 1F)
                {
                    form.Scale(new SizeF(scale, scale));
                    form.ClientSize = new Size(900, 740);
                    var source = (TestDirectory)workspace.Directory;
                    var percent = (int)(scale * 100);
                    var companyEdit = FindCompanyEdit(exported);
                    try
                    {
                        source.ReadCatalog = _ => Task.FromResult(ImmutableArray<Company>.Empty);
                        await companies.LoadAsync();
                        Assert.IsFalse(companyEdit.Enabled);
                        SaveScaledPicture("empty");
                    }
                    finally { source.ReadCatalog = null; }
                    await companies.LoadAsync();
                    Assert.IsTrue(companyEdit.Enabled);
                    SelectCompanies(companyEdit, (await source.GetCompaniesAsync()).Take(1));
                    SaveScaledPicture("filled");
                    SelectCompanies(companyEdit, []);

                    void SaveScaledPicture(string state)
                    {
                        form.PerformLayout();
                        Application.DoEvents();
                        CheckTableBounds(editor);
                        CheckLexwareEditorAlignment(exported, editor);
                        using var picture = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                        picture.Save(Path.Combine(output, $"dialog-scale{percent}-{state}.png"), ImageFormat.Png);
                    }
                }
                await page.SaveAndOfferRestartAsync(() => false, CancellationToken.None);
                Assert.AreEqual("", Field<TextEdit>(editor, "passwordEdit").Text);
                Assert.AreEqual("", Field<TextEdit>(editor, "clientKeyEdit").Text);
                var confirmations = 0;
                await page.SaveAndOfferRestartAsync(() => { confirmations++; return false; }, CancellationToken.None);
                Assert.AreEqual(0, confirmations, "Unchanged saved ciphertext must not cause another restart prompt.");
                await form.StopAsync(); form.Close();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = oldAppearance;
            if (string.IsNullOrEmpty(oldPalette)) UserLookAndFeel.Default.SetSkinStyle(oldSkin);
            else UserLookAndFeel.Default.SetSkinStyle(oldSkin, oldPalette);
        }
    }, configure: services =>
    {
        services.AddSingleton<LogWindowService>();
        services.AddSingleton<ILoggerProvider>(provider => new UiLogProvider(provider.GetRequiredService<LogWindowService>()));
    });

    private sealed class AccessTimeoutDouble() : Exception("synthetic-private-source"), IPluginCompanyFailure
    {
        public PluginCompanyFailure CompanyFailure => PluginCompanyFailure.Timeout;
    }
    private sealed class PreviewFactoryDouble(WawiCallPro.Interfaces.Directory.IBusinessDirectory source) : IPluginConnectionDirectoryFactory
    {
        public IPluginConnectionDirectory Create(ProConnectionConfiguration settings) => new PreviewLeaseDouble(source);
    }
    private sealed class PreviewLeaseDouble(WawiCallPro.Interfaces.Directory.IBusinessDirectory source) : IPluginConnectionDirectory
    {
        public WawiCallPro.Interfaces.Directory.IBusinessDirectory Directory => source;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

}
#endif
