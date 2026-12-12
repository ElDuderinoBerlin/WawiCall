using DevExpress.XtraBars.Navigation;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using WawiCallPro.Utilities.Operations;
using System.Reflection;
using System.Drawing.Imaging;
using WawiCallPro.Telephony.Sip;
using System.Runtime.CompilerServices;
using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraTab;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Quantarix.DevExpressExtensions.Controls;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Diagnostics;
using WawiCallPro.App.Views;
using WawiCallPro.Core.Threading;
using WawiCallPro.Database;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Common;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Utilities.Persistence;
using WawiCallPro.Interfaces.Plugins;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Plugin.Windows;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Diagnostics;
using WawiCallPro.Utilities.Hosting;
using WawiCallPro.Utilities.Security;
using WawiCallPro.Utilities.Plugins;

namespace WawiCallPro.App.Tests;

[TestClass, DoNotParallelize]
public sealed partial class AppShellTests
{
    [TestMethod]
    public Task AudioDeviceSettingsPreserveMissingEndpointsAndSaveOnlyStableIds() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var snapshot = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(snapshot.Options with { Devices = snapshot.Options.Devices with
            { CaptureDeviceId = "missing-capture", PlaybackDeviceId = "render-one", RingDeviceId = "missing-ring", PlaybackVolumePercent = 65 } }, snapshot);
        var catalog = new AudioCatalogDouble();
        using var settings = new FrmSettings(workspace); settings.ConfigureAudioDevices(catalog);
        var page = Field<SettingsPage>(settings, "settingsPage");
        settings.PrepareForBackgroundRun(); page.SettingsTabs.SelectedTabPage = Field<XtraTabPage>(page, "audioTab"); settings.Show();
        await page.ReloadAsync();
        var capture = Field<LookUpEdit>(page, "captureDeviceEdit"); var playback = Field<LookUpEdit>(page, "playbackDeviceEdit"); var ring = Field<LookUpEdit>(page, "ringDeviceEdit");
        Assert.AreEqual("missing-capture", capture.EditValue); Assert.Contains("nicht verfügbar", capture.Text);
        Assert.AreEqual("Lautsprecher eins", playback.Text); Assert.AreEqual("missing-ring", ring.EditValue);
        Assert.IsTrue(capture.Enabled);
        foreach (var editor in new[] { capture, playback, ring })
        {
            Assert.AreEqual(DevExpress.XtraEditors.Controls.SearchMode.OnlyInPopup, editor.Properties.SearchMode);
            Assert.AreEqual(DevExpress.XtraEditors.Controls.TextEditStyles.DisableTextEditor, editor.Properties.TextEditStyle);
        }
        Assert.IsFalse(capture.Properties.ShowHeader); Assert.IsFalse(capture.Properties.ShowFooter);
        Assert.AreEqual(1, capture.Properties.Columns.Count); Assert.AreEqual("Name", capture.Properties.Columns[0].FieldName);
        capture.EditValue = "capture-two"; playback.EditValue = "render-two"; ring.EditValue = "render-one";
        await page.SaveAsync(CancellationToken.None);
        var saved = await workspace.Settings.LoadAsync();
        Assert.AreEqual("capture-two", saved.Options.Devices.CaptureDeviceId); Assert.AreEqual("render-two", saved.Options.Devices.PlaybackDeviceId);
        Assert.AreEqual("render-one", saved.Options.Devices.RingDeviceId); Assert.AreEqual(65, saved.Options.Devices.PlaybackVolumePercent);
        Assert.IsNull(workspace.Configuration.Current.Options.Devices.CaptureDeviceId, "The running media configuration must remain the startup snapshot.");
        catalog.Result = new([], []); await page.ReloadAudioDevicesAsync();
        Assert.AreEqual("capture-two", capture.EditValue); Assert.Contains("nicht verfügbar", capture.Text);
        await page.SaveAsync(CancellationToken.None); Assert.AreEqual("capture-two", (await workspace.Settings.LoadAsync()).Options.Devices.CaptureDeviceId);
        capture.EditValue = playback.EditValue = ring.EditValue = ""; await page.SaveAsync(CancellationToken.None);
        var defaults = (await workspace.Settings.LoadAsync()).Options.Devices;
        Assert.IsNull(defaults.CaptureDeviceId); Assert.IsNull(defaults.PlaybackDeviceId); Assert.IsNull(defaults.RingDeviceId);
        await settings.StopAsync();
    });

    [TestMethod]
    public Task AudioDeviceReloadRetainsUnsavedChoicesOnFailureAndAllowsRetry() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var catalog = new AudioCatalogDouble();
        using var settings = new FrmSettings(workspace); settings.ConfigureAudioDevices(catalog);
        var page = Field<SettingsPage>(settings, "settingsPage"); await page.ReloadAsync();
        var capture = Field<LookUpEdit>(page, "captureDeviceEdit"); capture.EditValue = "capture-two";
        catalog.Read = _ => throw new InvalidOperationException("private-device-error"); await page.ReloadAudioDevicesAsync();
        Assert.AreEqual("capture-two", capture.EditValue); Assert.IsFalse(capture.Enabled);
        Assert.Contains("Zuordnungen bleiben erhalten", Field<LabelControl>(page, "audioStatus").Text);
        Assert.DoesNotContain("private-device-error", Field<LabelControl>(page, "audioStatus").Text);
        await page.SaveAsync(CancellationToken.None); Assert.AreEqual("capture-two", (await workspace.Settings.LoadAsync()).Options.Devices.CaptureDeviceId);
        catalog.Read = null; await page.ReloadAudioDevicesAsync(); Assert.IsTrue(capture.Enabled); Assert.AreEqual("capture-two", capture.EditValue);
        catalog.Result = new([new("duplicate", "A"), new("duplicate", "B")], []);
        await page.ReloadAudioDevicesAsync(); Assert.IsFalse(capture.Enabled); Assert.AreEqual("capture-two", capture.EditValue);
        await settings.StopAsync();
    });

    [TestMethod]
    public Task AudioDeviceReloadIsSingleFlightAndShutdownAwaitsIgnoringSources() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var catalog = new AudioCatalogDouble();
        using var settings = new FrmSettings(workspace); settings.ConfigureAudioDevices(catalog);
        var page = Field<SettingsPage>(settings, "settingsPage"); await page.ReloadAsync();
        var capture = Field<LookUpEdit>(page, "captureDeviceEdit"); capture.EditValue = "capture-one"; var oldSource = capture.Properties.DataSource;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken captured = default;
        catalog.Read = async token => { captured = token; entered.TrySetResult(); await release.Task; return new([], []); };
        var loading = page.ReloadAudioDevicesAsync(); await entered.Task;
        var duplicate = page.ReloadAudioDevicesAsync(); Assert.AreEqual(2, catalog.Reads);
        Assert.IsFalse(capture.Enabled);
        var stopping = settings.StopAsync(); Assert.IsTrue(captured.IsCancellationRequested); Assert.IsFalse(stopping.IsCompleted);
        release.SetResult(); await loading; await duplicate; await stopping;
        Assert.AreSame(oldSource, capture.Properties.DataSource); Assert.AreEqual("capture-one", capture.EditValue);
        Assert.IsFalse(capture.Enabled);
    });

    [TestMethod]
    public Task AudioDeviceCatalogFlowsFromMainWindowIntoCentralSettings() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var catalog = new AudioCatalogDouble();
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>(), new LogWindowService(), catalog);
        form.PrepareForBackgroundRun();
        using var settings = form.CreateSettingsDialog(); var page = Field<SettingsPage>(settings, "settingsPage");
        await page.ReloadAsync(); Assert.AreEqual(1, catalog.Reads); Assert.IsTrue(Field<LookUpEdit>(page, "captureDeviceEdit").Enabled);
        await settings.StopAsync();
    });

    [TestMethod]
    public Task AudioDeviceSettingsRenderAvailableMissingEmptyFailedAndSuppressedCatalogs() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var originalFont = WindowsFormsSettings.DefaultFont; var originalAppearance = AppearanceObject.DefaultFont;
        var originalSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName; var originalPalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        var output = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "audio-devices", workspace.Application.ProductLine); Directory.CreateDirectory(output);
        try
        {
            foreach (var state in new[] { "available", "missing", "empty", "failure", "suppressed" })
            foreach (var (width, height, fontSize, scale, skin) in new[] { (1220, 760, 10F, 1F, "Basic"), (680, 800, 16F, 1F, "Office 2019 Black"), (980, 760, 10F, 1.5F, "Basic") })
            {
                if (skin == "Basic") DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin, "Blue Dark"); else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize); WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                var catalog = new AudioCatalogDouble();
                if (state == "empty") catalog.Result = new([], []);
                if (state == "suppressed") catalog.Result = new([], [], true);
                if (state == "failure") catalog.Read = _ => throw new InvalidOperationException("private-render-device-error");
                using var settings = new FrmSettings(workspace); settings.PrepareForBackgroundRun(); settings.Font = font; settings.ConfigureAudioDevices(catalog);
                settings.ClientSize = new(width, height); settings.Show();
                var page = Field<SettingsPage>(settings, "settingsPage"); await page.ReloadAsync();
                if (state is "missing" or "available")
                {
                    var snapshot = await workspace.Settings.LoadAsync(); page.Apply(snapshot with { Options = snapshot.Options with { Devices = new()
                        { CaptureDeviceId = state == "missing" ? "missing-capture" : "capture-one", PlaybackDeviceId = "render-one", RingDeviceId = "render-two" } } });
                }
                page.SettingsTabs.SelectedTabPage = Field<XtraTabPage>(page, "audioTab");
                settings.MinimumSize = Size.Empty; settings.ClientSize = new(width, height);
                if (scale != 1F) settings.Scale(new SizeF(scale, scale)); settings.PerformLayout(); Application.DoEvents();
                CheckTableBounds(settings);
                var audioLayout = Field<TableLayoutPanel>(page, "audioLayout");
                Assert.AreEqual(Field<LookUpEdit>(page, "captureDeviceEdit").Left, Field<LookUpEdit>(page, "windowsRingtoneEdit").Left);
                Assert.IsLessThanOrEqualTo(audioLayout.MaximumSize.Width, audioLayout.Width);
                Assert.IsFalse(Field<TableLayoutPanel>(page, "audioLayout").AutoScroll);
                Assert.IsTrue(Field<LabelControl>(page, "audioStatus").Bottom <= Field<TableLayoutPanel>(page, "audioLayout").ClientSize.Height);
                using var shot = UiAudit.Capture(settings); shot.Save(Path.Combine(output, $"audio-{state}-{width}-{fontSize:0}-{scale:0.0}-{skin}.png"), ImageFormat.Png);
                if (state == "available")
                {
                    Field<XtraTabControl>(page, "audioPages").SelectedTabPage = Field<XtraTabPage>(page, "audioLevelsTab");
                    settings.PerformLayout(); Application.DoEvents(); CheckTableBounds(settings);
                    using var levels = UiAudit.Capture(settings); levels.Save(Path.Combine(output, $"levels-{width}-{fontSize:0}-{scale:0.0}-{skin}.png"), ImageFormat.Png);
                }
                await settings.StopAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = originalFont; AppearanceObject.DefaultFont = originalAppearance;
            if (string.IsNullOrEmpty(originalPalette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(originalSkin); else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(originalSkin, originalPalette);
        }
    });

    private sealed class AudioCatalogDouble : IAudioDeviceCatalog
    {
        internal AudioDeviceCatalog Result = new([new("capture-one", "Mikrofon eins"), new("capture-two", "Mikrofon zwei")],
            [new("render-one", "Lautsprecher eins"), new("render-two", "Headset zwei")]);
        internal Func<CancellationToken, Task<AudioDeviceCatalog>>? Read;
        internal int Reads;
        public Task<AudioDeviceCatalog> ReadAsync(CancellationToken cancellationToken = default)
        { Reads++; return Read?.Invoke(cancellationToken) ?? Task.FromResult(Result); }
    }

    [TestMethod]
    public Task HistoryNotesKeepPerCallDraftsAcrossFocusAndSaveWhenFilteredOut() => RunStaAsync(async () =>
    {
        var history = new HistoryNotesDouble();
        var log = new LogWindowService();
        using var page = new HistoryPage(history, new CallNotesSessionFactory(history), log); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click");
        var editor = Field<MemoEdit>(page, "noteEdit");
        await FocusHistoryCallAsync(page, history.Calls[0].Id); editor.Text = "Entwurf eins · Ä 电话";
        await FocusHistoryCallAsync(page, history.Calls[1].Id); Assert.AreEqual("", editor.Text); editor.Text = "Entwurf zwei";
        await FocusHistoryCallAsync(page, history.Calls[0].Id); Assert.AreEqual("Entwurf eins · Ä 电话", editor.Text);
        await InvokeActionAsync(page, "Refresh_Click");
        Assert.AreEqual(history.Calls[0].Id, Field<Guid?>(page, "_selected")); Assert.AreEqual("Entwurf eins · Ä 电话", editor.Text);
        Field<DateEdit>(page, "fromEdit").DateTime = DateTime.Today.AddDays(-10);
        Field<DateEdit>(page, "toEdit").DateTime = DateTime.Today.AddDays(-5);
        await InvokeActionAsync(page, "Refresh_Click");
        Assert.AreEqual(0, Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "view").DataRowCount);
        Assert.IsTrue(editor.Properties.ReadOnly);
        Assert.AreEqual("Entwurf eins · Ä 电话", history.Stored.Values.Single(note => note.CallId == history.Calls[0].Id).Text);
        Assert.AreEqual("Entwurf zwei", history.Stored.Values.Single(note => note.CallId == history.Calls[1].Id).Text);
        Assert.IsFalse(page.HasUnsavedNotes);
        await page.StopAsync();
    });

    [TestMethod]
    public Task HistoryNotesRetryALostAcknowledgementWithOneStableNoteId() => RunStaAsync(async () =>
    {
        var history = new HistoryNotesDouble { LoseAcknowledgement = true };
        using var page = new HistoryPage(history, new CallNotesSessionFactory(history)); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click");
        var callId = Field<Guid?>(page, "_selected")!.Value; var editor = Field<MemoEdit>(page, "noteEdit");
        editor.Text = "Einmal speichern"; await InvokeActionAsync(page, "SaveNote_Click");
        Assert.AreEqual("Einmal speichern", editor.Text); Assert.IsTrue(page.HasUnsavedNotes);
        Assert.Contains("Entwurf bleibt erhalten", Field<LabelControl>(page, "statusLabel").Text);
        Assert.DoesNotContain("private-history-error", Field<LabelControl>(page, "statusLabel").Text);
        await InvokeActionAsync(page, "SaveNote_Click");
        Assert.AreEqual(2, history.Attempts.Count); Assert.AreEqual(history.Attempts[0], history.Attempts[1]);
        Assert.AreEqual(1, history.Stored.Count); Assert.AreEqual(callId, history.Stored.Values.Single().CallId);
        Assert.AreEqual("", editor.Text); Assert.IsFalse(page.HasUnsavedNotes);
        await page.StopAsync();
    });

    [TestMethod]
    public Task HistoryNotesLateSaveKeepsItsCallAndLoadsTheNewFocusedDraft() => RunStaAsync(async () =>
    {
        var history = new HistoryNotesDouble();
        using var page = new HistoryPage(history, new CallNotesSessionFactory(history)); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click");
        var editor = Field<MemoEdit>(page, "noteEdit");
        await FocusHistoryCallAsync(page, history.Calls[1].Id); editor.Text = "Entwurf im zweiten Gespräch";
        await FocusHistoryCallAsync(page, history.Calls[0].Id); editor.Text = "Notiz im ersten Gespräch";
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        history.BeforeSave = async _ => { entered.TrySetResult(); await release.Task; };
        var saving = InvokeActionAsync(page, "SaveNote_Click"); await entered.Task;
        Assert.IsTrue(editor.Properties.ReadOnly); Assert.IsFalse(Field<SimpleButton>(page, "saveNoteButton").Enabled);
        var duplicate = InvokeActionAsync(page, "SaveNote_Click");
        var view = Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "view");
        view.FocusedRowHandle = view.LocateByValue("Id", history.Calls[1].Id);
        release.SetResult(); await saving; await duplicate;
        Assert.AreEqual(history.Calls[0].Id, history.Stored.Values.Single().CallId); Assert.AreEqual(1, history.Attempts.Count);
        Assert.AreEqual(history.Calls[1].Id, Field<Guid?>(page, "_selected")); Assert.AreEqual("Entwurf im zweiten Gespräch", editor.Text);
        await page.StopAsync();
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task HistoryNotesShutdownSavesDuringLoadOrInFlightSave(bool saving) => RunStaAsync(async () =>
    {
        var history = new HistoryNotesDouble();
        using var page = new HistoryPage(history, new CallNotesSessionFactory(history)); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click"); var editor = Field<MemoEdit>(page, "noteEdit"); editor.Text = "Entwurf bei Abbruch";
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); CancellationToken captured = default;
        async Task Block(CancellationToken token) { captured = token; entered.TrySetResult(); await release.Task; }
        if (saving) history.BeforeSave = Block; else history.BeforeRead = Block;
        var pending = InvokeActionAsync(page, saving ? "SaveNote_Click" : "Refresh_Click"); await entered.Task;
        var stop = page.StopAsync(); Assert.AreEqual(!saving, captured.IsCancellationRequested);
        Assert.IsTrue(editor.Properties.ReadOnly); release.SetResult(); await stop; await pending;
        Assert.IsFalse(page.HasUnsavedNotes);
        Assert.AreEqual("Entwurf bei Abbruch", history.Stored.Values.Single().Text);
        Assert.IsFalse(Field<SimpleButton>(page, "saveNoteButton").Enabled);
    });

    [TestMethod]
    [DataRow("shutdown")]
    [DataRow("plugin")]
    [DataRow("document")]
    public Task HistoryNotesSaveOnDocumentShutdownAndPluginSwitch(string action) => WithWorkspace(async (workspace, services, plugin) =>
    {
        await workspace.Database.CreateAndMigrateAsync(); var call = await CreateWorkspaceCallAsync(services);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); form.Navigate("history");
        var page = (HistoryPage)form.GetActiveDocumentView()!; await InvokeActionAsync(page, "Refresh_Click");
        var editor = Field<MemoEdit>(page, "noteEdit"); editor.Text = "Historienentwurf schützt Schließen";
        form.EnsureViewsCanClose();
        if (action == "shutdown")
            await form.PrepareToCloseAsync();
        else if (action == "plugin")
        {
            await (Task)typeof(MainForm).GetMethod("PreparePluginSwitchAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null)!;
            await WaitForDialStateAsync(() => !page.HasUnsavedNotes);
        }
        else
        {
            var document = Field<DevExpress.XtraBars.Docking2010.Views.Tabbed.TabbedView>(form, "tabbedView").ActiveDocument;
            await (Task)typeof(MainForm).GetMethod("CloseDocumentAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, [document])!;
            Assert.IsTrue(page.IsDisposed);
        }
        Assert.AreEqual("Historienentwurf schützt Schließen", (await workspace.History.GetCallAsync(call.Id))!.Notes.Single().Text);
    });

    private static async Task FocusHistoryCallAsync(HistoryPage page, Guid callId)
    {
        var view = Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "view");
        view.FocusedRowHandle = view.LocateByValue("Id", callId); await WaitForOperationAsync(page);
    }

    [TestMethod]
    public Task HistoryNotesFreezeBeforeApplicationShutdownAwaitsOtherWork() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await workspace.Database.CreateAndMigrateAsync(); await CreateWorkspaceCallAsync(services);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); form.Navigate("history");
        var history = (HistoryPage)form.GetActiveDocumentView()!; await InvokeActionAsync(history, "Refresh_Click");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = Field<PageOperation>(form, "_operation").RunAsync(_ => release.Task);
        var closing = form.PrepareToCloseAsync();
        try
        {
            Assert.IsFalse(closing.IsCompleted); Assert.IsTrue(Field<MemoEdit>(history, "noteEdit").Properties.ReadOnly);
            Field<MemoEdit>(history, "noteEdit").Text = "Kein neuer Entwurf nach der Schließprüfung";
            Assert.IsFalse(history.HasUnsavedNotes);
        }
        finally { release.TrySetResult(); await closing; await pending; }
    });

    [TestMethod]
    public Task HistoryNotesRenderEmptyDraftFailureAndSavedStatesWithoutVisibleWindows() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var originalFont = WindowsFormsSettings.DefaultFont; var originalAppearance = AppearanceObject.DefaultFont;
        var originalSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var originalPalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        var line = ApplicationDescriptor.FromAssembly(typeof(MainForm).Assembly).ProductLine;
        var output = Path.Combine(".artifacts", "history-notes", line); Directory.CreateDirectory(output);
        try
        {
            foreach (var state in new[] { "empty", "draft", "failure", "saved" })
            foreach (var (width, fontSize, scale, skin) in new[] { (900, 10F, 1F, "Basic"), (640, 16F, 1F, "Office 2019 Black"), (900, 10F, 1.5F, "Basic") })
            {
                if (skin == "Basic") DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin, "Blue Dark");
                else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize); WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                var history = new HistoryNotesDouble { Empty = state == "empty", LoseAcknowledgement = state == "failure" };
                foreach (var call in history.Calls) history.Parties[call.Id] = HistoryParties();
                using var page = new HistoryPage(history, new CallNotesSessionFactory(history)) { Font = font, Size = new(width, 560) };
                using var host = new MainForm(); host.PrepareForBackgroundRun(); host.Font = font; host.MinimumSize = Size.Empty;
                host.Controls.Add(page); page.BringToFront(); host.ClientSize = new(width, 560); host.Show();
                page.Size = new(width, 560);
                CreateHandles(page); if (scale != 1F) page.Scale(new SizeF(scale, scale));
                await InvokeActionAsync(page, "Refresh_Click");
                if (state != "empty") Field<MemoEdit>(page, "noteEdit").Text = "Historiennotiz · Ä 电话\r\nEin Entwurf bleibt dem gewählten Gespräch zugeordnet.";
                if (state is "failure" or "saved") await InvokeActionAsync(page, "SaveNote_Click");
                if (state is "empty" or "draft")
                {
                    page.PerformLayout(); Application.DoEvents(); CheckTableBounds(page);
                    using var calls = new Bitmap(page.Width, page.Height);
                    page.DrawToBitmap(calls, page.ClientRectangle);
                    calls.Save(Path.Combine(output, $"history-calls-{state}-{width}-{fontSize:0}-{scale:0.0}-{skin}.png"), ImageFormat.Png);
                }
                Field<XtraTabControl>(page, "historyTabs").SelectedTabPage = Field<XtraTabPage>(page, "notesTab");
                page.PerformLayout(); Application.DoEvents(); CheckTableBounds(page);
                Assert.IsFalse(host.ShowInTaskbar); Assert.AreEqual(0D, host.Opacity);
                using var shot = new Bitmap(page.Width, page.Height); page.DrawToBitmap(shot, new Rectangle(Point.Empty, page.Size));
                shot.Save(Path.Combine(output, $"history-notes-{state}-{width}-{fontSize:0}-{scale:0.0}-{skin}.png"), ImageFormat.Png);
                await page.StopAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = originalFont; AppearanceObject.DefaultFont = originalAppearance;
            if (string.IsNullOrEmpty(originalPalette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(originalSkin);
            else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(originalSkin, originalPalette);
        }
    });

    [TestMethod]
    public Task HistoryContextKeepsHistoricalPartiesSeparateAndPreservesTextSelectionWhileTyping() => RunStaAsync(async () =>
    {
        var history = new HistoryNotesDouble();
        history.Parties[history.Calls[0].Id] = HistoryParties();
        using var page = new HistoryPage(history, new CallNotesSessionFactory(history)) { Size = new(900, 560) };
        using var host = new MainForm(); host.PrepareForBackgroundRun(); host.Controls.Add(page); host.Show();
        Field<XtraTabControl>(page, "historyTabs").SelectedTabPage = Field<XtraTabPage>(page, "notesTab"); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click"); await FocusHistoryCallAsync(page, history.Calls[0].Id);
        var details = Field<MemoEdit>(page, "detailsEdit"); var text = details.Text;
        Assert.Contains("Ausgewählt: Kunde 100 · Historischer Kunde · Historischer Mandant · Lexware Pro", text);
        Assert.Contains("Weiterer Treffer: Lieferantenkontakt · Weiterer Kontakt · Zweiter Mandant · Financial Office", text);
        Assert.IsTrue(text.IndexOf("Ausgewählt:", StringComparison.Ordinal) < text.IndexOf("Weiterer Treffer:", StringComparison.Ordinal));
        Assert.DoesNotContain("installation-private", text); Assert.DoesNotContain("opaque-party-id", text);
        details.SelectionStart = text.IndexOf("Historischer Kunde", StringComparison.Ordinal); details.SelectionLength = "Historischer Kunde".Length;
        Assert.AreEqual("Historischer Kunde", details.SelectedText);
        Field<MemoEdit>(page, "noteEdit").Text = "Neuer Entwurf";
        Assert.AreEqual("Historischer Kunde", details.SelectedText); Assert.AreEqual(text, details.Text);
        await FocusHistoryCallAsync(page, history.Calls[1].Id);
        Assert.DoesNotContain("Historischer Kunde", details.Text); Assert.Contains("Keine Geschäftspartnerzuordnung gespeichert", details.Text);
        await FocusHistoryCallAsync(page, history.Calls[0].Id);
        Assert.AreEqual("Neuer Entwurf", Field<MemoEdit>(page, "noteEdit").Text);
        await InvokeActionAsync(page, "SaveNote_Click"); Assert.Contains("Neuer Entwurf", details.Text); Assert.Contains("Historischer Kunde", details.Text);
        await page.StopAsync();
    });

    [TestMethod]
    [DataRow(CallEndReason.Missed, "Verpasst")]
    [DataRow(CallEndReason.Rejected, "Abgelehnt")]
    [DataRow(CallEndReason.Busy, "Besetzt")]
    [DataRow(CallEndReason.Cancelled, "Abgebrochen")]
    [DataRow(CallEndReason.Interrupted, "Unterbrochen")]
    [DataRow(CallEndReason.Transferred, "Weitergeleitet")]
    public Task HistoryContextShowsTerminalReasonWithWithheldNumberAndLegacyCompany(CallEndReason reason, string label) => RunStaAsync(async () =>
    {
        var history = new HistoryNotesDouble();
        history.Calls[0] = history.Calls[0] with { EndReason = reason, RemoteAddress = new(NumberPresentation.Withheld), EndedAtUtc = DateTimeOffset.UtcNow };
        history.Parties[history.Calls[0].Id] = [HistoryParties()[0] with { CompanyDisplayName = null }];
        using var page = new HistoryPage(history, new CallNotesSessionFactory(history)); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click"); await FocusHistoryCallAsync(page, history.Calls[0].Id);
        var grid = Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "view");
        Assert.AreEqual(label, grid.GetFocusedRowCellValue("Zustand")); Assert.AreEqual("Unterdrückt", grid.GetFocusedRowCellValue("Rufnummer"));
        var text = Field<MemoEdit>(page, "detailsEdit").Text;
        Assert.Contains("Gesprächsende: " + label, text); Assert.Contains("Unterdrückt", text);
        Assert.Contains("Mandantenname nicht gespeichert", text); Assert.DoesNotContain("installation-private", text);
        Assert.Contains("Nicht angenommen", text); await page.StopAsync();
    });

    [TestMethod]
    public Task HistoryContextLoadsStoredNamesWithoutLexwareAccess() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services); var call = await CreateWorkspaceCallAsync(services);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var chosen = workspace.CallerDecisions.Choose(decision, decision.Groups[1].Candidates.First().Party);
        var stored = await workspace.CallAssociations.SaveAsync(call.Id, chosen);
        var selected = stored.Parties.Single(party => party.IsSelected);
        ((TestRuntime)workspace.Plugins).BusinessAvailable = false;
        var directory = (TestDirectory)workspace.Directory;
        directory.ReadParty = (_, _) => throw new InvalidOperationException("No live party lookup allowed.");
        using var page = new HistoryPage(workspace.History, workspace.CallNotes); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click");
        var text = Field<MemoEdit>(page, "detailsEdit").Text;
        Assert.Contains(selected.DisplayName, text); Assert.Contains(selected.CompanyDisplayName!, text);
        foreach (var party in stored.Parties) Assert.Contains(party.DisplayName, text);
        await page.StopAsync();
    });

    [TestMethod]
    public Task HistoryContextRejectsInvalidSnapshotsWithoutReplacingPreviousContextOrDraft() => RunStaAsync(async () =>
    {
        var history = new NotesHistory(CommandCall()); var parties = HistoryParties();
        history.Read = _ => Task.FromResult<CallHistory?>(new() { Call = history.Call, Parties = parties });
        using var session = new CallNotesSessionFactory(history).Create(history.Call.Id);
        await session.LoadAsync(); session.SetDraft("Erhalten");
        foreach (var invalid in new[]
        {
            new CallHistory { Call = history.Call, Parties = default },
            new CallHistory { Call = history.Call, Parties = [null!] },
            new CallHistory { Call = history.Call, Parties = [parties[0] with { Party = null! }] },
            new CallHistory { Call = history.Call, Notes = default }
        })
        {
            history.Read = _ => Task.FromResult<CallHistory?>(invalid); await session.LoadAsync();
            Assert.AreEqual(parties, session.StoredParties); Assert.AreSame(history.Call, session.StoredCall);
            Assert.AreEqual("Erhalten", session.Draft); Assert.DoesNotContain("Unexpected", session.Status);
        }
        await session.StopAsync();
    });

    private static ImmutableArray<CallPartySnapshot> HistoryParties() =>
    [
        new(new(new(LexwareProductLine.Pro, "installation-private", "01"), PartyKind.Customer, "opaque-party-id"), "Historischer Kunde", "100", true)
            { CompanyDisplayName = "Historischer Mandant" },
        new(new(new(LexwareProductLine.FinOffice, "installation-private", "01"), PartyKind.SupplierContact, "opaque-party-id", "owner-private"), "Weiterer Kontakt", null, false)
            { CompanyDisplayName = "Zweiter Mandant" }
    ];

    private sealed class HistoryNotesDouble : ICallHistoryService
    {
        internal readonly CallSnapshot[] Calls = [CommandCall() with { Id = Guid.NewGuid(), State = CallState.Ended }, CommandCall() with { Id = Guid.NewGuid(), State = CallState.Ended }];
        internal readonly Dictionary<Guid, CallNote> Stored = [];
        internal readonly Dictionary<Guid, ImmutableArray<CallPartySnapshot>> Parties = [];
        internal readonly List<Guid> Attempts = [];
        internal bool LoseAcknowledgement;
        internal bool Empty;
        internal Func<CancellationToken, Task>? BeforeSave;
        internal Func<CancellationToken, Task>? BeforeRead;
        public Task<Page<CallSnapshot>> GetCallsAsync(CallHistoryQuery query, CancellationToken cancellationToken = default)
        {
            var calls = Calls.Where(call => !Empty && (query.StartedFromUtc is null || call.StartedAtUtc >= query.StartedFromUtc)
                && (query.StartedToUtc is null || call.StartedAtUtc < query.StartedToUtc)).ToArray();
            return Task.FromResult(new Page<CallSnapshot>(calls.Skip(query.Page.Offset).Take(query.Page.Limit).ToImmutableArray(), false));
        }
        public async Task<CallHistory?> GetCallAsync(Guid callId, CancellationToken cancellationToken = default)
        {
            if (BeforeRead is not null) await BeforeRead(cancellationToken);
            return new CallHistory { Call = Calls.Single(call => call.Id == callId), Notes = Stored.Values.Where(note => note.CallId == callId).ToImmutableArray(),
                Parties = Parties.GetValueOrDefault(callId, []) };
        }
        public async Task<CallNote> SaveNoteAsync(Guid callId, Guid noteId, string text, CancellationToken cancellationToken = default)
        {
            Attempts.Add(noteId); if (BeforeSave is not null) await BeforeSave(cancellationToken);
            var now = DateTimeOffset.UtcNow; var note = new CallNote(noteId, callId, text, now, now); Stored[noteId] = note;
            if (LoseAcknowledgement) { LoseAcknowledgement = false; throw new InvalidOperationException("private-history-error"); }
            return note;
        }
    }

    [TestMethod]
    public Task GlobalHotkeysRestoreOpenOneDialAndFollowHandleLifetime() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var backend = new HotkeyBackendDouble();
        var factory = new AppHotkeyFactory(backend, new(false), Microsoft.Extensions.Logging.Abstractions.NullLogger<AppHotkeyFactory>.Instance);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.ConfigureHotkeys(factory, new() { ShowWindowHotkey = "F6", DialHotkey = "Ctrl+Alt+F4" });
        Assert.AreEqual(0, backend.Registered.Count);
        form.Show(); Application.DoEvents(); Assert.AreEqual(2, backend.Registered.Count);
        form.WindowState = FormWindowState.Maximized; form.MoveToTray();
        DispatchHotkey(form, backend.Registered[0].Id, (int)Keys.F6, modifiers: 0);
        Assert.IsTrue(form.Visible); Assert.AreEqual(FormWindowState.Maximized, form.WindowState);
        DispatchHotkey(form, backend.Registered[1].Id, backend.Registered[1].Key);
        DispatchHotkey(form, backend.Registered[1].Id, backend.Registered[1].Key);
        Assert.AreEqual(1, form.PhoneWindows<FrmDial>().Count());
        Assert.AreEqual(0, workspace.Telephony!.GetCalls().Length, "A shortcut opens the editor without starting a call.");
        foreach (var dial in form.PhoneWindows<FrmDial>().ToArray()) { await dial.StopAsync(); dial.Close(); }
        await WaitForDialStateAsync(() => !form.PhoneWindows<FrmDial>().Any());
        typeof(Control).GetMethod("RecreateHandle", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null);
        Assert.AreEqual(2, backend.Unregistered.Count); Assert.AreEqual(4, backend.Registered.Count);
        form.MoveToTray(); DispatchHotkey(form, backend.Registered[0].Id, (int)Keys.F6, modifiers: 0);
        Assert.IsFalse(form.Visible, "A queued message from the previous handle registration must be ignored.");
        DispatchHotkey(form, backend.Registered[2].Id, (int)Keys.F6, modifiers: 0); Assert.IsTrue(form.Visible);
        await form.PrepareToCloseAsync();
        DispatchHotkey(form, backend.Registered[3].Id, backend.Registered[3].Key);
        Assert.AreEqual(0, form.PhoneWindows<FrmDial>().Count());
        form.Dispose(); Assert.AreEqual(4, backend.Unregistered.Count);
    });

    [TestMethod]
    public Task GlobalHistoryAndCallerLookupUseTheExistingWindows() => WithWorkspace(async (workspace, services, _) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.Show();
        form.MoveToTray();
        form.ExecuteHotkey(AppHotkeyAction.OpenCallerLookup, IntPtr.Zero);
        Assert.IsFalse(form.Visible, "Without a call the shortcut leaves the foreground alone.");
        form.ExecuteHotkey(AppHotkeyAction.OpenHistory, IntPtr.Zero);
        Assert.IsTrue(form.Visible);
        Assert.IsInstanceOfType<HistoryPage>(form.GetActiveDocumentView());
        var history = form.GetActiveDocumentView();
        form.ExecuteHotkey(AppHotkeyAction.OpenHistory, form.Handle);
        Assert.IsInstanceOfType<HomeDashboard>(form.GetActiveDocumentView());
        form.ExecuteHotkey(AppHotkeyAction.OpenHistory, form.Handle);
        Assert.AreSame(history, form.GetActiveDocumentView());
        var call = (await CreateWorkspaceCallAsync(services)) with { Revision = 1, State = CallState.Ringing };
        await form.ObserveCallAsync(call);
        var dialog = form.PhoneWindows<FrmCallerLookup>().Single();
        dialog.WindowState = FormWindowState.Minimized;
        form.MoveToTray();
        form.ExecuteHotkey(AppHotkeyAction.OpenCallerLookup, IntPtr.Zero);
        Assert.AreSame(dialog, form.PhoneWindows<FrmCallerLookup>().Single());
        Assert.IsTrue(dialog.Visible);
        Assert.AreEqual(FormWindowState.Normal, dialog.WindowState);
        form.ExecuteHotkey(AppHotkeyAction.OpenCallerLookup, dialog.Handle);
        Assert.AreEqual(FormWindowState.Minimized, dialog.WindowState);
        form.ExecuteHotkey(AppHotkeyAction.OpenCallerLookup, IntPtr.Zero);
        Assert.IsTrue(dialog.Visible);
        Assert.AreEqual(call.Id, dialog.CallId);
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task CallerDialogShortcutsRespectCallStateAndOpenNotes() => WithWorkspace(async (workspace, _, _) =>
    {
        var call = CommandCall() with { Direction = CallDirection.Incoming, State = CallState.Ringing };
        var service = new CommandTelephony { Current = call };
        using var dialog = new FrmCallerLookup(workspace, null);
        dialog.PrepareForBackgroundRun();
        using var notes = workspace.CallNotes.Create(call.Id);
        dialog.BindCall(call, (_, _) => Task.CompletedTask);
        dialog.BindNotes(notes);
        var controls = Field<CallControlPanel>(dialog, "callControls");
        controls.Bind(service, call);
        dialog.Show();
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.H));
        Assert.IsEmpty(service.Commands);
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.L));
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.B, repeat: true));
        Assert.IsEmpty(service.Commands);
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.B));
        Assert.AreEqual(("Reject", call.Id), service.Commands.Single());
        service.Commands.Clear();
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.A));
        Assert.AreEqual(("Answer", call.Id), service.Commands.Single());
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.N));
        Assert.AreSame(Field<XtraTabPage>(dialog.Page, "notesTab"), Field<XtraTabControl>(dialog.Page, "tabs").SelectedTabPage);
        var callerActions = Field<TableLayoutPanel>(dialog.Page, "actions");
        Assert.IsTrue(callerActions.Visible);
        Assert.IsFalse(callerActions.Enabled);
        service.Current = call with { Revision = call.Revision + 1, State = CallState.Connected };
        dialog.ObserveCall(service.Current);
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.B));
        Assert.IsTrue(controls.TryCallShortcut(Keys.Alt | Keys.L, canExecute: false));
        Assert.HasCount(1, service.Commands);
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.H));
        Assert.AreEqual(("Hold", call.Id), service.Commands.Last());
        service.Current = call with { Revision = call.Revision + 2, State = CallState.Held };
        dialog.ObserveCall(service.Current);
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.H));
        Assert.AreEqual(("Resume", call.Id), service.Commands.Last());
        Assert.IsTrue(dialog.Page.IsEditingText);
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.L));
        Assert.AreEqual(("Resume", call.Id), service.Commands.Last());
        Field<SimpleButton>(controls, "endButton").Focus();
        Assert.IsTrue(SendShortcut(dialog, Keys.Alt | Keys.L));
        Assert.AreEqual(("HangUp", call.Id), service.Commands.Last());
        await dialog.StopAsync();
    });

    private static bool SendShortcut(Control control, Keys key, bool repeat = false)
    {
        var message = Message.Create(control.Handle, 0x0100, new IntPtr((int)(key & Keys.KeyCode)),
            new IntPtr(repeat ? 0x40000001 : 1));
        return (bool)control.GetType().GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(control, [message, key])!;
    }

    [TestMethod]
    public Task HistoryShortcutsFindDetailsAndLog() => WithWorkspace(async (workspace, services, _) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.Show();
        form.Navigate("history");
        var history = (HistoryPage)form.GetActiveDocumentView()!;
        Assert.IsFalse(history.OpenSelectedDetails());
        Assert.IsTrue(SendShortcut(history, Keys.Control | Keys.F));
        var gridView = Field<DevExpress.XtraGrid.Views.Grid.GridView>(history, "view");
        Assert.IsTrue(gridView.IsFindPanelVisible);
        var call = await CreateWorkspaceCallAsync(services);
        await history.ShowCallAsync(call.Id, CancellationToken.None);
        var grid = Field<DevExpress.XtraGrid.GridControl>(history, "grid");
        grid.Focus();
        Assert.IsTrue(SendShortcut(history, Keys.Enter));
        var tabs = Field<XtraTabControl>(history, "historyTabs");
        Assert.AreSame(Field<XtraTabPage>(history, "notesTab"), tabs.SelectedTabPage);
        Assert.IsTrue(SendShortcut(history, Keys.Control | Keys.F));
        Assert.AreSame(Field<XtraTabPage>(history, "callsTab"), tabs.SelectedTabPage);
        Assert.IsTrue(gridView.IsFindPanelVisible);
        var log = Field<DevExpress.XtraBars.Docking.DockPanel>(form, "outputDock");
        log.Hide();
        Assert.IsTrue(SendShortcut(form, Keys.Control | Keys.Shift | Keys.L));
        Assert.AreEqual(DevExpress.XtraBars.Docking.DockVisibility.Visible, log.Visibility);
        Assert.IsTrue(SendShortcut(form, Keys.Control | Keys.Shift | Keys.L, repeat: true));
        Assert.AreEqual(DevExpress.XtraBars.Docking.DockVisibility.Visible, log.Visibility);
        Assert.IsTrue(SendShortcut(form, Keys.Control | Keys.Shift | Keys.L));
        Assert.AreEqual(DevExpress.XtraBars.Docking.DockVisibility.Hidden, log.Visibility);
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task HistoryCallbackOnlyPrefillsTheDialDialog() => WithWorkspace(async (workspace, services, _) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.Show();
        form.Navigate("history");
        var history = (HistoryPage)form.GetActiveDocumentView()!;
        history.PrepareSelectedCallback();
        Assert.IsEmpty(form.PhoneWindows<FrmDial>());
        var call = await CreateWorkspaceCallAsync(services);
        await history.ShowCallAsync(call.Id, CancellationToken.None);
        var grid = Field<DevExpress.XtraGrid.GridControl>(history, "grid");
        grid.Focus();
        Assert.IsTrue(SendShortcut(history, Keys.Control | Keys.R, repeat: true));
        Assert.IsEmpty(form.PhoneWindows<FrmDial>());
        Assert.IsTrue(SendShortcut(history, Keys.Control | Keys.R));
        var dialog = form.PhoneWindows<FrmDial>().Single();
        Assert.AreEqual(call.RemoteAddress.E164 ?? call.RemoteAddress.OriginalValue,
            Field<TextEdit>(dialog, "destinationEdit").Text);
        history.PrepareSelectedCallback();
        Assert.AreSame(dialog, form.PhoneWindows<FrmDial>().Single());
        Assert.IsNull(dialog.CallId);
        Assert.IsEmpty(workspace.Telephony!.GetCalls());
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task GlobalHotkeysToggleOnlyTheForegroundTarget() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.Show();

        form.ExecuteHotkey(AppHotkeyAction.ShowWindow, IntPtr.Zero);
        Assert.IsTrue(form.Visible);
        form.ExecuteHotkey(AppHotkeyAction.ShowWindow, form.Handle);
        Assert.IsTrue(form.Visible);
        Assert.AreEqual(FormWindowState.Minimized, form.WindowState);
        form.ExecuteHotkey(AppHotkeyAction.OpenDial, IntPtr.Zero);
        var dial = form.PhoneWindows<FrmDial>().Single();
        Assert.IsTrue(form.Visible);
        Assert.IsTrue(dial.Visible);
        form.ExecuteHotkey(AppHotkeyAction.OpenDial, form.Handle);
        Assert.AreSame(dial, form.PhoneWindows<FrmDial>().Single());
        form.ExecuteHotkey(AppHotkeyAction.OpenDial, dial.Handle);
        await WaitForDialStateAsync(() => dial.IsDisposed);
        Assert.IsTrue(form.Visible);
        Assert.AreEqual(0, workspace.Telephony!.GetCalls().Length);
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task GlobalHotkeysRespectModalDialogsAndLexwareAvailability() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var backend = new HotkeyBackendDouble();
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show();
        form.ConfigureHotkeys(new AppHotkeyFactory(backend, new(false), Microsoft.Extensions.Logging.Abstractions.NullLogger<AppHotkeyFactory>.Instance),
            new() { ShowWindowHotkey = "Ctrl+Alt+F3", DialHotkey = "Ctrl+Alt+F4" });
        using var modal = new FrmCallerLookup(); modal.PrepareForBackgroundRun(); Exception? failure = null;
        modal.Shown += (_, _) =>
        {
            try
            {
                DispatchHotkey(form, backend.Registered[1].Id, backend.Registered[1].Key);
                Assert.AreSame(modal, form.RestoreFromTray()); Assert.AreEqual(0, form.PhoneWindows<FrmDial>().Count());
            }
            catch (Exception exception) { failure = exception; }
            finally { modal.Close(); }
        };
        modal.ShowDialog(form); if (failure is not null) throw failure;
        // The designer-only host has no available business directory and must not bypass the dial action guard.
        using var unavailable = new MainForm(); unavailable.PrepareForBackgroundRun(); unavailable.Show();
        var blockedBackend = new HotkeyBackendDouble();
        unavailable.ConfigureHotkeys(new AppHotkeyFactory(blockedBackend, new(false), Microsoft.Extensions.Logging.Abstractions.NullLogger<AppHotkeyFactory>.Instance),
            new() { DialHotkey = "Ctrl+Alt+F4" });
        DispatchHotkey(unavailable, blockedBackend.Registered[0].Id, blockedBackend.Registered[0].Key);
        Assert.AreEqual(0, unavailable.PhoneWindows<FrmDial>().Count());
        await unavailable.PrepareToCloseAsync(); await form.PrepareToCloseAsync();
    });

    private static void DispatchHotkey(MainForm form, int id, int key) => DispatchHotkey(form, id, key, modifiers: 3);

    private static void DispatchHotkey(MainForm form, int id, int key, int modifiers) =>
        typeof(MainForm).GetMethod("WndProc", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form,
            [Message.Create(form.Handle, AppHotkeySession.MessageId, new(id), AppHotkeyTests.MessageData(key, modifiers))]);

    [TestMethod]
    public Task GlobalHotkeySettingsSaveReloadRejectDuplicatesAndOfferRestartAfterSave() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var settings = new FrmSettings(workspace); var page = Field<SettingsPage>(settings, "settingsPage");
        await page.ReloadAsync();
        var show = Field<HotkeyCaptureEdit>(page, "showWindowHotkeyEdit"); var dial = Field<HotkeyCaptureEdit>(page, "dialHotkeyEdit");
        var showBinding = Keys.Control | Keys.Alt | Keys.F1;
        Assert.AreEqual(Keys.None, show.Hotkey);
        show.Hotkey = showBinding; dial.Hotkey = Keys.F2;
        await page.ReloadAsync(); Assert.AreEqual(Keys.None, show.Hotkey);
        show.Hotkey = showBinding; dial.Hotkey = Keys.F2;
        var prompts = 0;
        await page.SaveAndOfferRestartAsync(() =>
        {
            prompts++; Assert.AreEqual("Ctrl+Alt+F1", workspace.Settings.LoadAsync().GetAwaiter().GetResult().Options.User.ShowWindowHotkey);
            return false;
        }, CancellationToken.None);
        Assert.AreEqual(1, prompts); Assert.IsFalse(settings.RestartRequested);
        Assert.IsNull(workspace.Configuration.Current.Options.User.ShowWindowHotkey);
        await page.SaveAndOfferRestartAsync(() => { prompts++; return true; }, CancellationToken.None); Assert.AreEqual(1, prompts);
        dial.Hotkey = showBinding;
        await Assert.ThrowsExactlyAsync<ConfigurationException>(() => page.SaveAndOfferRestartAsync(() => { prompts++; return true; }, CancellationToken.None));
        Assert.AreEqual(showBinding, show.Hotkey); Assert.AreEqual(showBinding, dial.Hotkey); Assert.AreEqual(1, prompts);
        await page.ReloadAsync(); Assert.AreEqual(Keys.F2, dial.Hotkey);
        show.Hotkey = dial.Hotkey = Keys.None; await page.SaveAsync(CancellationToken.None);
        Assert.IsNull((await workspace.Settings.LoadAsync()).Options.User.DialHotkey);
        await settings.StopAsync();
    });

    [TestMethod]
    public Task GlobalHotkeySettingsRenderAtSmallWidthsLargeFontsAndSkins() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var output = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "hotkey-settings", workspace.Application.ProductLine);
        Directory.CreateDirectory(output);
        var oldFont = WindowsFormsSettings.DefaultFont; var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        try
        {
            foreach (var enabled in new[] { false, true })
            foreach (var (width, fontSize, scale, skin) in new[] { (980, 10F, 1F, "Basic"), (680, 16F, 1F, "Basic"),
                (980, 10F, 1.5F, "Basic"), (680, 16F, 1F, "Office 2019 Black") })
            {
                if (skin == "Basic") DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin, "Blue Dark");
                else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize); WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var settings = new FrmSettings(workspace); settings.PrepareForBackgroundRun(); settings.Font = font;
                settings.ClientSize = new(width, 580); settings.Show(); Application.DoEvents();
                settings.MinimumSize = Size.Empty; settings.ClientSize = new(width, 580);
                var page = Field<SettingsPage>(settings, "settingsPage");
                page.SettingsTabs.SelectedTabPage = Field<XtraTabPage>(page, "hotkeysTab");
                Field<HotkeyCaptureEdit>(page, "showWindowHotkeyEdit").Hotkey = enabled ? Keys.Control | Keys.Alt | Keys.F1 : Keys.None;
                Field<HotkeyCaptureEdit>(page, "dialHotkeyEdit").Hotkey = enabled ? Keys.F2 : Keys.None;
                Field<HotkeyCaptureEdit>(page, "callerLookupHotkeyEdit").Hotkey = enabled ? Keys.Control | Keys.Shift | Keys.F2 : Keys.None;
                Field<HotkeyCaptureEdit>(page, "historyHotkeyEdit").Hotkey = enabled ? Keys.Control | Keys.Shift | Keys.F3 : Keys.None;
                Field<HotkeyCaptureEdit>(page, "muteMicrophoneHotkeyEdit").Hotkey = enabled ? Keys.Control | Keys.Shift | Keys.F4 : Keys.None;
                if (scale != 1F) settings.Scale(new SizeF(scale, scale)); settings.PerformLayout(); Application.DoEvents();
                CheckTableBounds(settings);
                Assert.IsTrue(Field<LabelControl>(page, "hotkeysHint").Bottom <= Field<TableLayoutPanel>(page, "hotkeysLayout").Height);
                using var shot = UiAudit.Capture(settings); shot.Save(Path.Combine(output, $"hotkeys-{enabled}-{width}-{fontSize:0}-{scale:0.0}-{skin}.png"), ImageFormat.Png);
                await settings.StopAsync();
            }
        }
        finally { DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin); WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance; }
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task MainWindowMinimizeButtonUsesTheSavedTrayPreference(bool minimizeToTray) => WithWorkspace(async (workspace, services, _) =>
    {
        var snapshot = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(snapshot.Options with
        {
            User = snapshot.Options.User with { ShowWindowHotkeyMinimizesToTray = minimizeToTray }
        }, snapshot);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.Show();
        form.WindowState = FormWindowState.Maximized;

        // WM_SYSCOMMAND carries SC_MINIMIZE plus four bits reserved by Windows.
        typeof(MainForm).GetMethod("WndProc", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form,
            [Message.Create(form.Handle, 0x0112, new IntPtr(0xF022), IntPtr.Zero)]);
        Assert.AreEqual(!minimizeToTray, form.Visible);
        if (!minimizeToTray) Assert.AreEqual(FormWindowState.Minimized, form.WindowState);
        form.RestoreFromTray();
        Assert.IsTrue(form.Visible);
        Assert.AreEqual(FormWindowState.Maximized, form.WindowState);
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task TrayRestorePreservesWindowStateAndDocumentsWithoutDisplayingATrayIcon(bool maximized) => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents(); form.Navigate("history");
        var original = form.GetActiveDocumentView();
        form.WindowState = maximized ? FormWindowState.Maximized : FormWindowState.Normal; Application.DoEvents();
        Assert.IsTrue(form.MoveToTray()); Assert.IsFalse(form.Visible);
        Assert.IsFalse(Field<NotifyIcon>(form, "tray").Visible, "Background tests must not change the actual notification area.");
        Assert.AreSame(form, form.RestoreFromTray()); Assert.IsTrue(form.Visible);
        Assert.AreEqual(maximized ? FormWindowState.Maximized : FormWindowState.Normal, form.WindowState);
        form.WindowState = FormWindowState.Minimized; form.RestoreFromTray();
        Assert.AreEqual(maximized ? FormWindowState.Maximized : FormWindowState.Normal, form.WindowState);
        Assert.AreSame(original, form.GetActiveDocumentView());
        var menu = Field<DevExpress.XtraBars.PopupMenu>(form, "trayMenu"); Assert.AreEqual(4, menu.ItemLinks.Count);
        foreach (var name in new[] { "trayShowItem", "trayHistoryItem", "traySettingsItem", "trayExitItem" })
        { var item = Field<DevExpress.XtraBars.BarButtonItem>(form, name); Assert.IsNotNull(item.ImageOptions.SvgImage); Assert.IsFalse(string.IsNullOrEmpty(item.Hint)); }
        form.MoveToTray(); Field<DevExpress.XtraBars.BarButtonItem>(form, "trayHistoryItem").PerformClick();
        Assert.IsTrue(form.Visible); Assert.AreSame(original, form.GetActiveDocumentView());
        await form.PrepareToCloseAsync(); Assert.IsNull(form.RestoreFromTray()); Assert.IsFalse(form.MoveToTray());
    });

    [TestMethod]
    public Task TrayRestoreKeepsAModalDialogUsableAndDisablesConflictingMenuActions() => RunStaAsync(async () =>
    {
        using var form = new MainForm(); form.PrepareForBackgroundRun(); form.Show();
        using var modal = new FrmCallerLookup(); modal.PrepareForBackgroundRun();
        using var timer = new System.Windows.Forms.Timer { Interval = 30 };
        Exception? failure = null;
        timer.Tick += (_, _) =>
        {
            if (!modal.Modal) return; timer.Stop();
            try
            {
                Assert.IsFalse(form.MoveToTray()); Assert.IsTrue(form.Visible);
                Assert.AreSame(modal, form.RestoreFromTray());
                typeof(MainForm).GetMethod("Tray_BeforePopup", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [null, new System.ComponentModel.CancelEventArgs()]);
                Assert.IsFalse(Field<DevExpress.XtraBars.BarButtonItem>(form, "traySettingsItem").Enabled);
                Assert.IsFalse(Field<DevExpress.XtraBars.BarButtonItem>(form, "trayExitItem").Enabled);
            }
            catch (Exception exception) { failure = exception; }
            finally { modal.Close(); }
        };
        timer.Start(); modal.ShowDialog(form);
        if (failure is not null) throw failure;
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task ActiveMainTabsSurviveReopening() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var state = new AppUiState(workspace.Application, new(false), @"Software\WawiCallPro.Tests\Tabs\" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var form = new MainForm(workspace.Application, workspace.Configuration, workspace, state))
            {
                form.PrepareForBackgroundRun();
                form.Show();
                form.Navigate("history");
                form.Navigate("database");
                Assert.AreEqual("history", state.ReadTab("MainWorkspace"));
                Assert.AreEqual("databaseRibbon", state.ReadTab("MainRibbon"));
                await form.PrepareToCloseAsync();
            }

            using var reopened = new MainForm(workspace.Application, workspace.Configuration, workspace, state);
            reopened.PrepareForBackgroundRun();
            reopened.Show();
            Assert.IsInstanceOfType<HistoryPage>(reopened.GetActiveDocumentView());
            Assert.AreEqual("databaseRibbon", Field<DevExpress.XtraBars.Ribbon.RibbonControl>(reopened, "ribbon").SelectedPage.Name);
            await reopened.PrepareToCloseAsync();
        }
        finally { state.Reset(); }
    });

    [TestMethod]
    public Task ActiveSettingsTabsSurviveReopeningAndExplicitNavigationTakesPrecedence() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var state = new AppUiState(workspace.Application, new(false), @"Software\WawiCallPro.Tests\Tabs\" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var settings = new FrmSettings(workspace))
            {
                settings.PrepareForBackgroundRun();
                settings.ConfigureLayoutPersistence(state);
                await settings.PrepareAsync();
                settings.Show();

                var page = Field<SettingsPage>(settings, "settingsPage");
                settings.SettingsTabs.SelectedTabPage = Field<XtraTabPage>(page, "audioTab");
                var audio = Field<XtraTabControl>(page, "audioPages");
                audio.SelectedTabPage = Field<XtraTabPage>(page, "audioLevelsTab");
                settings.SettingsTabs.SelectedTabPage = Field<XtraTabPage>(page, "hotkeysTab");
                Assert.AreEqual("hotkeysTab", state.ReadTab("Settings"));
                Assert.AreEqual("audioLevelsTab", state.ReadTab("Settings.Audio"));
                await settings.StopAsync();
            }

            using (var reopened = new FrmSettings(workspace))
            {
                reopened.ConfigureLayoutPersistence(state);
                await reopened.PrepareAsync();
                var page = Field<SettingsPage>(reopened, "settingsPage");
                Assert.AreEqual("hotkeysTab", reopened.SettingsTabs.SelectedTabPage.Name);
                Assert.AreEqual("audioLevelsTab", Field<XtraTabControl>(page, "audioPages").SelectedTabPage.Name);
                await reopened.StopAsync();
            }

            using (var targeted = new FrmSettings(workspace))
            {
                targeted.ConfigureLayoutPersistence(state);
                targeted.SelectAutomationTab("settings-sip-advanced");
                await targeted.PrepareAsync();
                var page = Field<SettingsPage>(targeted, "settingsPage");
                Assert.AreEqual("sipTab", targeted.SettingsTabs.SelectedTabPage.Name);
                Assert.AreEqual("sipAdvanced", Field<XtraTabControl>(page, "sipPages").SelectedTabPage.Name);
                await targeted.StopAsync();
            }
        }
        finally { state.Reset(); }
    });

    [TestMethod]
    public Task HotkeyEditorsLoadExistingBindingsAndSaveNewAndClearedBindings() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var snapshot = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(snapshot.Options with
        {
            User = snapshot.Options.User with { ShowWindowHotkey = "Ctrl+Alt+F3", DialHotkey = "Ctrl+Alt+F4" }
        }, snapshot);

        using var settings = new FrmSettings(workspace);
        var page = Field<SettingsPage>(settings, "settingsPage");
        await page.ReloadAsync();
        var showWindow = Field<HotkeyCaptureEdit>(page, "showWindowHotkeyEdit");
        var dial = Field<HotkeyCaptureEdit>(page, "dialHotkeyEdit");
        var tray = Field<CheckEdit>(page, "showWindowHotkeyTrayEdit");
        Assert.IsFalse(tray.Checked);
        Assert.AreEqual(Keys.Control | Keys.Alt | Keys.F3, showWindow.Hotkey);
        Assert.AreEqual(Keys.Control | Keys.Alt | Keys.F4, dial.Hotkey);

        showWindow.Hotkey = Keys.None;
        tray.Checked = true;
        dial.Hotkey = Keys.F2;
        await page.SaveAsync(CancellationToken.None);
        var saved = (await workspace.Settings.LoadAsync()).Options.User;
        Assert.IsNull(saved.ShowWindowHotkey);
        Assert.IsTrue(saved.ShowWindowHotkeyMinimizesToTray);
        Assert.AreEqual("F2", saved.DialHotkey);
        await settings.StopAsync();
    });

    [TestMethod]
    public Task AutoStartOnlyChangesAfterExplicitSavedChoiceAndCanBeDisabledAgain() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var registry = (StartupRegistryDouble)services.GetRequiredService<IAutoStartRegistry>();
        using var settings = new FrmSettings(workspace); var page = Field<SettingsPage>(settings, "settingsPage");
        await page.ReloadAsync(); var editor = Field<CheckEdit>(page, "autoStartEdit");
        Assert.IsTrue(editor.Enabled); Assert.IsFalse(editor.Checked); Assert.AreEqual(0, registry.Writes);
        editor.Checked = true; Assert.AreEqual(0, registry.Writes);
        await page.ReloadAsync(); Assert.IsFalse(editor.Checked);
        await page.SaveAsync(CancellationToken.None); Assert.AreEqual(0, registry.Writes);
        editor.Checked = true; await page.SaveAsync(CancellationToken.None);
        Assert.AreEqual(1, registry.Writes); Assert.IsTrue(editor.Checked); Assert.IsTrue(workspace.AutoStart.Read().Enabled);
        await page.SaveAsync(CancellationToken.None); Assert.AreEqual(1, registry.Writes);
        editor.Checked = false; await page.SaveAsync(CancellationToken.None);
        Assert.AreEqual(1, registry.Deletes); Assert.IsFalse(workspace.AutoStart.Read().Enabled);
        await settings.StopAsync();
    });

    [TestMethod]
    public Task AutoStartSaveFailureRetainsChoiceAndAllowsRetryWithoutAStaleConfiguration() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var registry = (StartupRegistryDouble)services.GetRequiredService<IAutoStartRegistry>();
        using var settings = new FrmSettings(workspace); var page = Field<SettingsPage>(settings, "settingsPage");
        await page.ReloadAsync(); Field<CheckEdit>(page, "autoStartEdit").Checked = true;
        Field<CheckEdit>(page, "notificationsEdit").Checked = false;
        registry.FailWrite = true;
        await Assert.ThrowsAsync<AutoStartException>(() => page.SaveAsync(CancellationToken.None));
        Assert.IsTrue(Field<CheckEdit>(page, "autoStartEdit").Checked); Assert.IsFalse((await workspace.Settings.LoadAsync()).Options.User.ShowCallNotifications);
        StringAssert.Contains(Field<CheckEdit>(page, "autoStartEdit").ErrorText, "nicht geändert");
        registry.FailWrite = false; await page.SaveAsync(CancellationToken.None);
        Assert.IsTrue(workspace.AutoStart.Read().Enabled);
        await settings.StopAsync();
    });

    [TestMethod]
    public Task AutoStartReadFailureAndForeignCommandsDoNotPreventSavingUnrelatedSettings() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var registry = (StartupRegistryDouble)services.GetRequiredService<IAutoStartRegistry>();
        registry.FailRead = true;
        using var settings = new FrmSettings(workspace); var page = Field<SettingsPage>(settings, "settingsPage"); await page.ReloadAsync();
        Assert.IsFalse(Field<CheckEdit>(page, "autoStartEdit").Enabled);
        Field<CheckEdit>(page, "notificationsEdit").Checked = false; await page.SaveAsync(CancellationToken.None);
        Assert.AreEqual(0, registry.Writes); Assert.AreEqual(0, registry.Deletes);
        registry.FailRead = false; registry.Command = "foreign-command-sentinel"; await page.ReloadAsync();
        Assert.IsFalse(Field<CheckEdit>(page, "autoStartEdit").Enabled);
        var error = Field<CheckEdit>(page, "autoStartEdit").ErrorText;
        Assert.Contains("anderen Startpfad", error);
        Assert.DoesNotContain("sentinel", error);
        await page.SaveAsync(CancellationToken.None); Assert.AreEqual("foreign-command-sentinel", registry.Command);
        await settings.StopAsync();
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task CallNotificationsRespectSavedPreferenceOncePerIncomingCallWithoutSuppressingMatching(bool enabled) => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var snapshot = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(snapshot.Options with { User = snapshot.Options.User with { ShowCallNotifications = enabled } }, snapshot);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents(); var original = form.GetActiveDocumentView();
        var call = await CreateWorkspaceCallAsync(services); await form.ObserveCallAsync(call);
        var lookup = form.PhoneWindows<FrmCallerLookup>().Single(); Assert.IsFalse(lookup.Visible, "Created is not a ringing notification.");
        Assert.IsNotNull(lookup.Page.Decision); Assert.IsNotNull((await workspace.History.GetCallAsync(call.Id))!.Lookup);
        var shown = 0; lookup.VisibleChanged += (_, _) => { if (lookup.Visible) shown++; };
        var ringing = call with { Revision = call.Revision + 1, State = CallState.Ringing };
        await form.ObserveCallAsync(ringing);
        Assert.AreEqual(enabled, lookup.Visible); Assert.AreEqual(enabled ? 1 : 0, shown);
        await form.ObserveCallAsync(ringing with { Revision = ringing.Revision + 1 });
        Assert.AreEqual(enabled ? 1 : 0, shown); Assert.AreSame(original, form.GetActiveDocumentView());
        var page = Field<Dictionary<Guid, (DevExpress.XtraBars.Docking2010.Views.BaseDocument Document, CallDetailsPage Page)>>(form, "_callPages")[call.Id].Page;
        if (!enabled)
        {
            await (Task)typeof(MainForm).GetMethod("OpenCallLookupAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [page, false])!;
            Assert.IsTrue(lookup.Visible); Assert.AreEqual(1, shown, "Explicit opening remains available.");
        }
        page.Notes.SetDraft("Notiz unabhängig von der Benachrichtigung"); await page.Notes.SaveAsync();
        Assert.HasCount(1, (await workspace.History.GetCallAsync(call.Id))!.Notes);
        lookup.Close(); await WaitForDialStateAsync(() => lookup.IsDisposed);
        await form.ObserveCallAsync(ringing with { Revision = ringing.Revision + 2 });
        Assert.IsEmpty(form.PhoneWindows<FrmCallerLookup>(), "Later ringing events must not reopen a dismissed notification.");
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task CallNotificationsUseNewlySavedSettingsOnlyForTheNextCall() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var snapshot = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(snapshot.Options with { User = snapshot.Options.User with { ShowCallNotifications = false } }, snapshot);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        var first = (await CreateWorkspaceCallAsync(services)) with { Revision = 1, State = CallState.Ringing }; await form.ObserveCallAsync(first);
        Assert.IsFalse(form.PhoneWindows<FrmCallerLookup>().Single().Visible);
        using var settings = form.CreateSettingsDialog(); settings.PrepareForBackgroundRun(); settings.Show(form);
        var editor = Field<SettingsPage>(settings, "settingsPage"); await editor.ReloadAsync();
        Field<CheckEdit>(editor, "notificationsEdit").Checked = true; await editor.SaveAsync(CancellationToken.None);
        await form.ObserveCallAsync(first with { Revision = 2 });
        Assert.IsFalse(form.PhoneWindows<FrmCallerLookup>().Single().Visible, "Saving must not retroactively notify the old call.");
        var second = (await CreateWorkspaceCallAsync(services)) with { Revision = 1, State = CallState.Ringing }; await form.ObserveCallAsync(second);
        Assert.IsTrue(form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == second.Id).Visible);
        Field<CheckEdit>(editor, "notificationsEdit").Checked = false; await editor.SaveAsync(CancellationToken.None);
        Assert.IsTrue(workspace.Configuration.Current.Options.User.ShowCallNotifications, "The startup snapshot must not be replaced to apply this preference.");
        var third = (await CreateWorkspaceCallAsync(services)) with { Revision = 1, State = CallState.Ringing }; await form.ObserveCallAsync(third);
        Assert.IsFalse(form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == third.Id).Visible);
        await settings.StopAsync(); await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task CallNotificationsDoNotOpenForOutgoingOrAlreadyConnectedCallsAndIgnoreLateRingingEvents() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        foreach (var (direction, state) in new[] { (CallDirection.Outgoing, CallState.Dialing), (CallDirection.Outgoing, CallState.Ringing),
            (CallDirection.Outgoing, CallState.Connected), (CallDirection.Incoming, CallState.Connected), (CallDirection.Incoming, CallState.Held) })
        {
            var call = await services.GetRequiredService<ICallJournal>().BeginAsync(CommandCall() with { Direction = direction, State = CallState.Created, Revision = 0 });
            await form.ObserveCallAsync(call with { Revision = 2, State = state });
            var lookup = form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == call.Id);
            Assert.IsFalse(lookup.Visible, direction + "/" + state);
            await form.ObserveCallAsync(call with { Revision = 1, State = CallState.Ringing }); Assert.IsFalse(lookup.Visible);
            await form.ObserveCallAsync(call with { Revision = 3, State = CallState.Ended });
            await form.ObserveCallAsync(call with { Revision = 4, State = CallState.Ringing }); Assert.IsFalse(lookup.Visible);
        }
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task CallNotificationsKeepHiddenLookupOwnedAndShutdownAwaitsItsPendingSource() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var snapshot = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(snapshot.Options with { User = snapshot.Options.User with { ShowCallNotifications = false } }, snapshot);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ((TestDirectory)workspace.Directory).ReadCatalog = async _ => { entered.TrySetResult(); await release.Task; return []; };
        var call = await CreateWorkspaceCallAsync(services);
        var pending = form.ObserveCallAsync(call with { Revision = 1, State = CallState.Ringing }); await entered.Task;
        var hidden = form.PhoneWindows<FrmCallerLookup>().Single(); Assert.IsFalse(hidden.Visible);
        var closing = form.PrepareToCloseAsync(); await Task.Delay(20); Assert.IsFalse(closing.IsCompleted);
        release.SetResult(); await closing; await pending;
        Assert.IsNull(hidden.Page.Decision); Assert.IsFalse(hidden.Visible);
    });

    [TestMethod]
    [DataRow(CallState.Created)]
    [DataRow(CallState.Dialing)]
    [DataRow(CallState.Ringing)]
    [DataRow(CallState.Connected)]
    [DataRow(CallState.Held)]
    public Task RestartEndsActiveCallsButClosingAnIndividualDocumentLeavesItsCallActive(CallState state)
    {
        var telephony = new CommandTelephony();
        return WithWorkspace(async (workspace, services, plugin) =>
        {
            await SeedCallerCachesAsync(workspace, services);
            using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
            form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
            var call = await CreateWorkspaceCallAsync(services); await form.ObserveCallAsync(call);
            var popup = form.PhoneWindows<FrmCallerLookup>().Single();
            var decision = popup.Page.Decision!;
            var pages = Field<Dictionary<Guid, (DevExpress.XtraBars.Docking2010.Views.BaseDocument Document, CallDetailsPage Page)>>(form, "_callPages");
            await pages[call.Id].Page.AcceptAsync(workspace.CallerDecisions.Choose(decision, decision.Groups[0].Candidates[0].Party), default);
            var entry = pages[call.Id];
            // Even an already-ended UI snapshot must not override the live service's current state.
            await form.ObserveCallAsync(call with { Revision = call.Revision + 1, State = CallState.Ended });
            telephony.Current = call with { State = state };
            form.RestartRequested = true;
            await Assert.ThrowsAsync<ActiveCallCloseException>(() => (Task)typeof(MainForm).GetMethod("CloseDocumentAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [entry.Document])!);
            Assert.IsFalse(popup.IsDisposed); Assert.IsFalse(entry.Page.IsDisposed); Assert.IsFalse(entry.Page.Notes.IsStopping);
            Assert.IsEmpty(telephony.Commands, "Blocked requests must not issue a phone command.");
            form.RestartRequested = true;
            telephony.Execute = (_, _) => { telephony.Current = call with { State = CallState.Ended }; return Task.CompletedTask; };
            await form.PrepareToCloseAsync(); Assert.IsTrue(entry.Page.Notes.IsStopping);
            Assert.IsTrue(form.RestartRequested);
            CollectionAssert.AreEqual(new[] { ("HangUp", call.Id) }, telephony.Commands);
        }, telephony);
    }

    [TestMethod]
    [DataRow(CallState.Ended)]
    [DataRow(CallState.Failed)]
    public Task TerminalCallsAllowShutdownEvenIfTheUiHasNotReceivedItsFinalEvent(CallState state)
    {
        var telephony = new CommandTelephony();
        return WithWorkspace(async (workspace, services, plugin) =>
        {
            await SeedCallerCachesAsync(workspace, services);
            using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
            form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
            var call = await CreateWorkspaceCallAsync(services); await form.ObserveCallAsync(call);
            telephony.Current = call with { State = state };
            form.EnsureViewsCanClose(); await form.PrepareToCloseAsync();
            Assert.IsEmpty(telephony.Commands);
        }, telephony);
    }

    [TestMethod]
    public Task AnotherActiveCallDoesNotPreventClosingAnUnrelatedCallDocument()
    {
        var telephony = new CommandTelephony();
        return WithWorkspace(async (workspace, services, plugin) =>
        {
            await SeedCallerCachesAsync(workspace, services);
            using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
            form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
            var first = await CreateWorkspaceCallAsync(services); await form.ObserveCallAsync(first);
            var pages = Field<Dictionary<Guid, (DevExpress.XtraBars.Docking2010.Views.BaseDocument Document, CallDetailsPage Page)>>(form, "_callPages");
            var closedPage = pages[first.Id].Page;
            var decision = form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == first.Id).Page.Decision!;
            await closedPage.AcceptAsync(workspace.CallerDecisions.Choose(decision, decision.Groups[0].Candidates[0].Party), default);
            var second = await CreateWorkspaceCallAsync(services); await form.ObserveCallAsync(second);
            var activePage = pages[second.Id].Page;
            telephony.Current = second with { State = CallState.Connected };
            await (Task)typeof(MainForm).GetMethod("CloseDocumentAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [pages[first.Id].Document])!;
            Assert.IsTrue(closedPage.IsDisposed); Assert.IsFalse(activePage.IsDisposed); Assert.IsFalse(activePage.Notes.IsStopping);
            Assert.HasCount(1, pages); Assert.IsEmpty(telephony.Commands);
            telephony.Execute = (_, _) => { telephony.Current = null; return Task.CompletedTask; };
            await form.PrepareToCloseAsync();
            CollectionAssert.AreEqual(new[] { ("HangUp", second.Id) }, telephony.Commands);
        }, telephony);
    }

    [TestMethod]
    public Task PluginActivationEndsActiveCallEvenWithoutUiDocument()
    {
        var telephony = new CommandTelephony();
        return WithWorkspace(async (workspace, services, plugin) =>
        {
            using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
            form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
            telephony.Current = CommandCall(); // The notification has not yet reached the UI.
            var call = telephony.Current;
            telephony.Execute = (_, _) => { telephony.Current = null; return Task.CompletedTask; };
            using var settings = form.CreateSettingsDialog(true); settings.PrepareForBackgroundRun(); settings.Show(form);
            var settingsPage = Field<SettingsPage>(settings, "settingsPage"); await settingsPage.ReloadAsync();
            var management = Field<PluginPage>(settingsPage, "pluginPage");
            await management.HandleCardActionAsync("activate", 1);
            Assert.IsTrue(Field<SimpleButton>(settingsPage, "saveButton").Enabled);
            CollectionAssert.AreEqual(new[] { ("HangUp", call.Id) }, telephony.Commands);
            Assert.AreEqual("Test.Dummy", ((TestRuntime)workspace.Plugins).ActivePluginId);
            Assert.AreEqual("Test.Dummy", (await workspace.Settings.LoadAsync()).Options.User.ActivePluginId);
            await settings.StopAsync(); await form.PrepareToCloseAsync();
        }, telephony);
    }

    [TestMethod]
    public Task CallNotesShareDraftsKeepStableIdsAfterLostAcknowledgementsAndRejectForeignResults() => RunStaAsync(async () =>
    {
        var history = new NotesHistory(CommandCall());
        using var session = new CallNotesSessionFactory(history).Create(history.Call.Id);
        using var wrongWindow = new FrmCallerLookup(); wrongWindow.BindCall(CommandCall(), (_, _) => Task.CompletedTask);
        Assert.ThrowsExactly<InvalidOperationException>(() => wrongWindow.BindNotes(session));
        using var first = new CallNotesPanel(); using var second = new CallNotesPanel();
        first.Bind(session); second.Bind(session);
        Field<MemoEdit>(first, "draftEdit").Text = "Rückruf morgen · Ä 电话";
        Assert.AreEqual(session.Draft, Field<MemoEdit>(second, "draftEdit").Text);
        history.LoseAcknowledgement = true;
        await session.SaveAsync();
        Assert.AreEqual("Rückruf morgen · Ä 电话", session.Draft);
        Assert.IsTrue(session.HasUnsavedChanges); Assert.HasCount(1, history.Stored);
        StringAssert.Contains(Field<LabelControl>(second, "statusLabel").Text, "Entwurf bleibt erhalten");
        await session.LoadAsync(); Assert.AreEqual("Rückruf morgen · Ä 电话", session.Draft);
        await session.SaveAsync();
        Assert.HasCount(1, history.Stored); Assert.AreEqual(history.Attempts[0], history.Attempts[1]);
        Assert.AreEqual("", Field<MemoEdit>(first, "draftEdit").Text); Assert.IsFalse(session.HasUnsavedChanges);
        StringAssert.Contains(Field<MemoEdit>(second, "notesEdit").Text, "Rückruf morgen");
        session.SetDraft("Zweiter Entwurf");
        history.Read = _ => Task.FromResult<CallHistory?>(new() { Call = history.Call with { Id = Guid.NewGuid() } });
        await session.LoadAsync(); Assert.AreEqual("Zweiter Entwurf", session.Draft); Assert.HasCount(1, session.Notes);
        Assert.DoesNotContain("Unexpected", session.Status);
        session.DiscardDraft(); Assert.IsFalse(session.HasUnsavedChanges);
        await session.StopAsync();
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task CallNotesShutdownDoesNotWaitIndefinitelyForStorage(bool saving) => RunStaAsync(async () =>
    {
        var history = new NotesHistory(CommandCall());
        using var session = new CallNotesSessionFactory(history).Create(history.Call.Id);
        session.SetDraft("Bleibt bei Abbruch erhalten");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken captured = default;
        history.Before = async token =>
        {
            if (!entered.Task.IsCompleted) captured = token;
            entered.TrySetResult();
            await release.Task;
            if (!saving) token.ThrowIfCancellationRequested();
        };
        var pending = saving ? session.SaveAsync() : session.LoadAsync(); await entered.Task;
        var duplicate = saving ? session.SaveAsync() : session.LoadAsync(); Assert.AreSame(pending, duplicate);
        var stopping = session.StopAsync();
        try
        {
            await stopping.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(!saving, captured.IsCancellationRequested);
            Assert.AreEqual("Bleibt bei Abbruch erhalten", session.Draft);
            Assert.IsTrue(session.Notes.IsEmpty);
        }
        finally { session.Dispose(); release.TrySetResult(); await pending; }
        if (saving) { Assert.HasCount(1, history.Attempts); Assert.HasCount(1, history.Stored); }
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task CallNotesShutdownRecoversEncryptedDraftWhenCallReopens(bool hasOlderVersion) => WithWorkspace(async (workspace, services, plugin) =>
    {
        var history = new HistoryNotesDouble
        {
            BeforeSave = _ => Task.FromException(new IOException("Simulated database outage."))
        };
        var paths = services.GetRequiredService<ApplicationPaths>();
        var store = new PendingCallNotes(paths, new LogWindowService());
        var call = history.Calls[0];
        const string text = "Vertraulicher Testentwurf · Ä 电话";
        var factory = new CallNotesSessionFactory(history, store, new LogWindowService());
        using (var writer = factory.Create(call.Id))
        {
            writer.SetDraft(text);
            await writer.StopAsync();
        }
        var file = Directory.EnumerateFiles(Path.Combine(paths.RootDirectory, "call-notes-pending"), "*.pending", SearchOption.AllDirectories).Single();
        Assert.DoesNotContain(text, System.Text.Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file)));
        Assert.IsEmpty(history.Stored);
        if (hasOlderVersion)
        {
            var id = history.Attempts.Single();
            var now = DateTimeOffset.UtcNow;
            history.Stored.Add(id, new CallNote(id, call.Id, "Älterer Stand", now, now));
        }
        history.BeforeSave = null;
        using var reopened = factory.Create(call.Id);
        await reopened.LoadAsync();
        Assert.AreEqual(text, reopened.Notes.Single().Text);
        Assert.AreEqual(history.Attempts[0], reopened.Notes.Single().Id);
        Assert.IsFalse(File.Exists(file));
    });

    [TestMethod]
    public Task CallNotesPersistAfterCallEndAndPopupCloseWithoutBusinessAccessOrCrossCallDrafts() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        ((TestRuntime)services.GetRequiredService<IProductPluginRuntime>()).BusinessAvailable = false;
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        var call = await CreateWorkspaceCallAsync(services); await form.ObserveCallAsync(call);
        var page = Field<Dictionary<Guid, (DevExpress.XtraBars.Docking2010.Views.BaseDocument Document, CallDetailsPage Page)>>(form, "_callPages")[call.Id].Page;
        var popup = form.PhoneWindows<FrmCallerLookup>().Single();
        var notes = Field<CallNotesPanel>(popup.Page, "notesPanel");
        Field<MemoEdit>(notes, "draftEdit").Text = "Nach Gesprächsende speichern · Ä 电话";
        Assert.AreEqual(page.Notes.Draft, Field<MemoEdit>(Field<CallNotesPanel>(page, "notesPanel"), "draftEdit").Text);
        form.EnsureViewsCanClose();
        popup.Close(); await WaitForDialStateAsync(() => popup.IsDisposed);
        Assert.IsTrue(page.HasUnsavedNotes);
        await form.ObserveCallAsync(call with { Revision = call.Revision + 1, State = CallState.Ended });
        Assert.IsTrue(page.IsDisposed);
        var otherCall = await CreateWorkspaceCallAsync(services); await form.ObserveCallAsync(otherCall);
        var other = Field<Dictionary<Guid, (DevExpress.XtraBars.Docking2010.Views.BaseDocument Document, CallDetailsPage Page)>>(form, "_callPages")[otherCall.Id].Page;
        Assert.AreEqual("", other.Notes.Draft);
        Assert.AreEqual("Nach Gesprächsende speichern · Ä 电话", (await workspace.History.GetCallAsync(call.Id))!.Notes.Single().Text);
        Assert.IsTrue((await workspace.History.GetCallAsync(otherCall.Id))!.Notes.IsEmpty);
        using var reopened = workspace.CallNotes.Create(call.Id); await reopened.LoadAsync(); Assert.HasCount(1, reopened.Notes);
        using var history = new HistoryPage(); history.Bind(workspace, null); await InvokeActionAsync(history, "Refresh_Click");
        var grid = Field<DevExpress.XtraGrid.Views.Grid.GridView>(history, "view");
        for (var row = 0; row < grid.DataRowCount; row++)
            if ((Guid)grid.GetRowCellValue(row, "Id") == call.Id) grid.FocusedRowHandle = row;
        await WaitForOperationAsync(history);
        StringAssert.Contains(Field<MemoEdit>(history, "detailsEdit").Text, "Nach Gesprächsende speichern");
        await reopened.StopAsync(); await history.StopAsync(); await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task CallNotesCannotStartANewDraftWhileApplicationShutdownAwaitsOtherWork() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        var call = await CreateWorkspaceCallAsync(services); await form.ObserveCallAsync(call);
        var page = Field<Dictionary<Guid, (DevExpress.XtraBars.Docking2010.Views.BaseDocument Document, CallDetailsPage Page)>>(form, "_callPages")[call.Id].Page;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = Field<PageOperation>(form, "_operation").RunAsync(_ => release.Task);
        var closing = form.PrepareToCloseAsync();
        Assert.IsFalse(closing.IsCompleted); Assert.IsTrue(page.Notes.IsStopping);
        page.Notes.SetDraft("Must not be accepted after the close check."); Assert.AreEqual("", page.Notes.Draft);
        release.SetResult(); await closing; await pending;
    });

    [TestMethod]
    public Task CallNotesRenderInBothWindowsEmptyFilledSmallLargeFontAndScaledWithoutVisibleWindows() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply(); await SeedCallerCachesAsync(workspace, services);
        var oldFont = WindowsFormsSettings.DefaultFont; var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var oldPalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        var output = Path.GetFullPath(".artifacts/phase8-call-notes/render"); Directory.CreateDirectory(output);
        try
        {
            foreach (var (width, height, fontSize, scale, skin, palette) in new[] { (900, 650, 10F, 1F, oldSkin, oldPalette),
                (600, 480, 8F, 1F, oldSkin, oldPalette), (640, 540, 16F, 1F, "Office 2019 Black", ""),
                (600, 480, 10F, 1.5F, oldSkin, oldPalette), (900, 650, 10F, 1.25F, "Basic", "Blue Dark") })
            foreach (var filled in new[] { false, true })
            foreach (var popup in new[] { false, true })
            {
                if (string.IsNullOrEmpty(palette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin, palette);
                using var font = new Font("Tahoma", fontSize); WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                var call = await CreateWorkspaceCallAsync(services);
                if (filled) await workspace.History.SaveNoteAsync(call.Id, Guid.NewGuid(), "Rückruf vereinbart · Ä 电话\r\nMehrzeilige Gesprächsnotiz mit einer längeren Beschreibung, die bei kleiner Fensterbreite umbrechen muss.");
                using var detail = new CallDetailsPage(); detail.Bind(workspace, call); await detail.Notes.LoadAsync();
                if (filled) detail.Notes.SetDraft("Entwurf: Kunde bittet um Rückruf.\r\nDiese Notiz bleibt diesem Gespräch zugeordnet.");
                using var host = new FrmCallerLookup(workspace, null); host.PrepareForBackgroundRun(); host.Font = font; host.ClientSize = new(width, height);
                CallNotesPanel panel;
                if (popup)
                {
                    host.BindCall(call, (_, _) => Task.CompletedTask); host.BindNotes(detail.Notes);
                    Field<XtraTabControl>(host.Page, "tabs").SelectedTabPage = Field<XtraTabPage>(host.Page, "notesTab");
                    panel = Field<CallNotesPanel>(host.Page, "notesPanel");
                }
                else
                {
                    foreach (Control child in host.Controls.Cast<Control>().ToArray()) child.Dispose(); host.Controls.Clear();
                    detail.Dock = DockStyle.Fill; host.Controls.Add(detail);
                    Field<NavigationFrame>(detail, "tabs").SelectedPage = Field<NavigationPage>(detail, "notesTab");
                    panel = Field<CallNotesPanel>(detail, "notesPanel");
                }
                host.Show(); if (scale != 1F) host.Scale(new SizeF(scale, scale)); host.PerformLayout(); Application.DoEvents();
                CheckTableBounds(host);
                using var shot = UiAudit.Capture(host); shot.Save(Path.Combine(output, $"notes-{popup}-{filled}-{width}-{fontSize:0}-{scale:0.0}-{skin}.png"), ImageFormat.Png);
                var draft = Field<MemoEdit>(panel, "draftEdit");
                Assert.IsTrue(draft.Height >= Math.Max(25, draft.Font.Height * 2),
                    $"Draft height {draft.Height}px in a {panel.Width} × {panel.Height}px panel ({(popup ? "caller window" : "call details")}, {fontSize}pt, scale {scale}).");
                Assert.AreEqual(Field<SimpleButton>(panel, "saveButton").Size, Field<SimpleButton>(panel, "discardButton").Size);
                var tabOwner = popup ? (Control)host.Page : detail;
                var associationActions = Field<TableLayoutPanel>(tabOwner, "actions");
                Assert.IsFalse(associationActions.Visible);
                if (popup)
                    Field<XtraTabControl>(host.Page, "tabs").SelectedTabPage = Field<XtraTabPage>(host.Page, "resultsTab");
                else
                {
                    var tabs = Field<NavigationFrame>(detail, "tabs");
                    tabs.SelectedPage = (NavigationPage)tabs.Pages[0];
                }
                Assert.IsTrue(associationActions.Visible);
                detail.Notes.DiscardDraft(); if (popup) await host.StopAsync(); await detail.StopAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance;
            if (string.IsNullOrEmpty(oldPalette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin);
            else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin, oldPalette);
        }
    });

    private sealed class NotesHistory(CallSnapshot call) : ICallHistoryService
    {
        internal CallSnapshot Call { get; } = call;
        internal readonly Dictionary<Guid, CallNote> Stored = [];
        internal readonly List<Guid> Attempts = [];
        internal bool LoseAcknowledgement;
        internal Func<CancellationToken, Task>? Before;
        internal Func<CancellationToken, Task<CallHistory?>>? Read;
        public async Task<CallHistory?> GetCallAsync(Guid callId, CancellationToken cancellationToken = default)
        {
            if (Before is not null) await Before(cancellationToken);
            return Read is not null ? await Read(cancellationToken) : new() { Call = Call, Notes = Stored.Values.ToImmutableArray() };
        }
        public async Task<CallNote> SaveNoteAsync(Guid callId, Guid noteId, string text, CancellationToken cancellationToken = default)
        {
            Attempts.Add(noteId);
            if (Before is not null) await Before(cancellationToken);
            var now = DateTimeOffset.UtcNow;
            var note = new CallNote(noteId, callId, text, Stored.TryGetValue(noteId, out var previous) ? previous.CreatedAtUtc : now, now);
            Stored[noteId] = note;
            if (LoseAcknowledgement) { LoseAcknowledgement = false; throw new InvalidOperationException("storage-sentinel"); }
            return note;
        }
        public Task<Page<CallSnapshot>> GetCallsAsync(CallHistoryQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [TestMethod]
    public Task CallCommandsFollowObservedStateAndKeepTheCallIdentity() => RunStaAsync(async () =>
    {
        using var panel = new CallControlPanel(); panel.CreateControl();
        var service = new CommandTelephony(); var call = CommandCall(); service.Current = call;
        panel.Bind(service, call);
        Assert.IsTrue(Field<SimpleButton>(panel, "answerButton").Enabled);
        Assert.AreEqual("Ablehnen", Field<SimpleButton>(panel, "endButton").Text);
        Assert.IsFalse(Field<SimpleButton>(panel, "holdButton").Enabled);
        await InvokeActionAsync(panel, "Answer_Click");
        Assert.AreEqual("Klingelt", Field<LabelControl>(panel, "statusLabel").Text, "Command completion alone is not an observed connection.");
        await InvokeActionAsync(panel, "End_Click");
        await Task.Run(() => service.Publish(call with { Revision = 2, State = CallState.Connected }));
        await WaitForDialStateAsync(() => Field<SimpleButton>(panel, "holdButton").Enabled);
        await InvokeActionAsync(panel, "Hold_Click");
        service.Publish(call with { Revision = 3, State = CallState.Held });
        await WaitForDialStateAsync(() => Field<SimpleButton>(panel, "holdButton").Text == "Fortsetzen");
        await InvokeActionAsync(panel, "Hold_Click");
        await InvokeActionAsync(panel, "End_Click");
        CollectionAssert.AreEqual(new[] { "Answer", "Reject", "Hold", "Resume", "HangUp" }, service.Commands.Select(item => item.Command).ToArray());
        Assert.IsTrue(service.Commands.All(item => item.Id == call.Id));
        panel.Observe(call with { Revision = 2, State = CallState.Ended });
        panel.Observe(call with { Id = Guid.NewGuid(), Revision = 100, State = CallState.Ended });
        Assert.IsTrue(Field<SimpleButton>(panel, "holdButton").Enabled);
        panel.Observe(call with { Revision = 4, State = CallState.Ended });
        panel.Observe(call with { Revision = 5, State = CallState.Connected });
        Assert.IsFalse(Field<SimpleButton>(panel, "endButton").Enabled);
        await InvokeActionAsync(panel, "End_Click"); Assert.HasCount(5, service.Commands);
        await panel.StopAsync(); Assert.AreEqual(0, service.Subscribers);
        Assert.ThrowsExactly<InvalidOperationException>(() => panel.Bind(null, call));
    });

    [TestMethod]
    public Task CallCommandsRejectDuplicatesReportFailuresAndAwaitCancellationOnClose() => RunStaAsync(async () =>
    {
        var service = new CommandTelephony(); var call = CommandCall() with { Direction = CallDirection.Outgoing };
        using var dialog = new FrmCallerLookup(); dialog.PrepareForBackgroundRun();
        dialog.BindCall(call, (_, _) => Task.CompletedTask);
        var panel = Field<CallControlPanel>(dialog, "callControls"); panel.Bind(service, call); service.Current = call;
        dialog.Show();
        service.Execute = (_, _) => throw new TelephonyException("busy");
        await InvokeActionAsync(panel, "End_Click");
        Assert.AreEqual(new TelephonyException("busy").Message, Field<LabelControl>(panel, "statusLabel").Text);
        Assert.IsTrue(Field<SimpleButton>(panel, "endButton").Enabled);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken captured = default;
        service.Execute = (_, token) => { captured = token; return release.Task; };
        panel.GetType().GetMethod("End_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, [null, EventArgs.Empty]);
        Assert.IsFalse(Field<SimpleButton>(panel, "endButton").Enabled);
        panel.GetType().GetMethod("End_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, [null, EventArgs.Empty]);
        Assert.HasCount(2, service.Commands);
        dialog.Close(); await Task.Delay(30);
        Assert.IsTrue(captured.IsCancellationRequested); Assert.IsFalse(dialog.IsDisposed);
        Assert.AreEqual(0, service.Subscribers);
        service.Publish(call with { Revision = 2, State = CallState.Connected });
        release.SetResult(); await WaitForDialStateAsync(() => dialog.IsDisposed);
    });

    [TestMethod]
    public Task IncomingCallControlsRemainAvailableWhenTheBusinessSourceIsBlocked() => WithWorkspace(async (workspace, services, plugin) =>
    {
        ((TestRuntime)services.GetRequiredService<IProductPluginRuntime>()).BusinessAvailable = false;
        var reads = 0; ((TestDirectory)workspace.Directory).ReadCatalog = _ => { reads++; throw new InvalidOperationException("Source must not be read."); };
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        var call = CommandCall();
        await form.ObserveCallAsync(call);
        var popup = form.PhoneWindows<FrmCallerLookup>().Single();
        var controls = Field<CallControlPanel>(popup, "callControls");
        Assert.IsTrue(controls.Visible); Assert.IsTrue(Field<SimpleButton>(controls, "answerButton").Enabled);
        Assert.IsFalse(Field<SimpleButton>(popup.Page, "searchButton").Enabled);
        StringAssert.Contains(popup.Page.StatusText, "Log-Fenster");
        Assert.AreEqual(0, reads);
        await form.ObserveCallAsync(call with { Revision = 2, State = CallState.Ended });
        Assert.IsFalse(Field<SimpleButton>(controls, "answerButton").Enabled);
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task CallControlsRenderRingingHeldAndEndedWithSmallWindowsFontsDpiAndSkins() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var oldFont = WindowsFormsSettings.DefaultFont; var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var oldPalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        var output = Path.GetFullPath(".artifacts/phase8-call-controls/render"); Directory.CreateDirectory(output);
        try
        {
            foreach (var (width, size, scale, skin, palette) in new[] { (600, 8F, 1F, oldSkin, oldPalette), (640, 16F, 1F, "Office 2019 Black", ""),
                (600, 10F, 1.5F, oldSkin, oldPalette), (900, 10F, 1.25F, "Basic", "Blue Dark") })
            foreach (var state in new[] { CallState.Ringing, CallState.Held, CallState.Ended })
            {
                if (string.IsNullOrEmpty(palette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin, palette);
                using var font = new Font("Tahoma", size); WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var dialog = new FrmCallerLookup(); dialog.PrepareForBackgroundRun(); dialog.Font = font; dialog.ClientSize = new(width, 500);
                var call = CommandCall() with { State = state };
                dialog.BindCall(call, (_, _) => Task.CompletedTask);
                var panel = Field<CallControlPanel>(dialog, "callControls"); panel.Bind(new CommandTelephony { Current = call }, call);
                dialog.Show(); if (scale != 1F) dialog.Scale(new SizeF(scale, scale));
                dialog.PerformLayout(); Application.DoEvents(); CheckTableBounds(dialog);
                if (width == 900)
                {
                    dialog.ClientSize = new Size(600, 720);
                    dialog.PerformLayout(); Application.DoEvents();
                    dialog.ClientSize = new Size(1100, 780);
                    dialog.PerformLayout(); Application.DoEvents();
                }
                var answer = Field<SimpleButton>(panel, "answerButton");
                Assert.AreEqual(answer.Size, Field<SimpleButton>(panel, "endButton").Size);
                Assert.AreEqual(answer.Size, Field<SimpleButton>(panel, "holdButton").Size);
                Assert.IsTrue(panel.Bottom <= dialog.ClientSize.Height);
                var controls = Field<TableLayoutPanel>(panel, "layout");
                var bottom = controls.Controls.Cast<Control>().Where(control => control.Visible)
                    .Max(control => control.PointToScreen(new Point(0, control.Height)).Y);
                var resultsTop = dialog.Page.PointToScreen(Point.Empty).Y;
                Assert.IsLessThanOrEqualTo((int)Math.Ceiling((font.Height + dialog.LogicalToDeviceUnits(10)) * scale), resultsTop - bottom,
                    $"Unexpected blank area between call controls and matches at {dialog.ClientSize}, {state}.");
                using var shot = UiAudit.Capture(dialog); shot.Save(Path.Combine(output, $"controls-{width}-{size:0}-{scale:0.0}-{skin}-{state}.png"), ImageFormat.Png);
                await dialog.StopAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance;
            if (string.IsNullOrEmpty(oldPalette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin);
            else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin, oldPalette);
        }
    });

    private static CallSnapshot CommandCall()
    {
        var now = DateTimeOffset.UtcNow;
        return new() { Id = Guid.NewGuid(), Revision = 1, Direction = CallDirection.Incoming, State = CallState.Ringing,
            LocalAddress = new(NumberPresentation.Unknown), RemoteAddress = new(NumberPresentation.Available, "+49301234567"), StartedAtUtc = now, StateChangedAtUtc = now };
    }
    private sealed class CommandTelephony : ITelephonyService
    {
        internal CallSnapshot? Current;
        internal readonly List<(string Command, Guid Id)> Commands = [];
        internal Func<string, CancellationToken, Task>? Execute;
        private EventHandler<CallChangedEventArgs>? _calls;
        internal int Subscribers => _calls?.GetInvocationList().Length ?? 0;
        public RegistrationSnapshot Registration { get; } = new(RegistrationState.Registered, DateTimeOffset.UtcNow);
        public event EventHandler<RegistrationChangedEventArgs>? RegistrationChanged { add { } remove { } }
        public event EventHandler<CallChangedEventArgs>? CallChanged { add => _calls += value; remove => _calls -= value; }
        public ImmutableArray<CallSnapshot> GetCalls() => Current is null ? [] : [Current];
        internal void Publish(CallSnapshot call) { Current = call; _calls?.Invoke(this, new(call)); }
        private Task Run(string command, Guid id, CancellationToken token) { Commands.Add((command, id)); return Execute?.Invoke(command, token) ?? Task.CompletedTask; }
        public Task SendDtmfAsync(Guid callId, char digit, CancellationToken cancellationToken = default) =>
            Run("Dtmf:" + digit, callId, cancellationToken);
        public Task AnswerAsync(Guid callId, CancellationToken cancellationToken = default) => Run("Answer", callId, cancellationToken);
        public Task RejectAsync(Guid callId, CancellationToken cancellationToken = default) => Run("Reject", callId, cancellationToken);
        public Task HangUpAsync(Guid callId, CancellationToken cancellationToken = default) => Run("HangUp", callId, cancellationToken);
        public Task HoldAsync(Guid callId, CancellationToken cancellationToken = default) => Run("Hold", callId, cancellationToken);
        public Task ResumeAsync(Guid callId, CancellationToken cancellationToken = default) => Run("Resume", callId, cancellationToken);
        public Task<Guid> DialAsync(CompanyKey company, string destination, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task TransferAsync(Guid callId, string destination, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task MissingLexwareWarnsInLogAndDisablesSourceActionsWhileDummyAndLocalToolsRemainAvailable(bool checkFails) => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var runtime = (TestRuntime)workspace.Plugins;
        runtime.BusinessAvailable = false;
        var logs = new LogWindowService();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(new UiLogProvider(logs)));
        var installation = new LexwareInstallation(new MissingRegistry(checkFails), loggerFactory.CreateLogger<LexwareInstallation>());
        installation.Check(); // The warning predates creation/binding of the main log view.
        var oldFont = WindowsFormsSettings.DefaultFont; var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var oldPalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        var output = Path.GetFullPath(".artifacts/lexware-installation"); Directory.CreateDirectory(output);
        try
        {
            foreach (var (width, fontSize, skin, palette, scale) in new[] { (1100, 10F, "Basic", "", 1F),
                (900, 8F, "Basic", "Blue Dark", 1.25F), (1100, 16F, "Office 2019 Black", "", 1F) })
            {
                if (palette.Length == 0) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin, palette);
                using var font = new Font("Tahoma", fontSize); WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                // Refill the startup queue for each independent form.
                WawiCallPro.Utilities.Operations.OperationEvents.Write(loggerFactory.CreateLogger("test"), checkFails
                    ? WawiCallPro.Utilities.Operations.OperationEvent.LexwareCheckFailed : WawiCallPro.Utilities.Operations.OperationEvent.LexwareMissing);
                using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>(), logs);
                form.PrepareForBackgroundRun(); form.Font = font; form.ClientSize = new(width, 760); form.Show();
                Assert.IsFalse(Field<DevExpress.XtraBars.BarButtonItem>(form, "callerItem").Enabled);
                Assert.IsFalse(Field<DevExpress.XtraBars.BarButtonItem>(form, "dialItem").Enabled);
                Assert.IsTrue(Field<DevExpress.XtraBars.BarButtonItem>(form, "historyItem").Enabled);
                Assert.IsTrue(Field<DevExpress.XtraBars.BarButtonItem>(form, "databaseStatusItem").Enabled);
                form.Navigate("caller");
                Assert.IsEmpty(form.PhoneWindows<FrmCallerLookup>());
                var log = Field<LogPanel>(form, "logPanel"); log.Drain();
                var entries = Field<ListBoxControl>(log, "listLog").Items.Cast<object>().Select(item => item.ToString()!).ToArray();
                Assert.IsTrue(entries.Any(text => text.Contains("Warnung:") && text.Contains("Lexware")));
                Assert.IsFalse(entries.Any(text => text.Contains("synthetic-sensitive-value")));
                using var settings = form.CreateSettingsDialog(true); settings.PrepareForBackgroundRun(); settings.Font = font;
                settings.Show(form); settings.MinimumSize = Size.Empty; settings.ClientSize = new(Math.Min(width, 980), 700);
                await Field<SettingsPage>(settings, "settingsPage").ReloadAsync();
                var page = Field<SettingsPage>(settings, "settingsPage");
                Assert.IsFalse(Field<XtraTabPage>(page, "cacheTab").PageEnabled);
                Assert.IsTrue(Field<XtraTabPage>(page, "sipTab").PageEnabled);
                var plugins = Field<PluginPage>(page, "pluginPage");
                Assert.IsFalse(Field<SimpleButton>(plugins, "capabilitiesButton").Enabled);
                var view = Field<DevExpress.XtraGrid.Views.Items.ItemsView>(plugins, "catalogView");
                var blocked = view.GetRow(0)!;
                Assert.AreEqual(false, blocked.GetType().GetProperty("IsAvailable")!.GetValue(blocked));
                var dummy = view.GetRow(1)!;
                Assert.AreEqual(true, dummy.GetType().GetProperty("IsAvailable")!.GetValue(dummy));
                if (scale != 1F) { form.Scale(new SizeF(scale, scale)); settings.Scale(new SizeF(scale, scale)); }
                form.PerformLayout(); settings.PerformLayout(); Application.DoEvents();
                using (var shot = UiAudit.Capture(form)) shot.Save(Path.Combine(output, $"log-{checkFails}-{fontSize}-{skin}.png"), ImageFormat.Png);
                using (var shot = UiAudit.Capture(settings)) shot.Save(Path.Combine(output, $"plugins-{checkFails}-{fontSize}-{skin}.png"), ImageFormat.Png);
                CheckTableBounds(page);
                await settings.StopAsync(); await form.PrepareToCloseAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance;
            if (string.IsNullOrEmpty(oldPalette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin);
            else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin, oldPalette);
        }
    });

    private sealed class MissingRegistry(bool fails) : ILexwareRegistryProbe
    {
        public bool IsProInstalled() => fails ? throw new IOException("synthetic-sensitive-value") : false;
        public bool IsFinOfficeInstalled() => false;
    }

    [TestMethod]
    public Task DialRibbonReusesItsDialogAndSipStatusUpdatesDuringDatabaseWork() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show();
        var item = Field<DevExpress.XtraBars.BarButtonItem>(form, "dialItem");
        Assert.IsNotNull(item.ImageOptions.SvgImage);
        Assert.IsFalse(string.IsNullOrWhiteSpace(item.Hint));
        var ribbon = Field<DevExpress.XtraBars.Ribbon.RibbonControl>(form, "ribbon");
        ribbon.Minimized = false; ribbon.SelectedPage = Field<DevExpress.XtraBars.Ribbon.RibbonPage>(form, "startRibbon");
        form.PerformLayout(); Application.DoEvents();
        var output = Path.GetFullPath(".artifacts/phase8-dial"); Directory.CreateDirectory(output);
        using (var shot = UiAudit.Capture(form)) shot.Save(Path.Combine(output, "main-ribbon-status.png"), ImageFormat.Png);
        item.PerformClick(); item.PerformClick();
        Assert.HasCount(1, form.PhoneWindows<FrmDial>().ToArray());
        var dial = form.PhoneWindows<FrmDial>().Single();
        var status = Field<DevExpress.XtraBars.BarStaticItem>(form, "telephonyStatusItem");
        var feedback = Field<LabelControl>(form, "connectionLabel");
        typeof(MainForm).GetField("_databaseBusy", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(form, true);
        feedback.Text = "Sicherung läuft …";
        var update = workspace.Telephony!.GetType().GetMethod("SetRegistration", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await Task.Run(() => update.Invoke(workspace.Telephony, [RegistrationState.Reconnecting, "RegistrationRetry"]));
        await WaitForDialStateAsync(() => status.Caption == "SIP: Verbindungsaufbau …");
        Assert.AreEqual("Sicherung läuft …", feedback.Text);
        Assert.IsTrue(Field<LabelControl>((HomeDashboard)form.GetActiveDocumentView()!, "sipDetail").Text.Contains("unterbrochen"));
        typeof(MainForm).GetField("_databaseBusy", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(form, false);
        await Task.Run(() => update.Invoke(workspace.Telephony, [RegistrationState.Registered, null]));
        await WaitForDialStateAsync(() => status.Caption == "SIP: Angemeldet");
        Assert.AreEqual("SIP-Konto angemeldet.", status.Hint);
        Assert.AreEqual("Sicherung läuft …", feedback.Text, "SIP updates must not overwrite the database feedback.");
        await form.PrepareToCloseAsync();
        Assert.IsFalse(Field<SimpleButton>(dial, "dialButton").Enabled);
    });

    [TestMethod]
    public Task DialDialogUsesExplicitCompanyAndPreventsDuplicateRequestsWithoutChangingWorkspace() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var companies = await workspace.Directory.GetCompaniesAsync();
        await workspace.Companies.SelectAsync(companies[0]);
        var telephony = new DialTelephony();
        using var dialog = new FrmDial(workspace.Directory, telephony);
        await dialog.ReloadAsync();
        var lookup = Field<LookUpEdit>(dialog, "companyEdit");
        var target = Field<TextEdit>(dialog, "destinationEdit");
        Assert.IsNull(lookup.EditValue, "Loading the catalog must not silently choose a company.");
        target.Text = "  sip:synthetic@127.0.0.1  ";
        await dialog.DialAsync();
        Assert.AreEqual(0, telephony.Attempts);
        lookup.EditValue = companies[1].Key;
        Assert.AreEqual(DevExpress.XtraEditors.Controls.SearchMode.OnlyInPopup, lookup.Properties.SearchMode);
        Assert.AreEqual(DevExpress.XtraEditors.Controls.TextEditStyles.DisableTextEditor, lookup.Properties.TextEditStyle);
        Assert.IsFalse(lookup.Properties.ShowHeader || lookup.Properties.ShowFooter);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        telephony.BeforeDial = _ => release.Task;
        var first = dialog.DialAsync();
        await dialog.DialAsync();
        Assert.AreEqual(1, telephony.Attempts);
        Assert.IsFalse(Field<SimpleButton>(dialog, "dialButton").Enabled);
        release.SetResult(); await first;
        Assert.AreEqual(companies[1].Key, telephony.Company);
        Assert.AreEqual("sip:synthetic@127.0.0.1", telephony.Destination);
        Assert.AreEqual(telephony.CallId, dialog.CallId);
        Assert.AreEqual(companies[0].Key, workspace.Companies.Current.Company!.Key);
        await dialog.StopAsync();
    });

    [TestMethod]
    public Task DialDialogTracksRegistrationAndActiveCallsAndKeepsInputAfterFailure() => RunStaAsync(async () =>
    {
        var directory = new TestDirectory(new("test", "Pro"));
        var company = (await directory.GetCompaniesAsync())[0];
        var telephony = new DialTelephony();
        using var dialog = new FrmDial(directory, telephony, company.Key);
        dialog.PrepareForBackgroundRun(); dialog.Show(); await dialog.ReloadAsync();
        var target = Field<TextEdit>(dialog, "destinationEdit"); target.Text = "+49301234567";
        var button = Field<SimpleButton>(dialog, "dialButton");
        Assert.IsTrue(button.Enabled);
        foreach (var registration in new[] { RegistrationState.Stopped, RegistrationState.Registering, RegistrationState.Reconnecting, RegistrationState.Failed })
        {
            await Task.Run(() => telephony.Register(registration));
            await WaitForDialStateAsync(() => !button.Enabled);
            await dialog.DialAsync(); Assert.AreEqual(0, telephony.Attempts);
            telephony.Register(RegistrationState.Registered);
            await WaitForDialStateAsync(() => button.Enabled);
        }
        telephony.SetActiveCall(true);
        await WaitForDialStateAsync(() => !button.Enabled);
        telephony.SetActiveCall(false);
        await WaitForDialStateAsync(() => button.Enabled);
        telephony.Failure = new TelephonyException("InvalidDestination");
        await dialog.DialAsync();
        Assert.IsNull(dialog.CallId);
        Assert.AreEqual("+49301234567", target.Text);
        Assert.AreEqual(company.Key, Field<LookUpEdit>(dialog, "companyEdit").EditValue);
        Assert.AreEqual(telephony.Failure.Message, Field<LabelControl>(dialog, "statusLabel").Text);
        Assert.IsTrue(button.Enabled);
        telephony.Failure = null;
        button.PerformClick();
        await WaitForDialStateAsync(() => dialog.CallId.HasValue);
        Assert.IsTrue(dialog.Visible, "Keep the dial window available for connected-call tone selection.");
        Assert.AreEqual(telephony.CallId, dialog.CallId);
        dialog.Close();
        await WaitForDialStateAsync(() => dialog.IsDisposed);
        Assert.AreEqual(0, telephony.Subscribers);
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task DialDialogClosesOnceAndAwaitsCancellationOfPendingLoadOrDial(bool duringDial) => RunStaAsync(async () =>
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var telephony = new DialTelephony();
        var directory = new TestDirectory(new("test", "Pro"));
        if (!duringDial) directory.ReadCatalog = async token =>
        {
            using var registration = token.Register(() => cancelled.TrySetResult());
            await release.Task;
            return [];
        };
        using var dialog = new FrmDial(directory, telephony);
        dialog.PrepareForBackgroundRun(); dialog.Show();
        Task dialing = Task.CompletedTask;
        if (duringDial)
        {
            await dialog.ReloadAsync();
            Field<LookUpEdit>(dialog, "companyEdit").EditValue = (await directory.GetCompaniesAsync())[0].Key;
            Field<TextEdit>(dialog, "destinationEdit").Text = "123";
            telephony.BeforeDial = async token =>
            {
                using var registration = token.Register(() => cancelled.TrySetResult());
                await release.Task; token.ThrowIfCancellationRequested();
            };
            dialing = dialog.DialAsync();
        }
        dialog.Close();
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.IsTrue(dialog.Visible, "Closing must await services even if they ignore cancellation temporarily.");
        release.SetResult(); await dialing;
        await WaitForDialStateAsync(() => dialog.IsDisposed);
        Assert.IsNull(dialog.CallId);
        Assert.AreEqual(0, telephony.Subscribers);
    });

    [TestMethod]
    public Task DialDialogRendersEmptyAndFilledAtSmallWidthLargeFontAndScaledLayouts() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var oldFont = WindowsFormsSettings.DefaultFont; var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var oldPalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        var output = Path.GetFullPath(".artifacts/phase8-dial/render"); Directory.CreateDirectory(output);
        try
        {
            foreach (var (width, fontSize, scale, skin, palette) in new[] { (560, 8F, 1F, oldSkin, oldPalette), (420, 10F, 1F, oldSkin, oldPalette),
                (540, 16F, 1F, "Office 2019 Black", ""), (420, 10F, 1.5F, oldSkin, oldPalette), (560, 8F, 1.25F, "Basic", "Blue Dark") })
            foreach (var populated in new[] { false, true })
            {
                if (!string.IsNullOrEmpty(palette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin, palette);
                else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Tahoma", fontSize); WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                var directory = new TestDirectory(new("test", "Pro"));
                if (!populated) directory.ReadCatalog = _ => Task.FromResult(ImmutableArray<Company>.Empty);
                var telephony = new DialTelephony();
                using var dialog = new FrmDial(directory, telephony); dialog.PrepareForBackgroundRun();
                dialog.Font = font; dialog.ClientSize = new(width, 220); dialog.Show(); await dialog.ReloadAsync();
                Assert.IsFalse(Field<LabelControl>(dialog, "statusLabel").Text.Contains("Bitte warten"));
                if (!populated) Assert.AreEqual("Keine berechtigten Mandanten verfügbar.", Field<LabelControl>(dialog, "statusLabel").Text);
                if (populated)
                {
                    Field<LookUpEdit>(dialog, "companyEdit").EditValue = (await directory.GetCompaniesAsync())[1].Key;
                    dialog.SetAutomationNumber("+49301234567");
                    Assert.AreEqual("+49301234567", Field<TextEdit>(dialog, "destinationEdit").Text);
                    Assert.AreEqual(0, telephony.Attempts);
                    telephony.Register(RegistrationState.Reconnecting);
                    await WaitForDialStateAsync(() => Field<LabelControl>(dialog, "statusLabel").Text.Contains("unterbrochen"));
                }
                if (scale != 1F) dialog.Scale(new SizeF(scale, scale)); dialog.PerformLayout(); Application.DoEvents();
                Assert.IsTrue(dialog.Height <= dialog.MinimumSize.Height + 6 * dialog.Font.Height,
                    $"Opening at {width}px/{fontSize}pt grew to {dialog.Height}px for a {dialog.MinimumSize.Height}px minimum.");
                dialog.Size = dialog.MinimumSize;
                dialog.PerformLayout(); Application.DoEvents();
                if (fontSize == 10F && scale == 1F)
                    Assert.IsLessThan(dialog.LogicalToDeviceUnits(400), dialog.ClientSize.Width);
                using var shot = UiAudit.Capture(dialog); shot.Save(Path.Combine(output, $"dial-{width}-{fontSize:0}-{scale:0.0}-{skin}-{palette}-{populated}.png"), ImageFormat.Png);
                CheckTableBounds(dialog);
                Assert.AreEqual(Field<SimpleButton>(dialog, "dialButton").Size, Field<SimpleButton>(dialog, "cancelButton").Size);
                Assert.IsTrue(Field<TableLayoutPanel>(dialog, "layout").Bottom <= dialog.ClientSize.Height,
                    $"{width}/{fontSize}/{scale}/{populated}: layout={Field<TableLayoutPanel>(dialog, "layout").Bounds}, client={dialog.ClientSize}, minimum={dialog.MinimumSize}");
                var tabs = Field<DevExpress.XtraTab.XtraTabControl>(dialog, "dialTabs");
                tabs.SelectedTabPage = Field<DevExpress.XtraTab.XtraTabPage>(dialog, "searchTab");
                dialog.PerformLayout(); Application.DoEvents();
                CheckTableBounds(dialog);
                Assert.IsTrue(Field<GridControl>(dialog, "searchGrid").Height >= dialog.Font.Height * 3);
                if (populated)
                {
                    using var searchShot = UiAudit.Capture(dialog);
                    searchShot.Save(Path.Combine(output, $"dial-search-{width}-{fontSize:0}-{scale:0.0}-{skin}-{palette}.png"), ImageFormat.Png);
                }
                await dialog.StopAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance;
            if (string.IsNullOrEmpty(oldPalette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin);
            else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin, oldPalette);
        }
    });

    private static async Task WaitForDialStateAsync(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!ready() && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.IsTrue(ready(), "The dial dialog did not finish its UI update.");
    }

    private sealed class DialTelephony : ITelephonyService
    {
        public RegistrationSnapshot Registration { get; private set; } = new(RegistrationState.Registered, DateTimeOffset.UtcNow);
        private EventHandler<RegistrationChangedEventArgs>? _registrations;
        private EventHandler<CallChangedEventArgs>? _calls;
        private ImmutableArray<CallSnapshot> _active = [];
        internal int Subscribers => (_registrations?.GetInvocationList().Length ?? 0) + (_calls?.GetInvocationList().Length ?? 0);
        internal int Attempts;
        internal CompanyKey? Company;
        internal string? Destination;
        internal Guid CallId = Guid.NewGuid();
        internal Exception? Failure;
        internal Func<CancellationToken, Task>? BeforeDial;
        internal readonly List<(Guid CallId, char Digit)> Tones = [];
        public event EventHandler<RegistrationChangedEventArgs>? RegistrationChanged { add => _registrations += value; remove => _registrations -= value; }
        public event EventHandler<CallChangedEventArgs>? CallChanged { add => _calls += value; remove => _calls -= value; }
        public ImmutableArray<CallSnapshot> GetCalls() => _active;
        internal void Register(RegistrationState state) { Registration = new(state, DateTimeOffset.UtcNow); _registrations?.Invoke(this, new(Registration)); }
        internal void SetActiveCall(bool active)
        {
            var now = DateTimeOffset.UtcNow;
            var call = new CallSnapshot { Id = CallId, Revision = 1, Direction = CallDirection.Outgoing,
                State = active ? CallState.Connected : CallState.Ended, AnsweredAtUtc = now, EndedAtUtc = active ? null : now,
                EndReason = active ? null : CallEndReason.Completed, LocalAddress = new(NumberPresentation.Unknown),
                RemoteAddress = new(NumberPresentation.Withheld), StartedAtUtc = now, StateChangedAtUtc = now };
            _active = active ? [call] : [];
            _calls?.Invoke(this, new(call));
        }
        public async Task<Guid> DialAsync(CompanyKey company, string destination, CancellationToken cancellationToken = default)
        {
            Attempts++; Company = company; Destination = destination;
            if (BeforeDial is not null) await BeforeDial(cancellationToken);
            if (Failure is not null) throw Failure;
            return CallId;
        }
        public Task AnswerAsync(Guid callId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RejectAsync(Guid callId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task HangUpAsync(Guid callId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task HoldAsync(Guid callId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ResumeAsync(Guid callId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task TransferAsync(Guid callId, string destination, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SendDtmfAsync(Guid callId, char digit, CancellationToken cancellationToken = default)
        {
            Tones.Add((callId, digit));
            return Task.CompletedTask;
        }
    }

    [TestMethod]
    public Task PhoneMaintenanceIsRegisteredOnlyForInteractiveApplicationStarts() => RunStaAsync(async () =>
    {
        using var context = new WindowsFormsSynchronizationContext();
        using var exceptions = new AppExceptionBoundary(new MaintenanceCrashReporter());
        foreach (var suppress in new[] { false, true })
        {
            var host = AppCompositionRoot.Build(context, exceptions, new StartupExecutionMode(suppress), new MaintenanceInstanceGuard());
            try { Assert.AreEqual(!suppress, host.Services.GetService<PhoneSearchMaintenance>() is not null); }
            finally { await ((IAsyncDisposable)host).DisposeAsync(); }
        }
    });
    private sealed class MaintenanceCrashReporter : ICrashReporter
    { public CrashReceipt Capture(Exception exception, CrashOrigin origin) => throw new AssertFailedException("Composition must not run background work."); }
    private sealed class MaintenanceInstanceGuard : IAppInstanceGuard
    {
        public bool TryAcquire() => true;
        public void RequestExistingInstanceActivation() { }
        public bool TryConsumeActivation() => false;
        public event EventHandler? ActivationRequested { add { } remove { } }
        public void Dispose() { }
    }

    [TestMethod]
    public void DirectXStartupAndRestartArgumentsUseOnlyTheSavedPreferenceAndSameApplication()
    {
        var calls = 0;
        AppUiStartup.ApplyRenderingPreference(false, () => calls++); Assert.AreEqual(0, calls);
        AppUiStartup.ApplyRenderingPreference(true, () => calls++); Assert.AreEqual(1, calls);
        var app = AppRestartLauncher.CreateStartInfo(@"D:\Program Files\WawiCallPro\WawiCallPro.App.FinOffice.exe", @"D:\Program Files\WawiCallPro\WawiCallPro.App.FinOffice.dll");
        Assert.AreEqual(@"D:\Program Files\WawiCallPro\WawiCallPro.App.FinOffice.exe", app.FileName);
        Assert.AreEqual(0, app.ArgumentList.Count); Assert.IsFalse(app.UseShellExecute);
        var dotnet = AppRestartLauncher.CreateStartInfo(@"C:\Program Files\dotnet\dotnet.exe", @"D:\App\WawiCallPro.App.Pro.dll");
        Assert.AreEqual(@"D:\App\WawiCallPro.App.Pro.dll", dotnet.ArgumentList.Single());
    }
    [TestMethod]
    public Task GeneralSettingsRenderWithoutADirectXControl() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var output = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "autostart-settings", workspace.Application.ProductLine); Directory.CreateDirectory(output);
        var oldFont = WindowsFormsSettings.DefaultFont; var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        try
        {
            foreach (var autoStartState in new[] { "disabled", "enabled", "foreign" })
            foreach (var (width, height, fontSize, scale, skin) in new[] { (980, 760, 10F, 1F, "Basic"), (680, 580, 16F, 1F, "Basic"),
                (980, 760, 10F, 1.5F, "Basic"), (680, 580, 16F, 1F, "Office 2019 Black") })
            {
                ((StartupRegistryDouble)services.GetRequiredService<IAutoStartRegistry>()).Command = autoStartState switch
                { "enabled" => "\"C:\\Fixture App\\WawiCallPro.App.Test.exe\"", "foreign" => "foreign-command-sentinel", _ => null };
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize); WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var settings = new FrmSettings(workspace); settings.PrepareForBackgroundRun(); settings.Font = font; settings.ClientSize = new(width, height);
                await settings.PrepareAsync();
                settings.Show(); Application.DoEvents();
                settings.MinimumSize = Size.Empty; settings.ClientSize = new(width, height);
                var page = Field<SettingsPage>(settings, "settingsPage");
                var current = workspace.Configuration.Current;
                var general = Field<XtraTabPage>(page, "generalTab");
                Assert.IsEmpty(general.Controls.OfType<XtraTabControl>());
                var sections = Field<TableLayoutPanel>(page, "generalLayout");
                CollectionAssert.AreEqual(new[] { "Programmstart", "Protokollierung", "COM" },
                    sections.Controls.OfType<LabelControl>().OrderBy(sections.GetRow).Select(heading => heading.Text).ToArray());
                var allowed = autoStartState == "enabled";
                page.Apply(current with { Options = current.Options with { User = current.Options.User with { AllowComTelephony = allowed, AllowComIncomingCalls = !allowed } } });
                var comTelephony = Field<CheckEdit>(page, "comTelephonyEdit");
                Assert.AreEqual(allowed, comTelephony.Checked);
                Assert.AreEqual(allowed, page.ReadOptions().User.AllowComTelephony);
                Assert.AreEqual(!allowed, Field<CheckEdit>(page, "comIncomingCallsEdit").Checked);
                Assert.AreEqual(!allowed, page.ReadOptions().User.AllowComIncomingCalls);
                if (scale != 1F) settings.Scale(new SizeF(scale, scale)); settings.PerformLayout(); Application.DoEvents();
                using var shot = UiAudit.Capture(settings); shot.Save(Path.Combine(output, $"general-{autoStartState}-{width}-{fontSize:0}-{scale:0.0}-{skin}.png"), ImageFormat.Png);
                CheckTableBounds(settings);
                Assert.HasCount(0, page.Controls.Find("directXEdit", true));
                Assert.IsTrue(Field<CheckEdit>(page, "autoStartEdit").Visible);
                Assert.HasCount(0, page.Controls.Find("autoStartStatus", true));
                Assert.HasCount(0, page.Controls.Find("generalHint", true));
                page.SelectAutomationTab("settings-com");
                Application.DoEvents();
                Assert.IsTrue(comTelephony.Visible);
                foreach (var (section, editor) in new[]
                {
                    ("settings-logging", "logDirectoryEdit"), ("settings-com", "comTelephonyEdit"),
                    ("settings-call-window", "notificationsEdit"), ("settings-appearance", "fontSizeEdit"),
                    ("settings-customer-view", "topArticlesEdit"),
                    ("settings-customer-cache", "partyBusinessCacheEdit")
                })
                {
                    if (section == "settings-customer-cache" && workspace.Application.ProductLine != "Pro") continue;
                    page.SelectAutomationTab(section); settings.PerformLayout(); Application.DoEvents();
                    var control = page.Controls.Find(editor, true).Single();
                    Assert.IsTrue(control.Visible && control.Width >= 80, section);
                    CheckTableBounds(settings);
                    using var sectionShot = UiAudit.Capture(settings);
                    sectionShot.Save(Path.Combine(output, $"{section}-{autoStartState}-{width}-{fontSize:0}-{scale:0.0}-{skin}.png"), ImageFormat.Png);
                }
                await settings.StopAsync();
            }
        }
        finally { DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin); WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance; }
    });

    [TestMethod]
    public Task NumberDiagnosticsSearchesUnloadedRowsAndKeepsSourcesCompanyBound() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var source = new DiagnosticSource();
        using var page = new PhoneNumberDiagnosticsPage(); page.Bind(source, services.GetRequiredService<AppUiState>());
        CreateHandles(page);
        await DiagnosticActionAsync(page, "LoadCompanies_Click");
        var lookup = Field<LookUpEdit>(page, "companyEdit"); lookup.EditValue = source.A.Key; await page.PendingRequests;
        var view = Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "view");
        Assert.AreEqual(100, view.DataRowCount);
        await DiagnosticActionAsync(page, "Next_Click"); Assert.AreEqual(21, view.DataRowCount);
        view.ApplyFindFilter("owner-needle"); await page.PendingRequests;
        Assert.AreEqual("owner-needle", source.LastSearch); Assert.AreEqual(1, view.DataRowCount);
        Assert.Contains("owner-needle", Field<MemoEdit>(page, "detailsEdit").Text);
        Assert.Contains("SourceRecord", Field<MemoEdit>(page, "detailsEdit").Text);
        Assert.IsNull(workspace.Companies.Current.Company);
        lookup.EditValue = source.B.Key; await page.PendingRequests;
        Assert.AreEqual(0, view.DataRowCount); Assert.DoesNotContain("SourceRecord", Field<MemoEdit>(page, "detailsEdit").Text);
        await page.StopAsync();
    });
    [TestMethod]
    public Task NumberDiagnosticsRejectLateCompanyResponsesAndShutdownWaitsForIgnoringSources() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var source = new DiagnosticSource(); using var page = new PhoneNumberDiagnosticsPage(); page.Bind(source, null);
        CreateHandles(page); await DiagnosticActionAsync(page, "LoadCompanies_Click");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.BeforeRead = async company => { if (company == source.A.Key) { entered.TrySetResult(); await release.Task; } };
        var lookup = Field<LookUpEdit>(page, "companyEdit"); lookup.EditValue = source.A.Key; await entered.Task;
        lookup.EditValue = source.B.Key;
        await Task.Delay(20); release.SetResult(); await page.PendingRequests;
        var view = Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "view"); Assert.AreEqual(0, view.DataRowCount);
        entered = new(TaskCreationOptions.RunContinuationsAsynchronously); release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lookup.EditValue = source.A.Key; await entered.Task;
        var stop = page.StopAsync(); Assert.IsFalse(stop.IsCompleted);
        release.SetResult(); await stop; Assert.AreEqual(0, view.DataRowCount);
    });
    [TestMethod]
    public Task NumberDiagnosticsRendersInSettingsWithSourcesEmptyRowsSmallWindowsAndBothSkins() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var output = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "phase6-number-diagnostics", "render"); Directory.CreateDirectory(output);
        var oldFont = WindowsFormsSettings.DefaultFont; var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        try
        {
            foreach (var (width, height, fontSize, scale, skin) in new[] { (900, 650, 10F, 1F, "Basic"), (640, 480, 10F, 1F, "Basic"),
                (900, 650, 16F, 1F, "Basic"), (900, 650, 10F, 1.5F, "Basic"), (900, 650, 16F, 1F, "Office 2019 Black") })
            foreach (var loaded in new[] { false, true })
            {
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize); WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var host = new FrmCallerLookup(); host.PrepareForBackgroundRun();
                foreach (Control child in host.Controls.Cast<Control>().ToArray()) child.Dispose(); host.Controls.Clear();
                host.Font = font; host.ClientSize = new(width, height);
                var source = new DiagnosticSource(); using var page = new PhoneNumberDiagnosticsPage { Dock = DockStyle.Fill }; page.Bind(source, null);
                host.Controls.Add(page); host.Show(); Application.DoEvents();
                await DiagnosticActionAsync(page, "LoadCompanies_Click");
                Field<LookUpEdit>(page, "companyEdit").EditValue = loaded ? source.A.Key : source.B.Key; await page.PendingRequests;
                if (scale != 1F) host.Scale(new SizeF(scale, scale)); host.PerformLayout(); Application.DoEvents(); CheckTableBounds(host);
                Assert.IsTrue(Field<GridControl>(page, "grid").Height > 60); Assert.IsTrue(Field<MemoEdit>(page, "detailsEdit").Height > 40);
                using var shot = UiAudit.Capture(host); shot.Save(Path.Combine(output, $"diagnostics-{width}-{fontSize:0}-{scale:0.0}-{skin}-{loaded}.png"), ImageFormat.Png);
                await page.StopAsync();
            }
            WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance;
            using var settings = new FrmSettings(workspace); settings.PrepareForBackgroundRun(); settings.Font = oldFont;
            var settingsPage = Field<SettingsPage>(settings, "settingsPage");
            settings.SettingsTabs.SelectedTabPage = Field<XtraTabPage>(settingsPage, "cacheTab");
            Field<XtraTabControl>(settingsPage, "cachePages").SelectedTabPage = Field<XtraTabPage>(settingsPage, "diagnosticsTab");
            settings.Show(); settings.PerformLayout(); Application.DoEvents(); CheckTableBounds(settings);
            using var parentShot = UiAudit.Capture(settings); parentShot.Save(Path.Combine(output, "settings-diagnostics.png"), ImageFormat.Png);
            await settings.StopAsync();
        }
        finally { DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin); WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance; }
    });
    private static async Task DiagnosticActionAsync(PhoneNumberDiagnosticsPage page, string method)
    {
        page.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, [null, EventArgs.Empty]);
        await page.PendingRequests;
    }
    private sealed class DiagnosticSource : IPhoneNumberDiagnostics
    {
        internal Company A { get; } = new(new(LexwareProductLine.Pro, "installation-A", "01"), "Diagnosefirma A mit längerem Namen Ä");
        internal Company B { get; } = new(new(LexwareProductLine.Pro, "installation-B", "01"), "Diagnosefirma B");
        internal string? LastSearch;
        internal Func<CompanyKey, Task>? BeforeRead;
        public Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken cancellationToken = default) => Task.FromResult<ImmutableArray<Company>>([A, B]);
        public async Task<Page<PhoneNumberDiagnostic>> GetPageAsync(CompanyKey company, PageRequest page, string? search = null, CancellationToken cancellationToken = default)
        {
            LastSearch = search; if (BeforeRead is not null) await BeforeRead(company);
            var matches = company == B.Key ? [] : Enumerable.Range(0, 121).Select(index => new PhoneNumberDiagnostic(Guid.NewGuid(),
                new(A.Key, PartyKind.SupplierContact, "contact-" + index, index == 120 ? "owner-needle" : "owner-01"),
                new("SourceRecord", "AddressRecord-" + index, "Telephone"), PhoneKind.Telephone, "Nicht auswertbarer Quellwert Ä · " + index,
                "number.not-a-number", "Der Quellwert enthält keine auswertbare Rufnummer.", DateTimeOffset.UtcNow.AddSeconds(-index)))
                .Where(item => string.IsNullOrEmpty(search) || item.Party.OwnerExternalId!.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
            return new(matches.Skip(page.Offset).Take(page.Limit).ToImmutableArray(), matches.Length > page.Offset + page.Limit);
        }
    }

    [TestMethod]
    public Task SupersededSearchResultCannotAssignACallOrStartDetailLoads() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var call = await CreateWorkspaceCallAsync(services);
        using var page = new CallDetailsPage(); page.Bind(workspace, call);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        await workspace.PhoneSearch.RefreshAsync();
        await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, decision.Groups[0].Candidates.First().Party), CancellationToken.None);
        Assert.IsNull(page.Context); Assert.AreEqual(0, plugin.Created);
        Assert.IsNull((await workspace.History.GetCallAsync(call.Id))!.Lookup);
        Assert.Contains("Suchstand geändert", Field<LabelControl>(page, "statusLabel").Text);
        await page.StopAsync();
    });
    [TestMethod]
    public Task SipStateWriteRetriesWhenManualAssociationWinsItsFirstPersistenceVersion() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var call = await CreateWorkspaceCallAsync(services);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var selected = workspace.CallerDecisions.Choose(decision, decision.Groups[1].Candidates.First().Party);
        var racing = new AssociationDuringStateWrite(services.GetRequiredService<ICallRepository>(), workspace.CallAssociations, selected);
        var sink = new SipCallPersistence(racing, services.GetRequiredService<ICallOriginProvider>(), TimeProvider.System);
        var saved = await sink.SaveAsync(call with { Revision = 1, State = CallState.Ringing, StateChangedAtUtc = call.StateChangedAtUtc.AddSeconds(1) });
        Assert.AreEqual(2, racing.Writes); Assert.AreEqual(selected.Selection!.Party.Company, saved.Company);
        var history = (await workspace.History.GetCallAsync(call.Id))!;
        Assert.AreEqual("manual", history.Lookup!.SelectionReason); Assert.AreEqual(1, history.Events.Length);
    });

    [TestMethod]
    public Task WrongPartyDetailResponseIsRejectedWithoutOpeningPluginViews() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using var page = new CallDetailsPage(); page.Bind(workspace, await CreateWorkspaceCallAsync(services));
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var wanted = decision.Groups[0].Candidates.First().Party;
        ((TestDirectory)workspace.Directory).ReadParty = (party, token) => Task.FromResult<Party?>(new()
        { Key = decision.Groups[1].Candidates.First().Party, DisplayName = "wrong-company-sentinel" });
        await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, wanted), CancellationToken.None); await page.PendingLoads;
        Assert.DoesNotContain("wrong-company-sentinel", Field<LabelControl>(page, "detailsLabel").Text);
        Assert.AreEqual(0, plugin.Created); await page.StopAsync();
    });

    private sealed class AssociationDuringStateWrite(ICallRepository inner, ICallAssociationService association, CallerMatchDecision decision) : ICallRepository
    {
        internal int Writes;
        public Task<StoredCall?> GetAsync(Guid callId, CancellationToken cancellationToken = default) => inner.GetAsync(callId, cancellationToken);
        public Task<Page<CallSnapshot>> GetPageAsync(CallHistoryQuery query, CancellationToken cancellationToken = default) => inner.GetPageAsync(query, cancellationToken);
        public async Task<StoredCall> WriteAsync(CallWrite write, CancellationToken cancellationToken = default)
        {
            if (++Writes == 1) await association.SaveAsync(write.Call.Id, decision, cancellationToken);
            return await inner.WriteAsync(write, cancellationToken);
        }
    }
    [TestMethod]
    public Task CallEventRoutingKeepsNewerStatesAndDoesNotReplaceTheMainDocument() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        var original = form.GetActiveDocumentView();
        var call = await CreateWorkspaceCallAsync(services);
        form.GetType().GetMethod("TelephonyCall_Changed", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [null, new CallChangedEventArgs(call)]);
        await Task.Delay(30); await form.PendingCallUpdates;
        Assert.AreSame(original, form.GetActiveDocumentView());
        var lookup = form.PhoneWindows<FrmCallerLookup>().Single(lookup => lookup.CallId == call.Id);
        await form.ObserveCallAsync(call with { Revision = 2, State = CallState.Connected });
        await form.ObserveCallAsync(call with { Revision = 1, State = CallState.Ended });
        Assert.IsTrue(Field<SimpleButton>(lookup.Page, "searchButton").Enabled, "An old terminal event cannot stop the current call workspace.");
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task CallDetailsRenderEmptyLoadedAndPluginContextsWithoutVisibleWindows() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply(); await SeedCallerCachesAsync(workspace, services);
        plugin.ViewDescriptors = PartyBusinessViews.Descriptors;
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var oldFont = WindowsFormsSettings.DefaultFont; var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var output = Path.GetFullPath(".artifacts/phase6-call-context/render"); Directory.CreateDirectory(output);
        try
        {
            foreach (var (width, height, fontSize, scale, skin) in new[] { (900, 650, 10F, 1F, oldSkin), (640, 480, 10F, 1F, oldSkin),
                (900, 650, 16F, 1F, oldSkin), (900, 650, 10F, 1.5F, oldSkin), (900, 650, 16F, 1F, "Office 2019 Black") })
            foreach (var state in new[] { "empty", "choices", "loaded" })
            {
                var loaded = state == "loaded";
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize); WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var host = new FrmCallerLookup(); host.PrepareForBackgroundRun();
                foreach (Control child in host.Controls.Cast<Control>().ToArray()) child.Dispose();
                host.Controls.Clear(); host.Font = font; host.ClientSize = new(width, height);
                using var page = new CallDetailsPage { Dock = DockStyle.Fill };
                page.Bind(workspace, await CreateWorkspaceCallAsync(services)); host.Controls.Add(page);
                host.Show(); Application.DoEvents();
                if (state == "choices") page.DisplayLookupChoices(decision);
                if (loaded) { await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, decision.Groups[1].Candidates.First().Party), CancellationToken.None); await page.PendingLoads; }
                if (scale != 1F) host.Scale(new SizeF(scale, scale));
                host.PerformLayout(); Application.DoEvents();
                var callTabs = Field<NavigationFrame>(page, "tabs");
                var actions = Field<TableLayoutPanel>(page, "actions");
                Assert.IsTrue(callTabs.Height > 80);
                Assert.IsTrue(actions.Right <= page.Width && actions.Top >= callTabs.Bottom);
                var choiceEdit = Field<LookUpEdit>(page, "choiceEdit");
                Assert.AreEqual(state == "choices", choiceEdit.Visible);
                if (choiceEdit.Visible) Assert.IsTrue(choiceEdit.Width > 100 && choiceEdit.Right <= page.Width);
                Assert.AreEqual(loaded, callTabs.Pages.Cast<NavigationPage>().Any(tab => tab.Name == "orders" && tab.PageVisible));
                if (loaded && fontSize == 16F && scale == 1F && skin == "Office 2019 Black")
                {
                    host.MinimumSize = Size.Empty;
                    var rail = Field<TableLayoutPanel>(page, "viewButtons");
                    var originalButtons = rail.Controls.OfType<TableLayoutPanel>().OrderBy(row => row.TabIndex)
                        .SelectMany(row => row.Controls.OfType<CheckButton>().OrderBy(button => button.TabIndex))
                        .Where(button => button.Visible).ToArray();
                    host.ClientSize = new Size(420, height);
                    host.PerformLayout();
                    Application.DoEvents();
                    var rows = rail.Controls.OfType<TableLayoutPanel>().Where(row => row.Visible).OrderBy(row => row.TabIndex).ToArray();
                    Assert.IsTrue(rows.Length >= 2, "The navigation buttons must wrap in a narrow window.");
                    var wrappedButtons = rows.SelectMany(row => row.Controls.OfType<CheckButton>().OrderBy(button => button.TabIndex))
                        .Where(button => button.Visible).ToArray();
                    CollectionAssert.AreEqual(originalButtons, wrappedButtons);
                    foreach (var button in wrappedButtons)
                    {
                        var bounds = rail.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));
                        Assert.IsTrue(rail.ClientRectangle.Contains(bounds), $"{button.Text} lies outside the rail: {bounds}.");
                    }
                }
                using var shot = UiAudit.Capture(host); shot.Save(Path.Combine(output, $"call-{width}-{fontSize:0}-{scale:0.0}-{skin}-{state}.png"), ImageFormat.Png);
                var tabsTop = callTabs.Top;
                var selectedTab = callTabs.SelectedPage;
                callTabs.SelectedPage = Field<NavigationPage>(page, "notesTab");
                host.PerformLayout(); Application.DoEvents();
                Assert.IsFalse(actions.Visible);
                Assert.AreEqual(tabsTop, callTabs.Top, $"{state}, {width}px, {fontSize}pt, {scale}, {skin}");
                callTabs.SelectedPage = selectedTab;
                host.PerformLayout(); Application.DoEvents();
                Assert.IsTrue(actions.Visible);
                Assert.AreEqual(tabsTop, callTabs.Top);
                await page.StopAsync();
            }
        }
        finally { DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin); WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance; }
    });

    [TestMethod]
    public Task UniqueIncomingMatchActivatesTheCallAndLoadsAllBusinessAreas() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        plugin.ViewDescriptors = [.. PartyBusinessViews.Descriptors.Select(view => view.Id is "open-items" or "payment-behavior" or "revenue-trend"
            ? view with { IsPlaceholder = false, OwnerKind = PartyKind.Customer } : view), new("documents", "Dokumente")];
        var companies = await workspace.Directory.GetCompaniesAsync();
        var company = companies[1];
        var customer = new Party
        {
            Key = new(company.Key, PartyKind.Customer, "01"), DisplayName = "Einziger Kunde", Number = "100",
            Phones = [new("+49301234567", PhoneKind.Telephone, new("fixture", "01", "phone"), "+49301234567")]
        };
        var today = new DateOnly(2026, 12, 4);
        var source = new AcceptanceOrders(customer.Key, today);
        var projects = new ProjectsFixture(new([new("P-100", "Testprojekt", today, null, false)]));
        var openItems = new OpenItemsFixture(new([new("R-100", "Rechnung", today, today.AddDays(14), true, 978,
            197.50m, PartyReceivableState.PartiallyPaid)]));
        var payments = new PaymentBehaviorFixture(new([new("R-100", "Rechnung", today.AddDays(-14), today, true, today,
            PartyPaymentState.Paid, 197.50m, 978)]));
        var revenue = new RevenueTrendFixture(new([new("R-100", "Rechnung", today, 978, PartyRevenueSeries.Sales, 100, 119)], today));
        plugin.CreateAsync = (id, party, token) => id switch
        {
            "orders" => PartyBusinessViews.CreateOrdersAsync(source, party, today, token),
            "top-items" => PartyBusinessViews.CreateTopArticlesAsync(source, party, today, token),
            "open-items" => PartyBusinessViews.CreateOpenItemsAsync(openItems, party, today, token),
            "payment-behavior" => PartyBusinessViews.CreatePaymentBehaviorAsync(payments, party, today, token),
            "revenue-trend" => PartyBusinessViews.CreateRevenueTrendAsync(revenue, party, today, token),
            "projects" => PartyBusinessViews.CreateProjectsAsync(projects, party, today, token),
            "documents" => PartyBusinessViews.CreateDocumentsAsync(new ConversationDocumentsFixture(workspace.Directory), party, token),
            _ => throw new InvalidOperationException(id)
        };
        var cache = services.GetRequiredService<IPartyCacheRepository>();
        var savedCache = await cache.GetStateAsync(company.Key);
        await cache.ReplaceAsync(new(company.Key, savedCache.Revision, [customer], DateTimeOffset.UtcNow,
            savedCache.ParserVersion, savedCache.ContextVersion));
        var config = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(config.Options with { Companies = config.Options.Companies
            .Select(item => item with { IncludeInPhoneCache = item.Company == company.Key }).ToImmutableArray() }, config);
        var state = new AppUiState(workspace.Application, new(false), @"Software\WawiCallPro.Tests\CallTabs\" + Guid.NewGuid().ToString("N"));
        var logs = new LogWindowService();
        using var trace = new AppBusinessCacheTrace(logs);
        workspace.BusinessCacheTrace = trace;
        try
        {
            using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, state);
            form.PrepareForBackgroundRun();
            form.Show();
            form.Navigate("history");
            var first = await CreateWorkspaceCallAsync(services);
            await form.ObserveCallAsync(first);
            var firstPage = (CallDetailsPage)form.GetActiveDocumentView()!;
            Assert.AreEqual(first.Id, firstPage.Call.Id);
            await firstPage.PendingLoads;
            Assert.AreEqual(customer.Key, firstPage.Context?.Party);
            Assert.Contains("100", Field<LabelControl>(firstPage, "detailsLabel").Text);
            var frame = Field<NavigationFrame>(firstPage, "tabs");
            var sections = frame.Pages.Cast<NavigationPage>().Where(tab =>
                tab.Name is "orders" or "top-items" or "open-items" or "payment-behavior" or "revenue-trend" or "projects").ToArray();
            CollectionAssert.AreEqual(new[] { "Aufträge", "Top-Artikel", "Offene Posten", "Zahlungsverhalten", "Umsatzentwicklung", "Projekte" },
                sections.Select(section => section.Caption).ToArray(),
                string.Join(", ", frame.Pages.Cast<NavigationPage>().Select(tab => tab.Name)) + " · "
                + Field<LabelControl>(firstPage, "statusLabel").Text);
            Assert.AreEqual(2, source.ReadCount);
            var orders = sections[0].Controls.OfType<PartyOrderPage>().Single();
            var firstOrders = Field<DevExpress.XtraGrid.Views.Grid.GridView>(orders, "masterView");
            Assert.AreEqual(3, firstOrders.DataRowCount);
            Assert.IsFalse(firstOrders.OptionsFind.AlwaysVisible);
            Assert.IsTrue(sections.All(section => section.PageVisible && section.Controls.Count == 1));
            Assert.AreEqual((customer.Key, today), openItems.LastRequest);
            Assert.IsInstanceOfType<PartyOpenItemsPage>(sections[2].Controls[0]);
            Assert.AreEqual((customer.Key, today), payments.LastRequest);
            Assert.IsInstanceOfType<PartyPaymentBehaviorPage>(sections[3].Controls[0]);
            Assert.AreEqual((customer.Key, today.AddMonths(-12), today.AddDays(1)), revenue.LastRequest);
            Assert.IsInstanceOfType<PartyRevenueTrendPage>(sections[4].Controls[0]);
            Assert.AreEqual(1, sections[5].Controls.OfType<PartyBusinessListPage>().Count());
            Assert.IsFalse(frame.Pages.OfType<NavigationPage>().Any(tab => tab.Name == "documents"));
            var documentsSection = Field<CollapsibleSection>(firstPage, "documentsSection");
            var documents = Field<Dictionary<PartyKey, Panel>>(firstPage, "_documentHosts")[customer.Key];
            Assert.IsTrue(documentsSection.Visible);
            Assert.IsTrue(documents.Visible);
            Assert.HasCount(1, documents.Controls);
            Assert.IsInstanceOfType<PartyBusinessListPage>(documents.Controls[0]);
            documentsSection.Expanded = false;
            Assert.IsFalse(documents.Visible);
            Field<SimpleButton>(documentsSection, "headerButton").PerformClick();
            Assert.IsFalse(documents.Visible);
            await Task.Yield();
            Assert.IsTrue(documents.Visible);
            var captureDirectory = Path.GetFullPath(".artifacts/call-business-tabs");
            Directory.CreateDirectory(captureDirectory);
            using (var picture = UiAudit.Capture(form))
                picture.Save(Path.Combine(captureDirectory, "incoming-documents.png"), ImageFormat.Png);
            SelectCallBusinessArea(firstPage, "orders");
            Assert.AreSame(orders, frame.SelectedPage.Controls[0]);
            using (var picture = UiAudit.Capture(form))
                picture.Save(Path.Combine(captureDirectory, "incoming-orders.png"), ImageFormat.Png);
            SelectCallBusinessArea(firstPage, "master-data");
            Assert.AreSame(orders, sections[0].Controls[0]);
            Assert.IsTrue(documents.Visible);
            SelectCallBusinessArea(firstPage, "orders");
            Assert.AreEqual("orders", state.ReadTab("CallDetails.View"));
            using (var settings = new FrmSettings(workspace))
            {
                settings.PrepareForBackgroundRun();
                await settings.PrepareAsync();
                var settingsPage = Field<SettingsPage>(settings, "settingsPage");
                var search = Field<CheckEdit>(settingsPage, "customerListSearchEdit");
                var arrows = Field<CheckEdit>(settingsPage, "customerViewArrowNavigationEdit");
                Assert.IsFalse(search.Checked);
                Assert.IsTrue(arrows.Checked);
                search.Checked = true;
                arrows.Checked = false;
                await settingsPage.SaveAsync(default);
                settingsPage.Apply(await workspace.Settings.LoadAsync());
                Assert.IsTrue(search.Checked);
                Assert.IsFalse(arrows.Checked);
                await settings.StopAsync();
            }
            Assert.IsFalse(firstOrders.OptionsFind.AlwaysVisible, "Geöffnete Listen behalten ihre Suchleiste.");
            form.Navigate("history");
            var second = await CreateWorkspaceCallAsync(services);
            await form.ObserveCallAsync(second);
            var secondPage = (CallDetailsPage)form.GetActiveDocumentView()!;
            Assert.AreEqual(second.Id, secondPage.Call.Id);
            await secondPage.PendingLoads;
            var secondFrame = Field<NavigationFrame>(secondPage, "tabs");
            Assert.AreEqual("masterTab", secondFrame.SelectedPage.Name);
            var secondOrdersTab = secondFrame.Pages.OfType<NavigationPage>().Single(tab => tab.Name == "orders");
            var secondOrders = secondOrdersTab.Controls.OfType<PartyOrderPage>().Single();
            var secondOrdersView = Field<DevExpress.XtraGrid.Views.Grid.GridView>(secondOrders, "masterView");
            Assert.IsTrue(secondOrdersView.OptionsFind.AlwaysVisible);
            var master = (NavigationPage)secondFrame.SelectedPage;
            secondFrame.SelectedPage = secondOrdersTab;
            Application.DoEvents();
            Assert.IsTrue(secondOrdersView.IsFindPanelVisible);
            secondOrdersView.ApplyFindFilter("G1");
            secondFrame.SelectedPage = master;
            secondFrame.SelectedPage = secondOrdersTab;
            Assert.AreEqual("G1", secondOrdersView.FindFilterText);
            secondFrame.SelectedPage = master;
            var masterButton = Field<Dictionary<NavigationPage, CheckButton>>(secondPage, "_viewButtons")[master];
            var arrow = new KeyEventArgs(Keys.Right);
            typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(masterButton, [arrow]);
            Assert.IsFalse(arrow.Handled);
            Assert.AreSame(master, secondFrame.SelectedPage);
            Assert.AreEqual("orders", state.ReadTab("CallDetails.View"));
            form.Navigate("history");
            typeof(MainForm).GetMethod("NavigateBack_Click", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(form, [form, null]);
            Assert.AreSame(secondPage, form.GetActiveDocumentView());
            Assert.AreEqual("masterTab", Field<NavigationFrame>(secondPage, "tabs").SelectedPage.Name);
            Assert.AreEqual(4, source.ReadCount);
            Assert.AreEqual("unique", (await workspace.History.GetCallAsync(second.Id))!.Lookup?.SelectionReason);
            using var provider = new System.Diagnostics.Tracing.EventSource("WawiCallPro-LexwarePro-BusinessCache");
            var options = new System.Diagnostics.Tracing.EventSourceOptions { Level = System.Diagnostics.Tracing.EventLevel.Informational };
            provider.Write("SourceLoad", options, new { dataType = "PartyOrder" });
            provider.Write("CacheHit", options, new { dataType = "PartyProject" });
            var messages = logs.Drain().Select(entry => entry.Message).ToArray();
            CollectionAssert.AreEquivalent(new[]
            {
                "Fachbereiche-Cache-Diagnose aktiv.",
                "Fachbereiche-Cache · Gespräch 1 · Aufträge · angefordert",
                "Fachbereiche-Cache · Gespräch 1 · Aufträge · angezeigt",
                "Fachbereiche-Cache · Gespräch 1 · Top-Artikel · angefordert",
                "Fachbereiche-Cache · Gespräch 1 · Top-Artikel · angezeigt",
                "Fachbereiche-Cache · Gespräch 1 · Projekte · angefordert",
                "Fachbereiche-Cache · Gespräch 1 · Projekte · angezeigt",
                "Fachbereiche-Cache · Gespräch 1 · Dokumente · angefordert",
                "Fachbereiche-Cache · Gespräch 1 · Dokumente · angezeigt",
                "Fachbereiche-Cache · Gespräch 2 · Aufträge · angefordert",
                "Fachbereiche-Cache · Gespräch 2 · Aufträge · angezeigt",
                "Fachbereiche-Cache · Gespräch 2 · Top-Artikel · angefordert",
                "Fachbereiche-Cache · Gespräch 2 · Top-Artikel · angezeigt",
                "Fachbereiche-Cache · Gespräch 2 · Projekte · angefordert",
                "Fachbereiche-Cache · Gespräch 2 · Projekte · angezeigt",
                "Fachbereiche-Cache · Gespräch 2 · Dokumente · angefordert",
                "Fachbereiche-Cache · Gespräch 2 · Dokumente · angezeigt",
                "Fachbereiche-Cache · Lexware-Abruf · Aufträge / Top-Artikel",
                "Fachbereiche-Cache · Cache-Treffer · Projekte"
            }, messages, string.Join(Environment.NewLine, messages));
            form.Navigate("history");
            await form.ObserveCallAsync(second with { Revision = 1, State = CallState.Ringing });
            Assert.IsInstanceOfType<HistoryPage>(form.GetActiveDocumentView());
            var incomingWindow = form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == second.Id);
            Assert.IsTrue(incomingWindow.Visible);
            Assert.AreEqual(FormWindowState.Minimized, incomingWindow.WindowState);

            var tabs = Field<DevExpress.XtraBars.Docking2010.Views.Tabbed.TabbedView>(form, "tabbedView");
            Assert.HasCount(4, tabs.Documents);
            await ReplaceMatchCacheAsync(services, company.Key, []);
            var withoutMatch = await BuildWorkspaceDecisionAsync(workspace);
            Assert.IsNull(withoutMatch.Selection);
            await secondPage.AcceptAsync(withoutMatch, default);
            Assert.HasCount(3, tabs.Documents);
            Assert.IsFalse(secondPage.IsDisposed);
            Assert.IsNull((await workspace.History.GetCallAsync(second.Id))!.Parties.SingleOrDefault(party => party.IsSelected));
            await ReplaceMatchCacheAsync(services, company.Key, [customer]);
            await secondPage.AcceptAsync(await BuildWorkspaceDecisionAsync(workspace), default);
            Assert.AreSame(secondPage, form.GetActiveDocumentView());
            Assert.HasCount(4, tabs.Documents);
            await form.PrepareToCloseAsync();
        }
        finally { workspace.BusinessCacheTrace = null; state.Reset(); }
    });

    [TestMethod]
    [DataRow("orders", CustomerStartView.TopArticles, "orders")]
    [DataRow("open-items", CustomerStartView.TopArticles, "top-items")]
    [DataRow("notesTab", CustomerStartView.TopArticles, "notesTab")]
    [DataRow(null, CustomerStartView.TopArticles, "top-items")]
    [DataRow(null, CustomerStartView.OpenItems, "masterTab")]
    public Task EndedConversationAllowsExplicitInlineSelectionAndKeepsNoteAndContactInHistory(
        string? savedView, CustomerStartView startView, string expectedReopen) => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        plugin.ViewDescriptors = PartyBusinessViews.Descriptors;
        using (var settings = new FrmSettings(workspace))
        {
            settings.PrepareForBackgroundRun();
            await settings.PrepareAsync();
            var settingsPage = Field<SettingsPage>(settings, "settingsPage");
            var startViewEdit = Field<ImageComboBoxEdit>(settingsPage, "customerStartViewEdit");
            Assert.AreEqual(CustomerStartView.MasterData, startViewEdit.EditValue);
            startViewEdit.EditValue = startView;
            await settingsPage.SaveAsync(default);
            settingsPage.Apply(await workspace.Settings.LoadAsync());
            Assert.AreEqual(startView, startViewEdit.EditValue);
            await settings.StopAsync();
        }
        var call = await CreateWorkspaceCallAsync(services);
        var persistence = services.GetRequiredService<ISipCallPersistence>();
        var ringing = await persistence.SaveAsync(call with { Revision = 1, State = CallState.Ringing, StateChangedAtUtc = call.StateChangedAtUtc.AddSeconds(1) });
        var endedAt = ringing.StateChangedAtUtc.AddSeconds(1);
        var ended = await persistence.SaveAsync(ringing with { Revision = 2, State = CallState.Ended,
            StateChangedAtUtc = endedAt, EndedAtUtc = endedAt, EndReason = CallEndReason.Missed });
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var contact = decision.Groups[1].Candidates.First(candidate => candidate.Party.OwnerExternalId is not null);
        using var host = new Form { Opacity = 0, ShowInTaskbar = false };
        using var page = new CallDetailsPage { Dock = DockStyle.Fill };
        host.Controls.Add(page);
        page.Bind(workspace, ringing);
        host.Show();
        page.DisplayLookupChoices(decision);
        await page.ObserveAsync(ended);
        var edit = Field<LookUpEdit>(page, "choiceEdit");
        Assert.IsTrue(edit.Visible);
        Assert.IsNull(edit.EditValue);
        Assert.IsNull(page.Context);
        edit.EditValue = contact.Party;
        await page.PendingLoads;
        Assert.AreEqual(contact.Party, page.Context?.Party);
        Assert.AreEqual(contact.Party, edit.EditValue);
        Assert.IsFalse(edit.Visible);
        await page.PendingLoads;
        Assert.IsTrue(Field<NavigationFrame>(page, "tabs").Pages.Cast<NavigationPage>().Any(tab => tab.Name == "orders" && tab.PageVisible));
        Assert.AreEqual(startView == CustomerStartView.TopArticles ? "top-items" : "masterTab",
            Field<NavigationFrame>(page, "tabs").SelectedPage.Name);
        page.Notes.SetDraft("G1 Testnotiz");
        await page.Notes.SaveAsync();
        await page.StopAsync();

        var stored = (await workspace.History.GetCallAsync(call.Id))!;
        Assert.AreEqual(CallState.Ended, stored.Call.State);
        Assert.AreEqual(contact.Party.Company, stored.Call.Company);
        Assert.AreEqual(contact.Party, stored.Parties.Single(candidate => candidate.IsSelected).Party);
        Assert.AreEqual("G1 Testnotiz", stored.Notes.Single().Text);

        var state = new AppUiState(workspace.Application, new(false),
            @"Software\WawiCallPro.Tests\CallTabs\" + Guid.NewGuid().ToString("N"));
        try
        {
            state.SaveTab("CallDetails.View", savedView);
            using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, state);
            form.PrepareForBackgroundRun();
            form.Show();
            form.Navigate("history");
            var history = (HistoryPage)form.GetActiveDocumentView()!;
            await history.ShowCallAsync(call.Id, default);
            Assert.IsTrue(history.OpenSelectedDetails());
            Field<SimpleButton>(history, "openConversationButton").PerformClick();
            await WaitForDialStateAsync(() => form.GetActiveDocumentView() is CallDetailsPage);
            var reopened = (CallDetailsPage)form.GetActiveDocumentView()!;
            await reopened.PendingLoads;
            Assert.AreEqual(contact.Party, reopened.Context?.Party);
            Assert.AreEqual(expectedReopen, Field<NavigationFrame>(reopened, "tabs").SelectedPage.Name);
            Assert.AreEqual(savedView, state.ReadTab("CallDetails.View"));
            await reopened.Notes.LoadAsync();
            Assert.AreEqual("G1 Testnotiz", reopened.Notes.Notes.Single().Text);
            form.Navigate("history");
            await form.OpenHistoricalConversationAsync(call.Id);
            Assert.AreSame(reopened, form.GetActiveDocumentView());
            Assert.AreEqual(stored.Storage, (await workspace.History.GetCallAsync(call.Id))?.Storage);
            await reopened.StopAsync();
        }
        finally { state.Reset(); }
    });
    [TestMethod]
    public Task CallWorkspacesKeepMainEditsAndHaveIndependentPartyContextsAndHistory() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var companies = await workspace.Directory.GetCompaniesAsync();
        await workspace.Companies.SelectAsync(companies[0]);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        await form.OpenPartyAsync(new(companies[0].Key, PartyKind.Customer, "01"));
        var original = plugin.CreatedControls.ToArray(); foreach (var control in original) control.Tag = true;
        var call = await CreateWorkspaceCallAsync(services);
        await form.ObserveCallAsync(call);
        var page = Field<Dictionary<Guid, (DevExpress.XtraBars.Docking2010.Views.BaseDocument Document, CallDetailsPage Page)>>(form, "_callPages")[call.Id].Page;
        var lookup = form.PhoneWindows<FrmCallerLookup>().Single(lookup => lookup.CallId == call.Id);
        var decision = workspace.CallerDecisions.Choose(lookup.Page.Decision!, new(companies[1].Key, PartyKind.Customer, "01"));
        Assert.IsNull(page.Context);
        Assert.Contains("Auswahl erforderlich", Field<LabelControl>(page, "selectionLabel").Text);
        await page.AcceptAsync(decision, CancellationToken.None); await page.PendingLoads;
        Assert.AreEqual(call.Id, page.Context!.CallId); Assert.AreEqual(companies[1].Key, page.Context.Party.Company);
        Assert.HasCount(original.Length + 2, plugin.CreatedControls);
        SelectCallBusinessArea(page, "orders");
        await page.PendingLoads;
        var frame = Field<NavigationFrame>(page, "tabs");
        var orders = frame.SelectedPage.Controls.Cast<Control>().Single();
        orders.Tag = true;
        SelectCallBusinessArea(page, "master-data");
        SelectCallBusinessArea(page, "orders");
        await page.PendingLoads;
        Assert.AreSame(orders, frame.SelectedPage.Controls.Cast<Control>().Single());
        Assert.AreEqual(true, orders.Tag);
        await page.RefreshDataAsync();
        Assert.AreSame(orders, frame.SelectedPage.Controls.Cast<Control>().Single(), "Refreshing must preserve unsaved edits.");
        orders.Tag = false;
        var ordersTab = frame.SelectedPage;
        await page.RefreshDataAsync();
        Assert.AreSame(ordersTab, frame.SelectedPage);
        Assert.AreNotSame(orders, ordersTab.Controls.Cast<Control>().Single());
        Assert.IsTrue(orders.IsDisposed);
        Assert.AreEqual(companies[0].Key, workspace.Companies.Current.Company!.Key);
        Assert.IsTrue(original.All(control => !control.IsDisposed));
        Assert.AreEqual(companies[1].Key, (await workspace.History.GetCallAsync(call.Id))!.Call.Company);
        Assert.ThrowsExactly<UnsavedPluginChangesException>(form.EnsureViewsCanClose);
        foreach (var control in original) control.Tag = false;
        var second = await CreateWorkspaceCallAsync(services); await form.ObserveCallAsync(second);
        var other = Field<Dictionary<Guid, (DevExpress.XtraBars.Docking2010.Views.BaseDocument Document, CallDetailsPage Page)>>(form, "_callPages")[second.Id].Page;
        var otherDecision = form.PhoneWindows<FrmCallerLookup>().Single(lookup => lookup.CallId == second.Id).Page.Decision!;
        await other.AcceptAsync(workspace.CallerDecisions.Choose(otherDecision, new(companies[0].Key, PartyKind.Customer, "01")), CancellationToken.None);
        await other.PendingLoads;
        Assert.AreNotEqual(page.Context.CallId, other.Context!.CallId); Assert.AreNotEqual(page.Context.Party.Company, other.Context.Party.Company);
        plugin.CreatedControls.Except(original).First(control => !control.IsDisposed).Tag = true;
        Assert.ThrowsExactly<UnsavedPluginChangesException>(form.EnsureViewsCanClose);
        foreach (var control in plugin.CreatedControls.Where(control => !control.IsDisposed)) control.Tag = false;
        await form.PrepareToCloseAsync();
        Assert.AreEqual(plugin.Created, plugin.Disposed);
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task LateCallDetailsCannotPublishAfterSelectionChangeOrCallEnd(bool endCall) => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var call = await CreateWorkspaceCallAsync(services);
        using var page = new CallDetailsPage(); page.Bind(workspace, call);
        using var shell = new Form { Opacity = 0, ShowInTaskbar = false };
        shell.Controls.Add(page); page.Dock = DockStyle.Fill;
        var result = await BuildWorkspaceDecisionAsync(workspace);
        var first = result.Groups[0].Candidates.First().Party;
        var second = result.Groups[1].Candidates.First().Party;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ((TestDirectory)workspace.Directory).ReadParty = async (party, token) =>
        { if (party == first) { entered.TrySetResult(); await release.Task; } return new() { Key = party, DisplayName = party == first ? "Late A" : "Current B" }; };
        await page.AcceptAsync(workspace.CallerDecisions.Choose(result, first), CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (endCall) await page.ObserveAsync(call with { Revision = 1, State = CallState.Ended });
        else await page.AcceptAsync(workspace.CallerDecisions.Choose(result, second), CancellationToken.None);
        release.SetResult(); await page.PendingLoads;
        Assert.DoesNotContain("Late A", Field<LabelControl>(page, "detailsLabel").Text);
        Assert.DoesNotContain("Late A", Field<LabelControl>(page, "selectionLabel").Text);
        if (!endCall) { Assert.Contains("Current B", Field<LabelControl>(page, "selectionLabel").Text); Assert.AreEqual(second, page.Context!.Party); }
        else Assert.AreEqual(0, plugin.Created);
        await page.StopAsync();
    });

    [TestMethod]
    public Task LateAsyncPluginViewIsDisposedAndDirtyCallTabsBlockClosing() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var call = await CreateWorkspaceCallAsync(services);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var first = decision.Groups[0].Candidates.Single(candidate => candidate.Party.Kind == PartyKind.SupplierContact).Party;
        var next = decision.Groups[1].Candidates.Single(candidate => candidate.Party.Kind == PartyKind.SupplierContact).Party;
        var firstOwner = new PartyKey(first.Company, PartyKind.Supplier, first.OwnerExternalId!);
        var nextOwner = new PartyKey(next.Company, PartyKind.Supplier, next.OwnerExternalId!);
        using var page = new CallDetailsPage(); page.Bind(workspace, call);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken firstRequest = default;
        plugin.CreateAsync = async (id, party, token) =>
        { if (party == firstOwner) { firstRequest = token; entered.TrySetResult(); await release.Task; } return plugin.CreateView(id, party); };
        await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, first), CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, next), CancellationToken.None);
        Assert.IsTrue(firstRequest.IsCancellationRequested);
        await WaitForDialStateAsync(() => Field<NavigationFrame>(page, "tabs").Pages.Cast<NavigationPage>().Any(tab => tab.Name == "orders" && tab.PageVisible));
        SelectCallBusinessArea(page, "orders");
        SelectCallBusinessArea(page, "master");
        SelectCallBusinessArea(page, "master-data");
        release.SetResult(); await page.PendingLoads;
        Assert.AreEqual(2, plugin.Disposed); Assert.AreEqual(4, plugin.Created);
        var tabs = Field<NavigationFrame>(page, "tabs");
        var contextualTabs = tabs.Pages.Cast<NavigationPage>().Where(tab => tab.Tag is CallViewContext).ToArray();
        var mailTabs = contextualTabs.Where(tab => tab.Controls.OfType<MailPage>().Any()).ToArray();
        CollectionAssert.AreEquivalent(new[] { first, next }, mailTabs.Select(tab => ((CallViewContext)tab.Tag!).Party).ToArray());
        Assert.HasCount(contextualTabs.Length, mailTabs);
        var frame = Field<NavigationFrame>(page, "tabs");
        Assert.AreEqual("masterTab", frame.SelectedPage.Name);
        var livePluginControls = plugin.CreatedControls.Where(control => !control.IsDisposed).ToArray();
        Assert.HasCount(2, livePluginControls);
        Assert.IsTrue(plugin.CreatedControls.Zip(plugin.CreatedParties).All(pair => pair.Second ==
            (pair.First.IsDisposed ? firstOwner : nextOwner)));
        Assert.IsTrue(livePluginControls.All(control => frame.Pages.Cast<NavigationPage>().Contains(control.Parent)));
        plugin.CreatedControls.First(control => !control.IsDisposed).Tag = true;
        Assert.IsTrue(page.HasUnsavedChanges);
        await Assert.ThrowsExactlyAsync<UnsavedPluginChangesException>(() =>
            page.AcceptAsync(workspace.CallerDecisions.Choose(decision, first), default));
        Assert.AreEqual(next, page.Context!.Party);
        Assert.AreEqual(next, (await workspace.History.GetCallAsync(call.Id))!.Parties.Single(party => party.IsSelected).Party);
        foreach (var control in plugin.CreatedControls.Where(control => !control.IsDisposed)) control.Tag = false;
        SelectCallBusinessArea(page, "orders");
        var savedOrders = frame.SelectedPage.Controls[0];
        await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, first), default);
        await page.PendingLoads;
        await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, next), default);
        await page.PendingLoads;
        SelectCallBusinessArea(page, "orders");
        Assert.AreSame(savedOrders, frame.SelectedPage.Controls[0]);
        await page.StopAsync(); Assert.AreEqual(plugin.Created, plugin.Disposed);
    });

    private sealed class ConversationDocumentsFixture(IBusinessDirectory directory, bool empty = false, bool fail = false) : IBusinessDirectory, IPartyDocumentSource
    {
        public Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken token) => directory.GetCompaniesAsync(token);
        public Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken token) => directory.GetCapabilitiesAsync(company, token);
        public Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken token) => directory.GetPartiesAsync(query, token);
        public Task<Party?> GetPartyAsync(PartyKey key, CancellationToken token) => directory.GetPartyAsync(key, token);
        public Task<PartyBusinessList<PartyDocument>> GetDocumentsAsync(PartyKey party, string? number, CancellationToken token) =>
            fail ? Task.FromException<PartyBusinessList<PartyDocument>>(new IOException("Fixture"))
                : Task.FromResult(new PartyBusinessList<PartyDocument>(empty ? []
                    : [new("Auftragsbestätigung", "Baugruppe", "A-101", new DateTime(2026, 12, 4))]));
    }

    private static void SelectCallBusinessArea(CallDetailsPage page, string id)
    {
        var tabs = Field<NavigationFrame>(page, "tabs");
        page.ChooseCallView(tabs.Pages.Cast<NavigationPage>()
            .Single(tab => tab.PageVisible && tab.Name == (id == "master-data" ? "masterTab" : id)));
    }

    [TestMethod]
    [DataRow(1140, 10F, 1F, "The Bezier")]
    [DataRow(720, 15F, 1.5F, "Office 2019 Black")]
    public Task SelectedBusinessAreaShowsLoadAndErrorAndCanRetry(int width, float fontSize, float scale, string skin) =>
        WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var look = DevExpress.LookAndFeel.UserLookAndFeel.Default;
        var oldSkin = look.ActiveSkinName;
        var oldPalette = look.ActiveSvgPaletteName;
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearance = AppearanceObject.DefaultFont;
        using var font = new Font("Segoe UI", fontSize);
        try
        {
            look.SetSkinStyle(skin);
            WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
            await SeedCallerCachesAsync(workspace, services);
            using var host = new FrmCallerLookup { Font = font };
            host.PrepareForBackgroundRun();
            foreach (Control child in host.Controls.Cast<Control>().ToArray()) child.Dispose();
            host.ClientSize = new Size(width, 630);
            using var page = new CallDetailsPage { Dock = DockStyle.Fill };
            plugin.ViewDescriptors = [new("orders", "Aufträge"), new("projects", "Projekte")];
            host.Controls.Add(page);
            host.Show();
            if (scale != 1F) host.Scale(new SizeF(scale, scale));
            page.Bind(workspace, await CreateWorkspaceCallAsync(services));
            var decision = await BuildWorkspaceDecisionAsync(workspace);
            var masterRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseProjects = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            plugin.CreateAsync = async (id, party, token) =>
            {
                if (id == "projects")
                {
                    await releaseProjects.Task.WaitAsync(token);
                    return await PartyBusinessViews.CreateProjectsAsync(new ProjectsFixture(new([])), party, new(2026, 12, 4), token);
                }
                await release.Task.WaitAsync(token);
                throw new InvalidOperationException("Internal test detail");
            };
            ((TestDirectory)workspace.Directory).ReadParty = async (party, token) =>
            {
                await masterRelease.Task.WaitAsync(token);
                return new Party { Key = party, DisplayName = "Testkunde" };
            };
            await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, decision.Groups[0].Candidates.Single(candidate => candidate.Party.Kind == PartyKind.Customer).Party), default);
            var frame = Field<NavigationFrame>(page, "tabs");
            var progress = Field<DevExpress.XtraWaitForm.ProgressPanel>(page, "viewLoadProgress");
            try
            {
                Assert.IsTrue(progress.Visible);
                Assert.AreEqual("Stammdaten werden geladen", progress.AccessibleName);
                Assert.AreEqual(progress.Parent!.ClientSize.Width / 2, progress.Left + progress.Width / 2, 1);
                Assert.IsTrue(frame.Visible);
                Assert.IsFalse(frame.Enabled);
                Assert.AreEqual(DevExpress.Utils.Animation.WaitingAnimatorType.Ring, progress.WaitAnimationType);
            }
            finally { masterRelease.TrySetResult(); }
            await WaitForDialStateAsync(() => progress.AccessibleName == "Fachbereiche werden geladen");
            SelectCallBusinessArea(page, "orders");
            var ordersPage = frame.SelectedPage;
            Assert.AreEqual("orders", ordersPage.Name);
            await WaitForDialStateAsync(() => progress.Visible);
            Assert.AreEqual("Fachbereiche werden geladen", progress.AccessibleName);
            Assert.IsEmpty(ordersPage.Controls);
            Assert.IsTrue(frame.Visible);
            Assert.IsFalse(frame.Enabled);
            var loadingFrameBounds = progress.Parent!.Bounds;
            var captureDirectory = Path.Combine(RenderOutput(), "call-loading");
            Directory.CreateDirectory(captureDirectory);
            await Task.Delay(350);
            using (var picture = UiAudit.Capture(host, progress.Parent))
                picture.Save(Path.Combine(captureDirectory, $"orders-loading-{width}.png"), ImageFormat.Png);

            SelectCallBusinessArea(page, "master-data");
            Assert.IsTrue(progress.Visible);
            Assert.AreEqual("masterTab", frame.SelectedPage.Name);
            release.SetResult();
            await WaitForDialStateAsync(() => ordersPage.Controls.OfType<LabelControl>().Any());
            Assert.IsTrue(progress.Visible);
            Assert.IsFalse(frame.Enabled);
            releaseProjects.SetResult();
            await page.PendingLoads;
            Assert.IsFalse(progress.Visible);
            Assert.IsTrue(frame.Visible);
            Assert.IsTrue(frame.Enabled);
            Assert.AreEqual(loadingFrameBounds, frame.Bounds);
            var message = ordersPage.Controls.OfType<LabelControl>().Single();
            Assert.Contains("konnte nicht geladen werden", message.Text);
            Assert.DoesNotContain("Internal test detail", message.Text);

            var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            plugin.CreateAsync = async (_, party, token) =>
            {
                await retry.Task.WaitAsync(token);
                return await PartyBusinessViews.CreateOrdersAsync(new AcceptanceOrders(party, new(2026, 12, 4)),
                    party, new(2026, 12, 4), token);
            };
            SelectCallBusinessArea(page, "master-data");
            SelectCallBusinessArea(page, "orders");
            await WaitForDialStateAsync(() => progress.Visible);
            SelectCallBusinessArea(page, "master-data");
            retry.SetResult();
            await page.PendingLoads;
            Assert.AreEqual("masterTab", frame.SelectedPage.Name);
            Assert.IsFalse(ordersPage.Visible);
            var orders = (PartyOrderPage)ordersPage.Controls[0];
            Assert.IsFalse(progress.Visible);
            SelectCallBusinessArea(page, "orders");
            Assert.AreSame(ordersPage, frame.SelectedPage);
            Assert.IsTrue(message.IsDisposed);
            Assert.AreEqual(3, Field<DevExpress.XtraGrid.Views.Grid.GridView>(orders, "masterView").DataRowCount);
            using (var picture = UiAudit.Capture(host))
                picture.Save(Path.Combine(captureDirectory, $"orders-loaded-{width}.png"), ImageFormat.Png);
            await page.StopAsync();
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            AppearanceObject.DefaultFont = oldAppearance;
            if (string.IsNullOrEmpty(oldPalette)) look.SetSkinStyle(oldSkin);
            else look.SetSkinStyle(oldSkin, oldPalette);
        }
    });

    [TestMethod]
    [DataRow(900, 10F, "The Bezier", 1)]
    [DataRow(520, 16F, "Office 2019 Black", 1)]
    [DataRow(520, 16F, "Office 2019 Black", 0)]
    [DataRow(520, 16F, "Office 2019 Black", 24)]
    public Task MasterDataEditUsesPluginOwnerAndRetainsDraftAcrossBusinessAreas(int width, float fontSize, string skin, int addressCount) =>
        WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var contact = decision.Groups[1].Candidates.Single(candidate => candidate.Party.Kind == PartyKind.SupplierContact).Party;
        var owner = new PartyKey(contact.Company, PartyKind.Supplier, contact.OwnerExternalId!);
        var source = new MasterDataDirectoryFixture(workspace.Directory, owner, addressCount);
        plugin.ProductLine = contact.Company.ProductLine;
        plugin.MasterData = source;
        plugin.ViewDescriptors = PartyBusinessViews.RecordViews;
        var documentsStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDocuments = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var documentRequests = 0;
        async Task<IPluginViewLease> LoadDocumentsAsync(PartyKey party, CancellationToken token)
        {
            documentRequests++;
            documentsStarted.TrySetResult();
            await releaseDocuments.Task.WaitAsync(token);
            return await PartyBusinessViews.CreateDocumentsAsync(
                new ConversationDocumentsFixture(workspace.Directory, empty: addressCount == 0, fail: addressCount == 24), party, token);
        }
        plugin.CreateAsync = async (id, party, token) => id switch
        {
            "master-data" => PartyBusinessViews.CreatePartyRecord(contact,
                [source.Current.Party, (await workspace.Directory.GetPartyAsync(contact, token))!],
                [new PartyRecordSection("Zahlungskonditionen",
                    [new("Zahlungsziel", "30 Tage", false), new("Vermerk", "")], (_, _) => Task.CompletedTask)
                    { IsAdditional = true }]),
            "documents" => await LoadDocumentsAsync(party, token),
            _ => await PartyBusinessViews.CreateOrdersAsync(new AcceptanceOrders(owner, new(2026, 12, 4)), party, new(2026, 12, 4), token)
        };
        using var font = new Font("Segoe UI", fontSize);
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
        try
        {
            DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
            using var host = new FrmCallerLookup { Font = font };
            host.PrepareForBackgroundRun();
            foreach (Control child in host.Controls.Cast<Control>().ToArray()) child.Dispose();
            host.Controls.Clear();
            using var page = new CallDetailsPage { Dock = DockStyle.Fill };
            page.Bind(workspace, await CreateWorkspaceCallAsync(services));
            host.Controls.Add(page);
            host.Show();
            host.MinimumSize = Size.Empty;
            host.ClientSize = new Size(width, 720);
            var output = Path.Combine(RenderOutput(), "call-master-data");
            Directory.CreateDirectory(output);
            var releaseMasterData = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            source.BeforeRead = releaseMasterData.Task;
            await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, contact), default);
            var progress = Field<DevExpress.XtraWaitForm.ProgressPanel>(page, "viewLoadProgress");
            var frame = Field<NavigationFrame>(page, "tabs");
            var overlay = Field<TableLayoutPanel>(page, "viewLoadingLayout");
            var documentsProgress = Field<DevExpress.XtraWaitForm.ProgressPanel>(page, "documentsLoadProgress");
            var documentsSection = Field<CollapsibleSection>(page, "documentsSection");
            var editor = Field<PartyMasterDataEditor>(page, "masterEditor");
            var phone = Field<TextEdit>(editor, "telephoneEdit");
            var recordHost = Field<TableLayoutPanel>(page, "recordHost");
            var readyOnReveal = false;
            overlay.VisibleChanged += (_, _) =>
            {
                if (!overlay.Visible)
                    readyOnReveal = frame.Enabled && editor.Visible && editor.IsHandleCreated
                        && recordHost.Controls.Count == 1 && recordHost.Controls[0].IsHandleCreated;
            };
            try
            {
                Assert.IsTrue(progress.Visible);
                Assert.IsTrue(page.ClientRectangle.Contains(page.RectangleToClient(progress.RectangleToScreen(progress.ClientRectangle))));
                Assert.IsTrue(frame.Visible);
                Assert.IsFalse(frame.Enabled);
                Assert.AreEqual(frame.Bounds, overlay.Bounds);
                const uint firstSibling = 0;
                Assert.AreEqual(overlay.Handle, GetWindow(frame.Handle, firstSibling));
                Assert.IsFalse(Field<CollapsibleSection>(page, "masterEditorSection").Visible);
                await Task.Delay(350);
                using var loadingShot = UiAudit.Capture(host, overlay);
                loadingShot.Save(Path.Combine(output, $"master-data-loading-{width}-{addressCount}.png"), ImageFormat.Png);
                releaseMasterData.TrySetResult();
                await documentsStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.AreEqual(1, recordHost.Controls.Count);
                Assert.IsTrue(editor.Visible && editor.IsHandleCreated);
                Assert.IsTrue(recordHost.Controls[0].IsHandleCreated);
                Assert.IsTrue(progress.Visible);
                Assert.AreEqual("Fachbereiche werden geladen", progress.AccessibleName);
                Assert.IsFalse(frame.Enabled || readyOnReveal || documentsProgress.Visible);
                Assert.AreEqual(1, documentRequests);
                await Task.Delay(350);
                using var documentsShot = UiAudit.Capture(host, overlay);
                documentsShot.Save(Path.Combine(output, $"documents-loading-{width}-{addressCount}.png"), ImageFormat.Png);
            }
            finally
            {
                releaseMasterData.TrySetResult();
                releaseDocuments.TrySetResult();
            }
            await page.PendingLoads;
            Assert.IsFalse(progress.Visible);
            Assert.IsFalse(documentsProgress.Visible);
            Assert.IsTrue(frame.Visible);
            Assert.IsTrue(readyOnReveal);
            Assert.IsTrue(editor.Visible);
            var editorSection = Field<CollapsibleSection>(page, "masterEditorSection");
            Assert.AreEqual("Stammdaten", editorSection.Caption);
            Assert.IsTrue(editorSection.Expanded);
            using (var loadedShot = UiAudit.Capture(host))
                loadedShot.Save(Path.Combine(output, $"master-data-expanded-{width}-{addressCount}.png"), ImageFormat.Png);
            Assert.AreEqual("00017", Field<LabelControl>(editor, "numberValue").Text);
            Assert.AreEqual(owner, source.Opened);
            var save = Field<SimpleButton>(editor, "saveButton");
            var cancel = Field<SimpleButton>(editor, "cancelButton");
            var scroll = Field<XtraScrollableControl>(page, "detailsScroll");
            Assert.IsTrue(save.Visible && cancel.Visible);
            Assert.IsFalse(save.Enabled || cancel.Enabled);
            var actionBounds = (save.Bounds, cancel.Bounds);
            scroll.ScrollControlIntoView(cancel);
            Application.DoEvents();
            using (var cleanShot = UiAudit.Capture(host))
                cleanShot.Save(Path.Combine(output, $"master-data-clean-{width}-{fontSize:0}-{addressCount}.png"), ImageFormat.Png);
            phone.Text = "030555200";
            Assert.IsTrue(page.HasUnsavedChanges);
            Assert.IsTrue(save.Enabled && cancel.Enabled);
            Assert.AreEqual(actionBounds, (save.Bounds, cancel.Bounds));
            editorSection.Expanded = false;
            Assert.IsFalse(editorSection.Content.Visible);
            editorSection.Expanded = true;
            Assert.AreEqual("030555200", phone.Text);
            SelectCallBusinessArea(page, "orders");
            await page.PendingLoads;
            SelectCallBusinessArea(page, "master-data");
            Assert.AreEqual("030555200", phone.Text);
            host.PerformLayout();
            Application.DoEvents();
            scroll.ScrollControlIntoView(cancel);
            Application.DoEvents();
            var saveBounds = page.RectangleToClient(save.RectangleToScreen(save.ClientRectangle));
            Assert.IsTrue(page.ClientRectangle.Contains(saveBounds),
                $"Save is outside the viewport: {saveBounds} in {page.ClientRectangle}.");
            var inputPanel = Field<TableLayoutPanel>(editor, "fieldsPanel");
            Assert.IsTrue(inputPanel.ClientRectangle.Contains(inputPanel.RectangleToClient(cancel.RectangleToScreen(cancel.ClientRectangle))));
            var email = Field<TextEdit>(editor, "emailEdit");
            var emailBounds = inputPanel.RectangleToClient(email.RectangleToScreen(email.ClientRectangle));
            Assert.IsTrue(inputPanel.ClientRectangle.Contains(emailBounds),
                $"E-mail is outside the input area: {emailBounds} in {inputPanel.ClientRectangle}.");
            using (var shot = UiAudit.Capture(host))
                shot.Save(Path.Combine(output, $"master-data-{width}-{fontSize:0}-{addressCount}.png"), ImageFormat.Png);

            var record = recordHost.Controls.OfType<PartyRecordPage>().Single();
            var sections = Field<TableLayoutPanel>(record, "details").Controls.OfType<CollapsibleSection>();
            var partnerSection = sections.Single(item => item.Caption == "Geschäftspartner");
            var partner = partnerSection.Content.Controls.OfType<TableLayoutPanel>().Single();
            var partnerLabel = partner.Controls.OfType<LabelControl>().Single(label => label.Text == "Name");
            var partnerValue = partner.GetControlFromPosition(1, partner.GetRow(partnerLabel))!;
            Assert.AreEqual(partnerValue.PointToScreen(Point.Empty).X, email.PointToScreen(Point.Empty).X,
                "Eingabespalte und Stammdatenwerte müssen bündig sein.");
            Assert.IsTrue(sections.Any(item => item.Caption == $"Anschriften ({addressCount})"));
            var header = sections.Single(item => item.Caption == "Zahlungskonditionen");
            var labelLeft = partnerLabel.PointToScreen(Point.Empty).X;
            Assert.AreEqual(labelLeft, SectionTitleLeft(partnerSection));
            Assert.AreEqual(labelLeft, SectionTitleLeft(editorSection));
            Assert.AreEqual(labelLeft, SectionTitleLeft(documentsSection));
            Assert.IsTrue(inputPanel.Controls.OfType<LabelControl>().Where(label => inputPanel.GetColumn(label) == 0)
                .All(label => label.PointToScreen(Point.Empty).X == labelLeft));
            var title = Field<LabelControl>(page, "selectionLabel");
            scroll.AutoScrollPosition = Point.Empty;
            var titleAtTop = title.PointToScreen(Point.Empty).Y;
            Assert.IsTrue(scroll.VerticalScroll.Visible);
            Assert.IsFalse(scroll.HorizontalScroll.Visible);
            Assert.IsFalse(page.VerticalScroll.Visible);
            scroll.ScrollControlIntoView(header);
            header.Expanded = true;
            Application.DoEvents();
            Assert.IsTrue(header.Content.Visible && partnerSection.Content.Visible && editorSection.Content.Visible);
            var terms = header.Content.Controls.OfType<TableLayoutPanel>().Single()
                .Controls.OfType<TableLayoutPanel>().Single();
            var remark = terms.Controls.OfType<TextEdit>().Single();
            Assert.AreEqual(email.PointToScreen(Point.Empty).X, remark.PointToScreen(Point.Empty).X);
            Assert.AreEqual(email.PointToScreen(Point.Empty).X, partnerValue.PointToScreen(Point.Empty).X);
            remark.Text = "Entwurf";
            var termButtons = terms.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<SimpleButton>().ToArray();
            Assert.AreEqual(termButtons[0].Size, termButtons[1].Size);
            Assert.AreEqual(termButtons.Max(button => Math.Max(button.CalcBestSize().Height,
                TextRenderer.MeasureText(button.Text, button.Font).Height)), termButtons[0].Height);
            foreach (var button in termButtons)
                Assert.AreEqual(button.LogicalToDeviceUnits(12), button.Padding.Left);
            scroll.ScrollControlIntoView(termButtons[1]);
            Application.DoEvents();
            var viewport = scroll.RectangleToScreen(scroll.ClientRectangle);
            using (var shot = UiAudit.Capture(host))
                shot.Save(Path.Combine(output, $"master-data-plugin-buttons-{width}-{fontSize:0}-{addressCount}.png"), ImageFormat.Png);
            var inputBottom = remark.RectangleToScreen(remark.ClientRectangle).Bottom;
            foreach (var button in termButtons)
            {
                var buttonBounds = button.RectangleToScreen(button.ClientRectangle);
                Assert.IsTrue(viewport.Contains(buttonBounds), $"{button.Text} liegt bei {buttonBounds} außerhalb von {viewport}.");
                Assert.IsGreaterThanOrEqualTo(inputBottom, buttonBounds.Top, $"{button.Text} überdeckt die Eingabe.");
            }
            termButtons.Single(button => button.Text == "Abbrechen").PerformClick();
            Assert.AreEqual("", remark.Text);
            Assert.AreSame(Field<TableLayoutPanel>(page, "masterContent"), recordHost.Parent);
            var documentHost = Field<Dictionary<PartyKey, Panel>>(page, "_documentHosts")[owner];
            Assert.IsTrue(documentsSection.Expanded);
            if (addressCount == 0)
            {
                var list = documentHost.Controls.OfType<PartyBusinessListPage>().Single();
                Assert.IsTrue(Field<LabelControl>(list, "status").Text.Contains("Keine Dokumente gefunden."));
                Assert.AreEqual(0, Field<DevExpress.XtraGrid.Views.Grid.GridView>(list, "view").DataRowCount);
            }
            if (addressCount == 24)
                Assert.IsTrue(documentHost.Controls.OfType<LabelControl>().Single().Text.Contains("Fachansicht konnte nicht geladen werden."));
            scroll.ScrollControlIntoView(documentsSection);
            Application.DoEvents();
            Assert.IsTrue(scroll.RectangleToScreen(scroll.ClientRectangle)
                .Contains(documentsSection.RectangleToScreen(documentsSection.ClientRectangle)));
            Assert.IsLessThan(titleAtTop, title.PointToScreen(Point.Empty).Y);
            using (var shot = UiAudit.Capture(host))
                shot.Save(Path.Combine(output, $"master-data-sections-{width}-{fontSize:0}-{addressCount}.png"), ImageFormat.Png);

            save.PerformClick();
            await page.PendingLoads;
            Assert.AreEqual(owner, source.Written);
            Assert.AreEqual("030555200", source.Current.Fields.Telephone);
            Assert.IsTrue(editor.Visible);
            Assert.IsFalse(page.HasUnsavedChanges);
            Assert.AreEqual(contact, page.Context!.Party);
            if (width == 900)
            {
                const string draftTelephone = "030555201";
                phone.Text = draftTelephone;
                var buttons = Field<Dictionary<NavigationPage, CheckButton>>(page, "_viewButtons");
                var masterButton = buttons.Single(item => item.Key.Name == "masterTab").Value;
                var notesButton = buttons.Single(item => item.Key.Name == "notesTab").Value;
                var originalClientSize = host.ClientSize;
                var originalButtonSizes = (masterButton.Size, save.Size);
                var notifyDpi = typeof(Control).GetMethod("OnDpiChangedAfterParent", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var measuredButtons = buttons.Values.Cast<SimpleButton>().Append(save)
                    .Append(Field<SimpleButton>(editor, "cancelButton")).ToArray();
                var previous = 1F;
                foreach (var scale in new[] { 1.25F, 1.5F, 2F, 1F })
                {
                    host.Scale(new SizeF(scale / previous, scale / previous));
                    host.ClientSize = new Size((int)(originalClientSize.Width * scale), (int)(originalClientSize.Height * scale));
                    previous = scale;
                    foreach (var button in measuredButtons) notifyDpi.Invoke(button, [EventArgs.Empty]);
                    notifyDpi.Invoke(page, [EventArgs.Empty]);
                    Application.DoEvents();
                    scroll.ScrollControlIntoView(save);
                    Application.DoEvents();
                    Assert.AreSame(masterButton.Parent, notesButton.Parent);
                    Assert.IsGreaterThan(masterButton.PointToScreen(Point.Empty).X, notesButton.PointToScreen(Point.Empty).X);
                    Assert.IsTrue(masterButton.Checked);
                    Assert.AreEqual(draftTelephone, phone.Text);
                    Assert.IsTrue(save.Enabled && page.HasUnsavedChanges);
                    var scaledSections = Field<TableLayoutPanel>(recordHost.Controls.OfType<PartyRecordPage>().Single(), "details")
                        .Controls.OfType<CollapsibleSection>().Append(documentsSection);
                    var masterLabel = inputPanel.Controls.OfType<LabelControl>().First(label => inputPanel.GetColumn(label) == 0);
                    var scaledLabelLeft = masterLabel.PointToScreen(Point.Empty).X;
                    Assert.AreEqual(scaledLabelLeft, SectionTitleLeft(editorSection));
                    Assert.IsTrue(scaledSections.All(section => SectionTitleLeft(section) == scaledLabelLeft));
                    Assert.IsTrue(scroll.RectangleToScreen(scroll.ClientRectangle)
                        .Contains(save.RectangleToScreen(save.ClientRectangle)));
                    using var shot = UiAudit.Capture(host);
                    shot.Save(Path.Combine(output, $"master-data-draft-scale-{(int)(scale * 100)}.png"), ImageFormat.Png);
                }
                Assert.AreEqual(originalButtonSizes, (masterButton.Size, save.Size));
            }
            await page.StopAsync();
        }
        finally
        {
            DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin);
            WindowsFormsSettings.DefaultFont = oldFont;
            AppearanceObject.DefaultFont = oldAppearance;
        }
    }, configure: services => services.AddSingleton<IPartyMasterDataAccess, PartyMasterDataAccess>());

    private sealed class MasterDataDirectoryFixture(IBusinessDirectory source, PartyKey owner, int addressCount = 1) : IPartyMasterDataDirectory
    {
        private static readonly PartyAddress Address = new()
        {
            ExternalId = "test-address", Kind = AddressKind.Billing, CompanyName = "Testlieferant",
            Street = "Testweg", PostalCode = "12345", City = "Berlin", Email = "test@example.invalid"
        };
        public PartyMasterData Current { get; private set; } = new(new Party
        {
            Key = owner, DisplayName = "Testlieferant", Number = "00017", Email = addressCount > 0 ? Address.Email : null,
            Addresses = [.. Enumerable.Range(0, addressCount).Select(index => index == 0 ? Address : Address with
            {
                ExternalId = $"alternate-{index}", Kind = AddressKind.Additional,
                Street = $"Langer Testweg zur zweiten Warenannahme, Gebäude {index}"
            })]
        }, addressCount == 0 ? new PartyAddress { ExternalId = "test-address", Kind = AddressKind.Billing } : Address);
        public PartyKey? Opened { get; private set; }
        public PartyKey? Written { get; private set; }
        public Task BeforeRead { get; set; } = Task.CompletedTask;

        public async Task<PartyMasterData?> GetMasterDataAsync(PartyKey key, CancellationToken cancellationToken)
        {
            await BeforeRead.WaitAsync(cancellationToken);
            Opened = key;
            return key == Current.Party.Key ? Current : null;
        }

        public Task<PartyMasterData> SaveMasterDataAsync(PartyMasterData original, PartyMasterFields changes, CancellationToken cancellationToken)
        {
            Written = original.Party.Key;
            var address = original.Address with
            {
                Phones = [new(changes.Telephone, PhoneKind.Telephone, new("fixture", "1", "szTel1"))]
            };
            Current = new PartyMasterData(original.Party with { Addresses = [address] }, address);
            return Task.FromResult(Current);
        }

        public Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken cancellationToken = default) =>
            source.GetCompaniesAsync(cancellationToken);
        public Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken cancellationToken = default) =>
            source.GetCapabilitiesAsync(company, cancellationToken);
        public Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken cancellationToken = default) =>
            source.GetPartiesAsync(query, cancellationToken);
        public Task<Party?> GetPartyAsync(PartyKey key, CancellationToken cancellationToken = default) =>
            source.GetPartyAsync(key, cancellationToken);
    }

    [TestMethod]
    public Task SipStatePersistenceKeepsAssignedCompanyAndManualEvidenceAfterFurtherTransitions() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var call = await CreateWorkspaceCallAsync(services);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var selected = workspace.CallerDecisions.Choose(decision, decision.Groups[1].Candidates.First().Party);
        await workspace.CallAssociations.SaveAsync(call.Id, selected);
        var saved = await services.GetRequiredService<ISipCallPersistence>().SaveAsync(call with { Revision = 1, State = CallState.Ringing, StateChangedAtUtc = call.StateChangedAtUtc.AddSeconds(1) });
        Assert.AreEqual(selected.Selection!.Party.Company, saved.Company);
        var history = (await workspace.History.GetCallAsync(call.Id))!;
        Assert.AreEqual(selected.Selection.Party, history.Parties.Single(party => party.IsSelected).Party);
        Assert.AreEqual("manual", history.Lookup!.SelectionReason);
    });

    private static async Task<CallerMatchDecision> BuildWorkspaceDecisionAsync(AppWorkspace workspace)
    {
        await workspace.PhoneSearch.RefreshAsync();
        return workspace.CallerDecisions.Evaluate(workspace.PhoneSearch.Find(workspace.PhoneInterpreter.InterpretIncoming(new(NumberPresentation.Available, "+49301234567"))), new());
    }
    private static Task<CallSnapshot> CreateWorkspaceCallAsync(IServiceProvider services)
    {
        var now = DateTimeOffset.UtcNow;
        return services.GetRequiredService<ICallJournal>().BeginAsync(new() { Id = Guid.NewGuid(), Revision = 0, State = CallState.Created,
            Direction = CallDirection.Incoming, LocalAddress = new(NumberPresentation.Unknown), RemoteAddress = new(NumberPresentation.Available, "+49301234567"),
            StartedAtUtc = now, StateChangedAtUtc = now });
    }
    [TestMethod]
    public Task ClosingCallerLookupWaitsForItsPendingSourceAndDiscardsLateResults() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using var form = new FrmCallerLookup(workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ((TestDirectory)workspace.Directory).ReadCatalog = async token => { entered.TrySetResult(); await release.Task; return []; };
        Field<TextEdit>(form.Page, "numberEdit").Text = "+49301234567";
        form.Page.GetType().GetMethod("Search_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form.Page, [null, EventArgs.Empty]);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        form.Close();
        Assert.IsFalse(form.IsDisposed, "Closing must await a source that has not returned yet.");
        release.SetResult();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!form.IsDisposed && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.IsTrue(form.IsDisposed);
        Assert.IsNull(form.Page.Decision);
    });
    [TestMethod]
    public Task SipSettingsHaveNoLineCompanyAndLookupRequiresUnambiguousMatches() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var companies = await workspace.Directory.GetCompaniesAsync();
        using (var settings = new FrmSettings(workspace))
        {
            settings.PrepareForBackgroundRun(); settings.Show(); Application.DoEvents();
            var page = Field<SettingsPage>(settings, "settingsPage");
            await page.ReloadAsync();
            Field<TextEdit>(page, "serverEdit").Text = "fixture.invalid";
            Field<TextEdit>(page, "usernameEdit").Text = "test-account";
            Field<TextEdit>(page, "passwordEdit").Text = "synthetic-password";
            Assert.AreEqual(2, Field<XtraTabControl>(page, "sipPages").TabPages.Count);
            await InvokeActionAsync(page, "Save_Click");
            var saved = (await workspace.Settings.LoadAsync()).Options;
            Assert.IsNull(saved.CallerLineAssignment);
            Assert.IsTrue(saved.Companies.All(company => company.IncludeInPhoneCache));
            await settings.StopAsync();
        }
        var cache = services.GetRequiredService<IPartyCacheRepository>();
        var customer = await cache.GetAsync(new(companies[1].Key, PartyKind.Customer, "01"));
        var state = await cache.GetStateAsync(companies[1].Key);
        await cache.ReplaceAsync(new(companies[1].Key, state.Revision, [customer!], DateTimeOffset.UtcNow, state.ParserVersion, state.ContextVersion));
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents(); form.Navigate("caller");
        var lookup = form.PhoneWindows<FrmCallerLookup>().Single().Page;
        Field<TextEdit>(lookup, "numberEdit").Text = "+49301234567";
        await InvokeActionAsync(lookup, "Search_Click");
        Assert.AreEqual(CallerMatchDecisionKind.Ambiguous, lookup.Decision!.Kind);
        Assert.IsNull(lookup.Decision.Selection); Assert.IsNull(lookup.Decision.LineAssignment);
        Assert.HasCount(4, lookup.Decision.Groups.SelectMany(group => group.Candidates));
        Assert.IsNull(typeof(CallerLookupPage).GetField("lineLabel", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.AreEqual(0, plugin.Created);
        await form.PrepareToCloseAsync();
    });
    [TestMethod]
    public Task CallerLookupGroupsRealCachesAndPreservesManualChoiceWithoutSwitchingViews() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var companies = await workspace.Directory.GetCompaniesAsync();
        await workspace.Companies.SelectAsync(companies[0]);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        form.Navigate("caller");
        var page = form.PhoneWindows<FrmCallerLookup>().Single().Page;
        Field<TextEdit>(page, "numberEdit").Text = "+49301234567";
        await InvokeActionAsync(page, "Search_Click");
        Assert.AreEqual(CallerMatchDecisionKind.Ambiguous, page.Decision!.Kind);
        Assert.HasCount(2, page.Decision.Groups);
        var view = Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "view");
        Assert.AreEqual(6, view.DataRowCount); Assert.AreEqual(1, view.GroupCount);
        var row = view.LocateByValue("Name", "Firma B Kontakt");
        Assert.IsTrue(row >= 0); view.FocusedRowHandle = row;
        Assert.IsTrue(Field<SimpleButton>(page, "chooseButton").Enabled);
        Assert.AreEqual("Firma B Lieferant (200)", view.GetRowCellValue(row, "Organisation"));
        Field<SimpleButton>(page, "chooseButton").PerformClick();
        Assert.AreEqual(PartyKind.SupplierContact, page.Decision.Selection!.Party.Kind);
        Assert.AreEqual(companies[1].Key, page.Decision.Selection.Party.Company);
        Assert.AreEqual(CallerMatchSelectionKind.Manual, page.Decision.Selection.Kind);
        Assert.AreEqual(companies[0].Key, workspace.Companies.Current.Company!.Key);
        Assert.AreEqual(0, plugin.Created, "A detached choice does not replace open plugin views.");
        await InvokeActionAsync(page, "Search_Click");
        Assert.AreEqual(CallerMatchSelectionKind.Manual, page.Decision!.Selection!.Kind);
        Assert.AreEqual(companies[1].Key, page.Decision.Selection.Party.Company);
        await workspace.PhoneSearch.RefreshAsync();
        view.FocusedRowHandle = view.LocateByValue("Name", "Firma B Kontakt");
        Field<SimpleButton>(page, "chooseButton").PerformClick();
        Assert.Contains("Suchstand geändert", page.StatusText);
        Assert.IsFalse(Field<SimpleButton>(page, "chooseButton").Enabled);
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task CallerLookupRejectsInvalidInputAndCancelsItsActualPendingIndexRefresh() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents(); form.Navigate("caller");
        var page = form.PhoneWindows<FrmCallerLookup>().Single().Page;
        var source = (TestDirectory)workspace.Directory;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.ReadCatalog = async token => { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); return []; };
        Field<TextEdit>(page, "numberEdit").Text = "0301234567";
        await InvokeActionAsync(page, "Search_Click");
        Assert.IsFalse(entered.Task.IsCompleted); Assert.IsNull(page.Decision);
        Field<TextEdit>(page, "numberEdit").Text = "+49301234567";
        page.GetType().GetMethod("Search_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [null, EventArgs.Empty]);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var view = Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "view");
        Assert.IsTrue(view.LoadingPanelVisible);
        Assert.IsFalse(Field<SimpleButton>(page, "searchButton").Enabled);
        Assert.IsTrue(Field<SimpleButton>(page, "cancelButton").Enabled);
        Field<SimpleButton>(page, "cancelButton").PerformClick();
        await WaitForOperationAsync(page);
        Assert.IsFalse(view.LoadingPanelVisible);
        Assert.IsTrue(Field<SimpleButton>(page, "searchButton").Enabled);
        Assert.IsFalse(Field<SimpleButton>(page, "chooseButton").Enabled);
        Assert.IsNull(page.Decision);
        Assert.Contains("abgebrochen", page.StatusText);
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task CallerLookupRendersEmptyFilledAndIgnoredLegacyLineStates() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        await SeedCallerCachesAsync(workspace, services);
        await workspace.PhoneSearch.RefreshAsync();
        var incoming = workspace.PhoneInterpreter.InterpretIncoming(new(NumberPresentation.Available, "+49301234567"));
        var result = workspace.PhoneSearch.Find(incoming);
        var originalFont = WindowsFormsSettings.DefaultFont;
        var originalAppearance = AppearanceObject.DefaultFont;
        var originalSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var output = Path.GetFullPath(".artifacts/phase6-caller-choice/render");
        Directory.CreateDirectory(output);
        try
        {
            var variants = new[] { (900, 700, 10F, 1F, originalSkin), (720, 640, 10F, 1F, originalSkin),
                (900, 700, 16F, 1F, originalSkin), (900, 700, 10F, 1.5F, originalSkin), (900, 700, 16F, 1F, "Office 2019 Black") };
            foreach (var (width, height, fontSize, scale, skin) in variants)
            foreach (var filled in new[] { false, true })
            {
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var form = new FrmCallerLookup(workspace, services.GetRequiredService<AppUiState>());
                form.PrepareForBackgroundRun(); form.Font = font; form.ClientSize = new(width, height);
                form.Show(); Application.DoEvents();
                var page = form.Page;
                Field<TextEdit>(page, "numberEdit").Text = "+49 30 1234567";
                var context = new CallerMatchContext(null, new(new("fixture", "line", "DE"), new(result.Index.Companies[0].Company.ProductLine, "unavailable", "1"), "Zentrale", true));
                var decision = workspace.CallerDecisions.Evaluate(filled ? result : result with { Candidates = [] }, context);
                page.Display(decision);
                if (scale != 1F) form.Scale(new SizeF(scale, scale));
                form.PerformLayout(); Application.DoEvents();
                using var image = UiAudit.Capture(form);
                image.Save(Path.Combine(output, $"caller-{width}-{fontSize:0}-{scale:0.0}-{skin}-{filled}.png"), ImageFormat.Png);
                var tabs = Field<XtraTabControl>(page, "tabs");
                CollectionAssert.AreEqual(new[] { "resultsTab", "notesTab" },
                    tabs.TabPages.Cast<XtraTabPage>().Select(tab => tab.Name).ToArray());
                var actions = Field<TableLayoutPanel>(page, "actions");
                Assert.IsTrue(actions.Right <= page.ClientSize.Width, "Footer buttons exceed the available width.");
                Assert.IsTrue(Field<DevExpress.XtraTab.XtraTabControl>(page, "tabs").Height > 80, $"Results need usable remaining height: {width}x{height}, font {fontSize}, scale {scale}, page {page.Size}, tabs {Field<DevExpress.XtraTab.XtraTabControl>(page, "tabs").Size}.");
                var buttons = new[] { "searchButton", "cancelButton", "chooseButton" }.Select(name => Field<SimpleButton>(page, name)).ToArray();
                Assert.AreEqual(1, buttons.Select(button => button.Size).Distinct().Count(), "Related actions need equal preferred sizes.");
                foreach (var button in buttons) Assert.IsTrue(button.Width >= button.GetPreferredSize(Size.Empty).Width);
                await form.StopAsync();

            }
        }
        finally
        {
            DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(originalSkin);
            WindowsFormsSettings.DefaultFont = originalFont; AppearanceObject.DefaultFont = originalAppearance;
        }
    });

    private static async Task SeedCallerCachesAsync(AppWorkspace workspace, IServiceProvider services)
    {
        await workspace.Database.CreateAndMigrateAsync();
        var companies = await workspace.Directory.GetCompaniesAsync();
        var settings = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(settings.Options with { Companies = companies.Select(company => new CompanySettings
        { Company = company.Key, DisplayName = company.DisplayName, IncludeInPhoneCache = true }).ToImmutableArray() }, settings);
        foreach (var company in companies)
        {
            await services.GetRequiredService<ICompanyRepository>().WriteAsync(new(company, null, DateTimeOffset.UtcNow));
            var customer = new Party { Key = new(company.Key, PartyKind.Customer, "01"), DisplayName = company.DisplayName + " Kunde", Number = "100",
                Phones = [new("+49301234567", PhoneKind.Telephone, new("fixture", "01", "phone"), "+49301234567")] };
            var supplier = customer with { Key = new(company.Key, PartyKind.Supplier, "02"), DisplayName = company.DisplayName + " Lieferant", Number = "200" };
            var contact = customer with { Key = new(company.Key, PartyKind.SupplierContact, "03", "02"), DisplayName = company.DisplayName + " Kontakt", Number = null };
            await services.GetRequiredService<IPartyCacheRepository>().ReplaceAsync(new(company.Key, 0, [customer, supplier, contact], DateTimeOffset.UtcNow,
                services.GetRequiredService<IPhoneCacheMetadata>().ParserVersion,
                services.GetRequiredService<IPhoneCacheMetadata>().GetContextVersion(new() { Company = company.Key })));
        }
    }
    [TestMethod]
    public Task MatchingRulesAreCompanyBoundVersionedAndRenderInSettingsWithoutVisibleWindows() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        await workspace.Database.CreateAndMigrateAsync();
        var companies = await workspace.Directory.GetCompaniesAsync();
        foreach (var company in companies)
            await services.GetRequiredService<ICompanyRepository>().WriteAsync(new(company, null, DateTimeOffset.UtcNow.AddMinutes(-1)));
        using (var form = new FrmSettings(workspace))
        {
            form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
            var page = Field<SettingsPage>(form, "settingsPage"); await page.ReloadAsync();
            await InvokeActionAsync(page, "LoadCompanies_Click");
            page.SelectAutomationTab("settings-phone-matching");
            var companyEdit = Field<LookUpEdit>(page, "matchingCompaniesEdit");
            var enabled = Field<CheckEdit>(page, "matchingEnabledEdit");
            var width = Field<SpinEdit>(page, "matchingWidthEdit");
            for (var i = 0; i < 2; i++)
            {
                companyEdit.EditValue = companies[i].Key;
                Assert.IsFalse(Field<SimpleButton>(page, "saveMatchingRuleButton").Enabled);
                await InvokeActionAsync(page, "LoadMatchingRule_Click");
                Assert.IsFalse(enabled.Checked); Assert.AreEqual(5m, width.Value);
                enabled.Checked = true; width.Value = 4 + i;
                await InvokeActionAsync(page, "SaveMatchingRule_Click");
                var saved = await workspace.PhoneMatching.GetProfileAsync(companies[i].Key);
                Assert.IsTrue(saved.Settings.StemMatchingEnabled); Assert.AreEqual(4 + i, saved.Settings.StartWidth);
            }
            Assert.AreEqual(4, (await workspace.PhoneMatching.GetProfileAsync(companies[0].Key)).Settings.StartWidth);
            var current = await workspace.PhoneMatching.GetProfileAsync(companies[1].Key);
            await workspace.PhoneMatching.SaveProfileAsync(current.Settings with { StartWidth = 6 }, current.Version);
            width.Value = 7;
            await InvokeActionAsync(page, "SaveMatchingRule_Click");
            Assert.AreEqual(6, (await workspace.PhoneMatching.GetProfileAsync(companies[1].Key)).Settings.StartWidth);
            Assert.AreEqual(WawiCallPro.Utilities.Operations.OperationEvent.SettingsValidationFailed, page.LastSettingsNotice);
            await InvokeActionAsync(page, "LoadMatchingRule_Click"); Assert.AreEqual(6m, width.Value);
            Assert.IsEmpty((await workspace.Settings.LoadAsync()).Options.Companies, "Saving a shared rule never changes the user's cache selection.");
            companyEdit.Properties.DataSource = new[] { new { Key = new CompanyKey(companies[0].Key.ProductLine, "not-cached", "01"), Mandant = "Noch nicht im Cache" } };
            companyEdit.EditValue = new CompanyKey(companies[0].Key.ProductLine, "not-cached", "01");
            await InvokeActionAsync(page, "LoadMatchingRule_Click");
            Assert.AreEqual(WawiCallPro.Utilities.Operations.OperationEvent.SettingsSelectionChanged, page.LastSettingsNotice);
            Assert.IsFalse(Field<SimpleButton>(page, "saveMatchingRuleButton").Enabled);
            await form.StopAsync();
        }
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        try
        {
            foreach (var skin in new[] { "Basic", "Office 2019 Black" })
            foreach (var size in new[] { 10F, 16F })
            {
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", size);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var form = new FrmSettings(workspace);
                form.PrepareForBackgroundRun(); form.MinimumSize = Size.Empty; form.ClientSize = new Size(760, 700);
                form.Show(); Application.DoEvents();
                var page = Field<SettingsPage>(form, "settingsPage"); await page.ReloadAsync();
                page.SelectAutomationTab("settings-phone-matching");
                void Capture(string state)
                {
                    form.PerformLayout(); Application.DoEvents(); CheckTableBounds(form);
                    var matchingLayout = Field<TableLayoutPanel>(page, "matchingLayout");
                    var actions = Field<TableLayoutPanel>(page, "matchingButtons");
                    Assert.IsTrue(matchingLayout.ClientRectangle.Contains(actions.Bounds), "All rule actions must remain visible.");
                    var output = Path.Combine(RenderOutput(), "matching-rules"); Directory.CreateDirectory(output);
                    using var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                    bitmap.Save(Path.Combine(output, $"Matching-{skin}-{size}-{state}.png"), ImageFormat.Png);
                }
                Capture("empty");
                await InvokeActionAsync(page, "LoadCompanies_Click");
                var lookup = Field<LookUpEdit>(page, "matchingCompaniesEdit");
                lookup.Properties.DataSource = new[] { new { Key = companies[1].Key, Mandant = "Musterunternehmen mit längerem Mandantennamen und zusätzlicher Installationsbezeichnung" } };
                lookup.EditValue = companies[1].Key;
                await InvokeActionAsync(page, "LoadMatchingRule_Click");
                Capture("populated");
                form.Scale(new SizeF(1.5F, 1.5F)); Capture("scale150");
                await form.StopAsync();
            }
        }
        finally { WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance; DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin); }
    });

    [TestMethod]
    public Task DatabaseSetupWizardCreatesOnlyOnExplicitSetupAndSavesOnFinish() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new FrmDatabaseSetup(workspace.DatabaseSetup, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents();
        await form.CurrentOperation;
        Field<SimpleButton>(form, "btnNext").PerformClick();
        Field<SimpleButton>(form, "btnTestConnection").PerformClick(); await form.CurrentOperation;
        Assert.IsFalse(File.Exists(Path.Combine(workspace.Paths.RootDirectory, "communications.db")));
        Assert.IsFalse((await workspace.Settings.LoadAsync()).FileFound);
        Field<SimpleButton>(form, "btnNext").PerformClick(); await form.CurrentOperation;
        Assert.IsTrue(File.Exists(Path.Combine(workspace.Paths.RootDirectory, "communications.db")));
        Assert.IsFalse((await workspace.Settings.LoadAsync()).FileFound, "Setting up a schema does not yet save settings.");
        Assert.IsTrue(Field<SimpleButton>(form, "btnFinish").Enabled);
        Field<SimpleButton>(form, "btnFinish").PerformClick(); await form.CurrentOperation;
        Assert.AreEqual(DialogResult.OK, form.DialogResult);
        Assert.IsTrue(form.AppliedToActiveDatabase);
        Assert.AreEqual(DatabaseSchemaState.Current, (await workspace.Database.GetStatusAsync()).State);
        var saved = await workspace.Settings.LoadAsync();
        Assert.AreEqual(Path.Combine(workspace.Paths.RootDirectory, "communications.db"), workspace.DatabaseSetup.ReadDraft(saved).SqlitePath);
        Assert.AreEqual(workspace.Configuration.Current.Options.Database, saved.Options.Database);
    });

    [TestMethod]
    public Task ClosingDatabaseSetupCancelsAndAwaitsItsConnectionTest() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var blocker = new PendingDatabaseSetup(workspace.DatabaseSetup);
        using var form = new FrmDatabaseSetup(blocker, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun(); form.Show(); Application.DoEvents(); await form.CurrentOperation;
        Field<SimpleButton>(form, "btnNext").PerformClick();
        Field<SimpleButton>(form, "btnTestConnection").PerformClick();
        await blocker.Entered.Task;
        Assert.IsFalse(Field<SimpleButton>(form, "btnNext").Enabled);
        form.Close();
        await blocker.Cancelled.Task;
        Assert.IsFalse(form.IsDisposed, "The dialog must await the test before disposing its controls.");
        blocker.Release.TrySetResult();
        await form.CurrentOperation;
        await form.StopAsync();
        Application.DoEvents();
        Assert.IsTrue(form.IsDisposed);
    });

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public Task DatabaseConnectionTestShowsProgressAndResultBesideButtons(bool success) => WithWorkspace(async (workspace, services, _) =>
    {
        var service = new PendingDatabaseSetup(workspace.DatabaseSetup)
        {
            Result = new(success, success ? "Testserver erreichbar." : "Der Testserver ist nicht erreichbar.")
        };
        using var form = new FrmDatabaseSetup(service, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.Show();
        await form.CurrentOperation;
        Field<UcDbStep1DbType>(form, "_ucStep1").SelectedDbType = DatabaseType.SqlServer;
        Field<SimpleButton>(form, "btnNext").PerformClick();
        var step = Field<UcDbStep2Connection>(form, "_ucStep2");
        var sql = Field<WawiCallPro.App.Views.DbConnection.UcConSqlServer>(step, "ucSqlServer");
        var server = Field<TextEdit>(sql, "txtSqlServer");
        var portLabel = Field<LabelControl>(sql, "lblSqlPort");
        var status = Field<LabelControl>(form, "testStatus");
        var test = Field<SimpleButton>(form, "btnTestConnection");
        Assert.IsGreaterThanOrEqualTo(16, portLabel.Left - server.Right);

        test.PerformClick();
        await service.Entered.Task;
        Assert.IsTrue(status.Visible);
        Assert.AreEqual("Verbindung wird geprüft …", status.Text);
        service.Release.TrySetResult();
        await form.CurrentOperation;
        StringAssert.StartsWith(status.Text, success ? "Test erfolgreich:" : "Test fehlgeschlagen:");
        Assert.Contains(service.Result.Message, status.Text);
        Assert.IsTrue(test.Enabled);
        form.PerformLayout();
        Application.DoEvents();
        Assert.IsLessThanOrEqualTo(Field<TableLayoutPanel>(form, "pnlNav").Top, status.Bottom);
        var output = Path.Combine(RenderOutput(), "database-connection-test");
        Directory.CreateDirectory(output);
        using (var image = UiAudit.Capture(form))
            image.Save(Path.Combine(output, $"sql-server-{success}.png"), ImageFormat.Png);
        server.Text = "anderer-testserver";
        Assert.IsFalse(status.Visible);
        await form.StopAsync();
    });

    [TestMethod]
    public Task DatabaseSetupControlsRenderAllProvidersAndKeepQuotedPasswordsOutOfPreviews() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        const string secret = "synthetic;quoted=\"password\"";
        try
        {
            foreach (var skin in new[] { "Basic", "Office 2019 Black" })
            foreach (var fontSize in new[] { 10F, 16F })
            {
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var form = new FrmDatabaseSetup(workspace.DatabaseSetup, services.GetRequiredService<AppUiState>());
                form.PrepareForBackgroundRun(); form.MinimumSize = Size.Empty; form.ClientSize = new Size(960, 740);
                form.Show(); Application.DoEvents(); await form.CurrentOperation;
                void Capture(string name)
                {
                    form.PerformLayout(); Application.DoEvents(); CheckTableBounds(form);
                    var output = Path.Combine(RenderOutput(), "database-setup"); Directory.CreateDirectory(output);
                    using var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                    bitmap.Save(Path.Combine(output, $"{skin}-{fontSize}-{name}.png"), ImageFormat.Png);
                }
                Capture("provider");
                var first = Field<UcDbStep1DbType>(form, "_ucStep1");
                var providerEditor = Field<ImageComboBoxEdit>(first, "cmbDbType");
                var providerIcons = (DevExpress.Utils.SvgImageCollection)providerEditor.Properties.SmallImages;
                Assert.AreEqual(4, providerIcons.Count);
                CollectionAssert.AreEquivalent(new[] { 0, 1, 2, 3 },
                    providerEditor.Properties.Items.Cast<DevExpress.XtraEditors.Controls.ImageComboBoxItem>()
                        .Select(item => item.ImageIndex).ToArray());
                var second = Field<UcDbStep2Connection>(form, "_ucStep2");
                foreach (var type in new[] { DatabaseType.Sqlite, DatabaseType.SqlServer, DatabaseType.MySql, DatabaseType.PostgreSql })
                {
                    first.SelectedDbType = type;
                    if (skin == "Office 2019 Black" && fontSize == 16F)
                    {
                        form.Scale(new SizeF(1.5F, 1.5F));
                        Capture(type + "-provider-scale150");
                        form.Scale(new SizeF(2F / 3F, 2F / 3F));
                        form.ClientSize = new Size(960, 740);
                    }
                    else
                        Capture(type + "-provider");
                    Field<SimpleButton>(form, "btnNext").PerformClick();
                    var connection = type switch
                    {
                        DatabaseType.SqlServer => new Microsoft.Data.SqlClient.SqlConnectionStringBuilder { DataSource = "fixture.invalid,1433", InitialCatalog = "WawiCallPro", UserID = "fixture", Password = secret }.ConnectionString,
                        DatabaseType.MySql => new MySqlConnector.MySqlConnectionStringBuilder { Server = "fixture.invalid", Database = "WawiCallPro", UserID = "fixture", Password = secret }.ConnectionString,
                        DatabaseType.PostgreSql => new Npgsql.NpgsqlConnectionStringBuilder { Host = "fixture.invalid", Database = "WawiCallPro", Username = "fixture", Password = secret }.ConnectionString + ";Multiplexing=true;Write Coalescing Buffer Threshold Bytes=4096",
                        _ => null
                    };
                    second.LoadDraft(new() { Type = type, SqlitePath = Path.Combine(workspace.Paths.RootDirectory, "communications.db"), ConnectionString = connection });
                    Assert.IsTrue(second.ValidateInputs());
                    if (connection is not null)
                    {
                        var rebuilt = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = second.ReadDraft().ConnectionString! };
                        Assert.AreEqual(secret, rebuilt["Password"]);
                        Assert.IsFalse(rebuilt.ContainsKey("Multiplexing"));
                        Assert.IsFalse(rebuilt.ContainsKey("Write Coalescing Buffer Threshold Bytes"));
                    }
                    Assert.DoesNotContain("synthetic", Field<TextEdit>(second, "txtCsPreview").Text);
                    Capture(type + "-filled");
                    form.ClientSize = new Size(760, 560); Capture(type + "-small");
                    form.Scale(new SizeF(1.5F, 1.5F)); Capture(type + "-scale150");
                    form.Scale(new SizeF(2F / 3F, 2F / 3F)); form.ClientSize = new Size(960, 740);
                    var content = type switch { DatabaseType.Sqlite => (Control)Field<WawiCallPro.App.Views.DbConnection.UcConSqlite>(second, "ucSqlite"), DatabaseType.SqlServer => Field<WawiCallPro.App.Views.DbConnection.UcConSqlServer>(second, "ucSqlServer"), _ => Field<WawiCallPro.App.Views.DbConnection.UcConMyPg>(second, type == DatabaseType.PostgreSql ? "ucPostgres" : "ucMyPg") };
                    foreach (var edit in content.Controls.Find(type == DatabaseType.Sqlite ? "txtSqliteFile" : type == DatabaseType.SqlServer ? "txtSqlServer" : "txtHost", true).OfType<TextEdit>()) edit.Text = "";
                    Assert.IsFalse(second.ValidateInputs()); Capture(type + "-empty");
                    Field<SimpleButton>(form, "btnBack").PerformClick();
                }
                typeof(FrmDatabaseSetup).GetMethod("SelectStep", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [2]);
                var result = Field<UcDbStep3Migration>(form, "_ucStep3");
                result.ShowProgress(); Capture("progress");
                result.ShowResult(true, "Schema aktuell. Nach dem Übernehmen die Anwendung neu starten."); Capture("result");
                form.Scale(new SizeF(1.5F, 1.5F)); Capture("result-scale150");
                await form.StopAsync();
                using var settings = new FrmSettings(workspace);
                settings.PrepareForBackgroundRun(); settings.MinimumSize = Size.Empty; settings.ClientSize = new Size(760, 700);
                settings.Show(); Application.DoEvents();
                var page = Field<SettingsPage>(settings, "settingsPage"); await page.ReloadAsync();
                settings.SettingsTabs.SelectedTabPage = Field<XtraTabPage>(page, "databaseTab");
                settings.PerformLayout(); Application.DoEvents(); CheckTableBounds(settings);
                using var summaryImage = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings);
                summaryImage.Save(Path.Combine(RenderOutput(), "database-setup", $"{skin}-{fontSize}-settings-summary.png"), ImageFormat.Png);
                await settings.StopAsync();
            }
        }
        finally { WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance; DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin); }
    });

    [TestMethod]
    public Task SipStandardAndExpertSettingsRenderWithoutVisibleWindows() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        try
        {
            foreach (var skin in new[] { "Basic", "Office 2019 Black" })
            foreach (var fontSize in new[] { 10F, 16F })
            {
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var form = new FrmSettings(workspace);
                form.PrepareForBackgroundRun();
                form.MinimumSize = Size.Empty;
                form.ClientSize = new Size(760, 700);
                var page = Field<SettingsPage>(form, "settingsPage");
                var previousTab = form.SettingsTabs.SelectedTabPage;
                var sipTab = Field<XtraTabPage>(page, "sipTab");
                var sipContainer = Field<Panel>(page, "sipContainer");
                var profilePanel = Field<TableLayoutPanel>(page, "sipProfilesLayout");
                var profile = Field<LookUpEdit>(page, "sipProfileEdit");
                var profileName = Field<TextEdit>(page, "sipProfileNameEdit");
                var addProfile = Field<SimpleButton>(page, "addSipProfileButton");
                var removeProfile = Field<SimpleButton>(page, "removeSipProfileButton");
                var footer = Field<TableLayoutPanel>(page, "footer");
                var sipPages = Field<XtraTabControl>(page, "sipPages");
                form.SelectAutomationTab("settings-sip-advanced");
                Assert.IsTrue(await form.PrepareAsync());
                // Apply the saved bounds during Load, as the real window persistence does.
                form.Load += (_, _) => form.ClientSize = new Size(840, 900);
                form.Show(); Application.DoEvents();
                Assert.AreSame(sipTab, form.SettingsTabs.SelectedTabPage);
                Assert.AreEqual(1, sipPages.SelectedTabPageIndex);
                var standardLayout = Field<TableLayoutPanel>(page, "sipLayout");
                var standardViewport = Field<XtraScrollableControl>(page, "sipScroll");
                Assert.IsFalse(standardLayout.Visible);
                // A hidden Standard page can retain an old, narrow size after a window or DPI change.
                standardViewport.SuspendLayout();
                try
                {
                    standardLayout.Width = form.LogicalToDeviceUnits(80);
                    Assert.AreEqual(form.LogicalToDeviceUnits(80), standardLayout.ClientSize.Width);
                    profilePanel.PerformLayout();
                    CheckSipViewport();
                }
                finally { standardViewport.ResumeLayout(true); }
                var destination = Path.Combine(RenderOutput(), "sip-settings");
                Directory.CreateDirectory(destination);
                using (var advanced = WawiCallPro.App.Diagnostics.UiAudit.Capture(form))
                    advanced.Save(Path.Combine(destination, $"Sip-{skin}-{fontSize}-advanced-first.png"), ImageFormat.Png);
                for (var index = 0; index < 2; index++)
                {
                    sipPages.SelectedTabPageIndex = index;
                    form.PerformLayout(); Application.DoEvents(); CheckTableBounds(form);
                    CheckSipViewport();
                    using var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                    bitmap.Save(Path.Combine(destination, $"Sip-{skin}-{fontSize}-{index}.png"), ImageFormat.Png);
                    if (index == 0)
                    {
                        var server = Field<TextEdit>(page, "serverEdit");
                        var accountButton = Field<SimpleButton>(page, "sipConnectButton");
                        var profileButton = Field<SimpleButton>(page, "addSipProfileButton");
                        Assert.AreEqual(profileButton.Height, accountButton.Height, "SIP actions must retain compact native heights after a hidden tab is scaled.");
                        var viewport = Field<XtraScrollableControl>(page, "sipScroll");
                        Assert.IsTrue(viewport.RectangleToScreen(viewport.ClientRectangle).Contains(server.RectangleToScreen(server.ClientRectangle)));
                        Assert.IsTrue(viewport.RectangleToScreen(viewport.ClientRectangle).Contains(accountButton.RectangleToScreen(accountButton.ClientRectangle)));

                        Assert.AreEqual(server.Height, Field<ButtonEdit>(page, "passwordEdit").Height, "The eye icon must not increase the editor height.");
                        server.Text = "sip.example.invalid";
                        Field<TextEdit>(page, "usernameEdit").Text = "isolated-test-user";
                        Field<TextEdit>(page, "passwordEdit").Text = "isolated-test-secret";
                        form.ClientSize = new Size(1440, 820); form.PerformLayout(); Application.DoEvents();
                        CheckSipViewport();
                        var table = Field<TableLayoutPanel>(page, "sipLayout");
                        Assert.AreEqual(3, table.ColumnCount);
                        Assert.IsTrue(table.GetColumnWidths()[2] > 0, "Wide windows must leave a free spacer column.");
                        Assert.IsTrue(server.Width < table.ClientSize.Width / 2, "The editor must not stretch across the dialog.");
                        Assert.IsTrue(Field<SpinEdit>(page, "portEdit").Width < server.Width);
                        Assert.IsTrue(Field<SpinEdit>(page, "portEdit").Width >= page.Font.Height * 4, "The port value and spin buttons must remain visible.");
                        using (var wideImage = WawiCallPro.App.Diagnostics.UiAudit.Capture(form))
                            wideImage.Save(Path.Combine(destination, $"Sip-{skin}-{fontSize}-wide.png"), ImageFormat.Png);
                        form.ClientSize = new Size(760, 700); form.PerformLayout(); Application.DoEvents();
                        CheckSipViewport();
                        Assert.AreSame(server, Field<TextEdit>(page, "serverEdit"));
                        Assert.AreEqual("sip.example.invalid", server.Text);
                        var sipScroll = Field<XtraScrollableControl>(page, "sipScroll");
                        var actions = Field<TableLayoutPanel>(page, "sipActions");
                        sipScroll.ScrollControlIntoView(actions);
                        form.PerformLayout(); Application.DoEvents();
                        var button = Field<SimpleButton>(page, "sipConnectButton");
                        Assert.IsTrue(sipScroll.RectangleToScreen(sipScroll.ClientRectangle).Contains(button.RectangleToScreen(button.ClientRectangle)), "The connection buttons must be fully reachable after scrolling.");
                        using var actionsImage = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                        actionsImage.Save(Path.Combine(destination, $"Sip-{skin}-{fontSize}-actions.png"), ImageFormat.Png);
                    }
                }
                Assert.IsInstanceOfType<SipAdvancedSettings>(Field<DevExpress.XtraVerticalGrid.PropertyGridControl>(page, "sipProperties").SelectedObject);
                form.SettingsTabs.SelectedTabPage = previousTab;
                form.ClientSize = new Size(760, 880);
                form.SettingsTabs.SelectedTabPage = sipTab;
                Application.DoEvents();
                CheckSipViewport();
                form.Scale(new SizeF(1.5F, 1.5F)); form.PerformLayout(); Application.DoEvents(); CheckTableBounds(form);
                CheckSipViewport();
                using (var scaledImage = WawiCallPro.App.Diagnostics.UiAudit.Capture(form))
                    scaledImage.Save(Path.Combine(RenderOutput(), "sip-settings", $"Sip-{skin}-{fontSize}-scaled.png"), ImageFormat.Png);
                sipPages.SelectedTabPageIndex = 0; form.PerformLayout(); Application.DoEvents();
                CheckSipViewport();
                using (var scaledStandard = WawiCallPro.App.Diagnostics.UiAudit.Capture(form))
                    scaledStandard.Save(Path.Combine(RenderOutput(), "sip-settings", $"Sip-{skin}-{fontSize}-scaled-standard.png"), ImageFormat.Png);
                var scaledViewport = Field<XtraScrollableControl>(page, "sipScroll");
                var scaledButton = Field<SimpleButton>(page, "sipConnectButton");
                if (scaledViewport.AutoScroll) scaledViewport.ScrollControlIntoView(scaledButton);
                form.PerformLayout(); Application.DoEvents();
                Assert.IsTrue(scaledViewport.RectangleToScreen(scaledViewport.ClientRectangle).Contains(scaledButton.RectangleToScreen(scaledButton.ClientRectangle)), "At monitor limits large-font content must remain reachable.");
                using (var scaledActions = WawiCallPro.App.Diagnostics.UiAudit.Capture(form))
                    scaledActions.Save(Path.Combine(RenderOutput(), "sip-settings", $"Sip-{skin}-{fontSize}-scaled-actions.png"), ImageFormat.Png);
                form.SettingsTabs.SelectedTabPage = previousTab;
                form.ClientSize = new Size(1260, 1168);
                Application.DoEvents();
                form.SettingsTabs.SelectedTabPage = sipTab;
                Application.DoEvents();
                CheckSipViewport();
                using (var switched = WawiCallPro.App.Diagnostics.UiAudit.Capture(form))
                    switched.Save(Path.Combine(RenderOutput(), "sip-settings", $"Sip-{skin}-{fontSize}-after-switch.png"), ImageFormat.Png);
                await form.StopAsync();

                void CheckSipViewport()
                {
                    var viewport = sipPages.SelectedTabPage.Controls[0];
                    var tabBottom = sipTab.PointToScreen(new Point(0, sipTab.ClientSize.Height)).Y;
                    var pagesBottom = sipPages.PointToScreen(new Point(0, sipPages.Height)).Y;
                    var footerTop = footer.PointToScreen(Point.Empty).Y;
                    var profileBounds = profilePanel.RectangleToScreen(profilePanel.ClientRectangle);
                    foreach (var control in new Control[] { profile, profileName, addProfile, removeProfile })
                    {
                        Assert.IsTrue(control.Visible && control.Width >= form.LogicalToDeviceUnits(80),
                            $"{control.Name} muss im SIP-Untertab {sipPages.SelectedTabPageIndex} vollständig bedienbar bleiben.");
                        Assert.IsTrue(profileBounds.Contains(control.RectangleToScreen(control.ClientRectangle)));
                    }
                    Assert.AreEqual(profile.Left, profileName.Left);
                    Assert.AreEqual(profilePanel.Bottom, sipPages.Top, 1);
                    Assert.AreEqual(sipTab.ClientSize.Height, sipContainer.Bottom, 1,
                        "Der SIP-Container muss den ausgewählten Einstellungstab ausfüllen.");
                    Assert.AreEqual(tabBottom, pagesBottom, 1,
                        $"Die SIP-Untertabs füllen den Tab bei Außenhöhe {form.Height}, Containerhöhe {sipContainer.Height} und Untertabhöhe {sipPages.Height} aus.");
                    Assert.AreEqual(sipPages.SelectedTabPage.ClientSize.Height, viewport.Bottom, 1);
                    Assert.IsTrue(footerTop - pagesBottom <= form.LogicalToDeviceUnits(8),
                        $"Zwischen SIP-Untertabs und Footer bleiben {footerTop - pagesBottom} Pixel frei.");
                }
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance;
            DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin);
        }
    });

    [TestMethod]
    public Task WindowStateRestoresPositionSizeMaximizationAndClampsMissingMonitorWithoutTouchingAuditState() => RunStaAsync(() =>
    {
        var product = "WindowStateTests-" + Guid.NewGuid().ToString("N");
        var root = @"Software\WawiCallPro\" + product;
        var descriptor = new ApplicationDescriptor("Isolated window state test", product);
        var state = new AppUiState(descriptor, new(false));
        try
        {
            using var form = new DevExpress.XtraEditors.XtraForm { MinimumSize = new Size(500, 350) };
            _ = form.Handle;
            var area = Screen.PrimaryScreen!.WorkingArea;
            var bounds = new Rectangle(area.Left + 20, area.Top + 20, 720, 520);
            form.Bounds = bounds;
            state.SaveWindow(form, "Settings");
            form.Bounds = new Rectangle(0, 0, 500, 350);
            state.RestoreWindow(form, "Settings");
            Assert.AreEqual(bounds, form.Bounds);
            form.WindowState = FormWindowState.Maximized;
            state.SaveWindow(form, "Settings");
            form.WindowState = FormWindowState.Normal;
            state.RestoreWindow(form, "Settings");
            Assert.AreEqual(FormWindowState.Maximized, form.WindowState);
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(root + @"\App\v1\Windows\v2\Settings", true)!)
            {
                key.SetValue("Maximized", 0); key.SetValue("Left", 50000); key.SetValue("Top", 50000);
                key.SetValue("Width", 50000); key.SetValue("Height", 50000);
                key.SetValue("Monitor", "Removed-DPI-test-monitor");
            }
            state.RestoreWindow(form, "Settings");
            Assert.IsTrue(Screen.FromRectangle(form.Bounds).WorkingArea.Contains(form.Bounds));
            var audit = new AppUiState(descriptor, new(true));
            audit.SaveWindow(form, "Audit");
            using var auditKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(root + @"\App\v1\Windows\v2\Audit");
            Assert.IsNull(auditKey);
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(root, false); }
        return Task.CompletedTask;
    });

    [TestMethod]
    public void PluginContractsCarrySharedAssemblyAttributeAndStayInDefaultContext()
    {
        foreach (var assembly in new[] { typeof(Quantarix.Plugin.Abstractions.IPlugin).Assembly,
            typeof(IWawiCallPlugin).Assembly, typeof(IWawiCallPluginViews).Assembly })
        {
            Assert.IsNotNull(assembly.GetCustomAttribute<Quantarix.Plugin.Abstractions.SharedAssemblyAttribute>());
            Assert.AreSame(System.Runtime.Loader.AssemblyLoadContext.Default, System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(assembly));
        }
    }

    [TestMethod]
    public Task PluginSwitchProgressRemainsVisibleAndSettingsAreLockedUntilCompletion() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var beforeFont = WindowsFormsSettings.DefaultFont;
        var beforeAppearance = AppearanceObject.DefaultFont;
        var beforeSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var beforePalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        try
        {
            foreach (var skin in new[] { beforeSkin, "Office 2019 Black" }.Distinct())
            foreach (var fontSize in new[] { 10F, 16F })
            {
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                var selection = (IProductPluginSelection)workspace.Plugins;
                await selection.SwitchAsync("Test.Lexware");
                using var settings = new FrmSettings(workspace);
                settings.PrepareForBackgroundRun(); settings.Show();
                var page = Field<SettingsPage>(settings, "settingsPage");
                await page.ReloadAsync(); settings.SelectPluginsTab();
                settings.MinimumSize = Size.Empty; settings.ClientSize = new Size(720, 650);
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                page.ConfigurePluginSwitch(async () => { entered.TrySetResult(); await release.Task; });
                var management = Field<PluginPage>(page, "pluginPage");
                var switching = management.HandleCardActionAsync("activate", 1);
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.IsFalse(Field<SimpleButton>(page, "saveButton").Enabled);
                    Assert.IsFalse(Field<SimpleButton>(page, "importButton").Enabled);
                    Assert.IsFalse(Field<SimpleButton>(management, "refreshButton").Enabled);
                    Assert.IsFalse(Field<XtraTabPage>(page, "functionPluginsTab").PageEnabled);
                    Assert.IsTrue(Field<DevExpress.XtraWaitForm.ProgressPanel>(management, "switchProgress").Visible);
                    Assert.AreEqual(WawiCallPro.Utilities.Operations.OperationEvent.SettingsProductPluginChanging, page.LastSettingsNotice);
                    settings.PerformLayout(); CheckTableBounds(settings);
                    var output = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "plugin-cards");
                    Directory.CreateDirectory(output);
                    using var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings);
                    bitmap.Save(Path.Combine(output, $"Switch-{skin}-{fontSize}.png"), ImageFormat.Png);
                }
                finally { release.TrySetResult(); await switching; }
                Assert.IsFalse(Field<DevExpress.XtraWaitForm.ProgressPanel>(management, "switchProgress").Visible);
                Assert.IsTrue(Field<SimpleButton>(page, "saveButton").Enabled);
                Assert.IsTrue(Field<XtraTabPage>(page, "functionPluginsTab").PageEnabled);
                Assert.AreEqual("Test.Dummy", selection.ActivePluginId);
                await settings.StopAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = beforeFont; AppearanceObject.DefaultFont = beforeAppearance;
            if (string.IsNullOrEmpty(beforePalette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(beforeSkin);
            else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(beforeSkin, beforePalette);
        }
    });

    [TestMethod]
    public Task PluginCardActivationIsSingleFlightAndClosingCancelsThePendingSwitch() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var page = new PluginPage();
        page.Bind(workspace, null, workspace.ReportSettings);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var cancelled = false;
        page.ConfigureSelection(async (id, token) =>
        {
            calls++;
            Assert.AreEqual("Test.Dummy", id);
            entered.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { cancelled = token.IsCancellationRequested; }
        });
        page.RefreshCatalog(); CreateHandles(page);
        Field<GridControl>(page, "catalogGrid").ForceInitialize();
        await page.HandleCardActionAsync("activate", 0);
        Assert.AreEqual(0, calls, "The active plugin must not be activated again.");
        var pending = page.HandleCardActionAsync("activate", 1);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsFalse(Field<GridControl>(page, "catalogGrid").Enabled);
        Assert.IsTrue(Field<DevExpress.XtraWaitForm.ProgressPanel>(page, "switchProgress").Visible);
        await page.HandleCardActionAsync("activate", 1);
        await page.HandleCardActionAsync("details", 0);
        Assert.AreEqual(1, calls);
        await page.StopAsync(); await pending;
        Assert.IsFalse(Field<DevExpress.XtraWaitForm.ProgressPanel>(page, "switchProgress").Visible);
        Assert.IsTrue(cancelled);
        Assert.AreEqual("Test.Lexware", ((IProductPluginSelection)workspace.Plugins).ActivePluginId);
    });

    [TestMethod]
    public Task PluginCardsRenderInSettingsWithEmptyCatalogBothSkinsAndLargeFonts() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        ((TestRuntime)workspace.Plugins).TestSource = new("WawiCallPro.Plugins.JtlWawi", "JTL-Wawi", "1.0");
        var fontBefore = WindowsFormsSettings.DefaultFont;
        var appearanceBefore = AppearanceObject.DefaultFont;
        var skinBefore = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var paletteBefore = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        try
        {
            foreach (var skin in new[] { skinBefore, "Office 2019 Black" }.Distinct())
            foreach (var fontSize in new[] { 10F, 16F })
            foreach (var small in new[] { true, false })
            foreach (var populated in new[] { false, true })
            {
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                ((TestRuntime)workspace.Plugins).HasCatalog = populated;
                using var main = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
                using var settings = main.CreateSettingsDialog(true);
                settings.PrepareForBackgroundRun();
                settings.Show();
                await Field<SettingsPage>(settings, "settingsPage").ReloadAsync();
                settings.SelectPluginsTab();
                settings.MinimumSize = Size.Empty;
                CreateHandles(settings);
                settings.ClientSize = small ? new Size(720, 650) : new Size(980, 760);
                settings.PerformLayout();
                var management = Field<PluginPage>(Field<SettingsPage>(settings, "settingsPage"), "pluginPage");
                var grid = Field<GridControl>(management, "catalogGrid");
                grid.ForceInitialize();
                var cards = Field<DevExpress.XtraGrid.Views.Items.ItemsView>(management, "catalogView");
                cards.LayoutChanged();
                Assert.AreEqual(populated ? 2 : 0, cards.RowCount);
                CheckTableBounds(settings);
                var output = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "plugin-cards");
                Directory.CreateDirectory(output);
                using var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings);
                bitmap.Save(Path.Combine(output, $"Plugins-{skin}-{fontSize}-{small}-{populated}.png"), ImageFormat.Png);
                if (populated)
                {
                    Assert.AreEqual("JTL-Wawi", cards.GetRowCellValue(1, "Plugin"));
                    Assert.AreEqual("Testbetrieb", cards.GetRowCellValue(1, "Status"));
                    await management.HandleCardActionAsync("details", 1);
                    Assert.IsTrue(Field<GroupControl>(management, "detailsGroup").Visible);
                    Assert.IsFalse(Field<SimpleButton>(management, "capabilitiesButton").Enabled);
                    await management.HandleCardActionAsync("details", 0);
                    Assert.IsTrue(Field<SimpleButton>(management, "capabilitiesButton").Enabled);
                    settings.PerformLayout();
                    using var details = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings);
                    details.Save(Path.Combine(output, $"Details-{skin}-{fontSize}-{small}.png"), ImageFormat.Png);
                    var detailsScroll = Field<XtraScrollableControl>(management, "detailsScroll");
                    var capabilities = Field<SimpleButton>(management, "capabilitiesButton");
                    detailsScroll.ScrollControlIntoView(capabilities);
                    var buttonPosition = detailsScroll.PointToClient(capabilities.PointToScreen(Point.Empty));
                    Assert.IsTrue(buttonPosition.Y >= 0 && buttonPosition.Y + capabilities.Height <= detailsScroll.ClientSize.Height,
                        "The capabilities action must remain reachable with a large font.");
                    using var bottom = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings);
                    bottom.Save(Path.Combine(output, $"Details-{skin}-{fontSize}-{small}-bottom.png"), ImageFormat.Png);
                }
                if (small && populated)
                {
                    Field<SimpleButton>(management, "backButton").PerformClick();
                    settings.Scale(new SizeF(1.5F, 1.5F)); settings.PerformLayout(); CheckTableBounds(settings);
                    using var scaled = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings);
                    scaled.Save(Path.Combine(output, $"Plugins-{skin}-{fontSize}-scale150.png"), ImageFormat.Png);
                }
                Assert.AreEqual(0d, settings.Opacity);
                Assert.IsFalse(settings.ShowInTaskbar);
                Assert.AreNotEqual(settings.Handle, Quantarix.Windows.Win32.User32.GetForegroundWindow());
                await settings.StopAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = fontBefore; AppearanceObject.DefaultFont = appearanceBefore;
            if (string.IsNullOrEmpty(paletteBefore)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skinBefore);
            else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skinBefore, paletteBefore);
        }
    });

    [TestMethod]
    public void DisplayVersionUsesMajorMinorAndGitRevision()
    {
        Assert.AreEqual("2.3.789", ApplicationVersion.Format(new Version(2, 3, 0, 789)));
        Assert.AreEqual("?", ApplicationVersion.Format(null));
        var assembly = typeof(MainForm).Assembly;
        var version = assembly.GetName().Version!;
        Assert.AreEqual(0, version.Build);
        Assert.IsTrue(version.Revision > 0);
        Assert.AreEqual(version.ToString(), assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()!.Version);
        Assert.AreEqual(ApplicationVersion.Display, assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
    }

    [TestMethod]
    public Task HelpAndAboutAreLargeSettingsRibbonActions() => RunStaAsync(() =>
    {
        using var form = new MainForm();
        form.PrepareForBackgroundRun();
        form.Show();
        var settings = Field<DevExpress.XtraBars.Ribbon.RibbonPage>(form, "settingsRibbon");
        Assert.IsTrue(settings.Groups.Contains(Field<DevExpress.XtraBars.Ribbon.RibbonPageGroup>(form, "helpGroup")));
        Assert.AreEqual("Hilfe", Field<DevExpress.XtraBars.BarButtonItem>(form, "helpItem").Caption);
        Assert.AreEqual("Über", Field<DevExpress.XtraBars.BarButtonItem>(form, "aboutItem").Caption);
        Field<DevExpress.XtraBars.Ribbon.RibbonControl>(form, "ribbon").SelectedPage = settings;
        form.ClientSize = new Size(1100, 760);
        CreateHandles(form); form.PerformLayout();
        using var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
        var output = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "lx-startup-log");
        bitmap.Save(Path.Combine(output, "Settings-ribbon.png"), ImageFormat.Png);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ReferenceDashboardAndDockLayoutRenderWithoutVisibleWindows() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var originalFont = WindowsFormsSettings.DefaultFont;
        var originalAppearance = AppearanceObject.DefaultFont;
        var originalSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var originalPalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        try
        {
            foreach (var skin in new[] { originalSkin, "Office 2019 Black" }.Distinct())
            foreach (var size in new[] { 10F, 16F })
            foreach (var small in new[] { false, true })
            {
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", size);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
                form.PrepareForBackgroundRun();
                form.ClientSize = small ? new Size(1000, 800) : new Size(1500, 1000);
                form.Show(); Application.DoEvents();
                form.MinimumSize = Size.Empty;
                form.ClientSize = small ? new Size(1000, 800) : new Size(1500, 1000);
                CreateHandles(form); form.PerformLayout();
                Application.DoEvents();
                var dashboard = (HomeDashboard)form.GetActiveDocumentView()!;
                Assert.AreEqual("Plugin geladen", Field<LabelControl>(dashboard, "pluginValue").Text);
                Assert.AreEqual("Nicht konfiguriert", Field<LabelControl>(dashboard, "sipValue").Text);
                Assert.IsTrue(Field<DevExpress.XtraBars.Docking.ControlContainer>(form, "outputContainer").Width > 500);
                Assert.IsTrue(dashboard.Width > 500);
                var buttons = new[] { "refreshButton", "historyButton", "settingsButton" }
                    .Select(name => Field<SimpleButton>(dashboard, name)).ToArray();
                Assert.AreEqual(1, buttons.Select(button => button.Width).Distinct().Count());
                Assert.IsTrue(buttons.All(button => button.Width >= button.GetPreferredSize(Size.Empty).Width));
                Assert.IsTrue(buttons[0].Width < dashboard.Width / 3, "Toolbar buttons must keep a compact width.");
                CheckTableBounds(dashboard);
                var dashboardLayout = Field<TableLayoutPanel>(dashboard, "layout");
                var dashboardHeader = Field<TableLayoutPanel>(dashboard, "header");
                Assert.IsTrue(dashboardHeader.Right <= dashboardLayout.ClientSize.Width,
                    $"Dashboard header escapes viewport: {dashboardHeader.Bounds} in {dashboardLayout.ClientSize}");
                var dashboardBody = Field<TableLayoutPanel>(dashboard, "body");
                var dashboardScroll = Field<XtraScrollableControl>(dashboard, "scroll");
                Assert.IsTrue(dashboardBody.Right <= dashboardScroll.ClientSize.Width,
                    $"Dashboard cards escape viewport: {dashboardBody.Bounds} in {dashboardScroll.ClientSize}");
                var output = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "layout-reference");
                Directory.CreateDirectory(output);
                using var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                bitmap.Save(Path.Combine(output, $"Main-{skin}-{size}-{small}.png"), ImageFormat.Png);
                var scroll = Field<XtraScrollableControl>(dashboard, "scroll");
                Assert.IsTrue(scroll.VerticalScroll.Visible || Field<TableLayoutPanel>(dashboard, "body").Height <= scroll.Height,
                    $"Dashboard scroll missing: body={Field<TableLayoutPanel>(dashboard, "body").Height}, viewport={scroll.Height}");
                scroll.ScrollControlIntoView(Field<LabelControl>(dashboard, "editionDetail"));
                Application.DoEvents();
                using var bottom = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                bottom.Save(Path.Combine(output, $"Main-{skin}-{size}-{small}-bottom.png"), ImageFormat.Png);
                scroll.VerticalScroll.Value = 0;
                if (size == 10F && !small)
                {
                    dashboard.Bind(null, null, workspace.Application);
                    Assert.AreEqual("Kein Plugin geladen", Field<LabelControl>(dashboard, "pluginValue").Text);
                    using var empty = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                    empty.Save(Path.Combine(output, $"Main-{skin}-empty.png"), ImageFormat.Png);
                    dashboard.Bind(workspace, workspace.Configuration, workspace.Application);
                }
                var ribbon = Field<DevExpress.XtraBars.Ribbon.RibbonControl>(form, "ribbon");
                ribbon.SelectedPage = Field<DevExpress.XtraBars.Ribbon.RibbonPage>(form, "databaseRibbon");
                ribbon.Minimized = false;
                form.PerformLayout(); Application.DoEvents();
                using var databaseRibbon = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                databaseRibbon.Save(Path.Combine(output, $"DatabaseRibbon-{skin}-{size}-{small}.png"), ImageFormat.Png);
                ribbon.SelectedPage = Field<DevExpress.XtraBars.Ribbon.RibbonPage>(form, "settingsRibbon");
                using var settingsRibbon = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                settingsRibbon.Save(Path.Combine(output, $"SettingsRibbon-{skin}-{size}-{small}.png"), ImageFormat.Png);
                ribbon.SelectedPage = Field<DevExpress.XtraBars.Ribbon.RibbonPage>(form, "databaseRibbon");
                form.Scale(new SizeF(1.5F, 1.5F)); form.PerformLayout();
                CheckTableBounds(dashboard);
                using var scaled = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                scaled.Save(Path.Combine(output, $"Main-{skin}-{size}-{small}-scale150.png"), ImageFormat.Png);
                await form.PrepareToCloseAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = originalFont; AppearanceObject.DefaultFont = originalAppearance;
            if (string.IsNullOrEmpty(originalPalette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(originalSkin);
            else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(originalSkin, originalPalette);
        }
    });

    [TestMethod]
    public Task SettingsDialogRendersEveryPageWithEmptyAndPopulatedDataWithoutVisibleWindows() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var originalFont = WindowsFormsSettings.DefaultFont;
        var originalAppearance = AppearanceObject.DefaultFont;
        try
        {
            foreach (var populated in new[] { false, true })
            foreach (var fontSize in new[] { 10F, 16F })
            foreach (var small in new[] { false, true })
            {
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                using var form = new FrmSettings();
                var page = Field<SettingsPage>(form, "settingsPage");
                ((TestRuntime)workspace.Plugins).HasCatalog = populated;
                page.Bind(workspace);
                if (populated)
                    page.Apply(new ConfigurationSnapshot(new ApplicationOptions
                    {
                        SipAccount = new SipAccountOptions { Server = "telefonanlage.test.invalid", Username = "Telefon-Arbeitsplatz", Port = 5061, Transport = SipTransport.Tls },
                        Companies = [new CompanySettings { Company = new(LexwareProductLine.Pro, "fixture", "01"), IncludeInPhoneCache = true, DisplayName = "Musterunternehmen mit längerem Mandantennamen" }]
                    }, true));
                form.Font = font;
                _ = form.Handle;
                form.MinimumSize = Size.Empty;
                form.ClientSize = small ? new Size(720, 650) : new Size(980, 760);
                var tabs = Field<XtraTabControl>(page, "tabs");
                Assert.AreEqual(Field<SimpleButton>(page, "saveButton").Size, Field<SimpleButton>(page, "importButton").Size);
                Assert.AreEqual(Field<SimpleButton>(page, "saveButton").Size, Field<SimpleButton>(page, "cancelButton").Size);
                foreach (XtraTabPage tab in tabs.TabPages)
                {
                    // Mail has provider-dependent visibility and its own focused audit with a transparent native host.
                    if (tab.Text == "Office / Mail") continue;
                    tabs.SelectedTabPage = tab;
                    CreateHandles(form);
                    form.PerformLayout();
                    CheckTableBounds(form);
                    if (tab.Text == "Plugins")
                    {
                        var catalog = Field<GridControl>(Field<PluginPage>(page, "pluginPage"), "catalogGrid");
                        Assert.IsTrue(catalog.Height >= 100, $"Plugin list collapsed: {catalog.Height}");
                    }
                    using var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                    var output = RenderOutput();
                    Directory.CreateDirectory(output);
                    bitmap.Save(Path.Combine(output, $"Settings-{tab.Text}-{populated}-{fontSize:0}-{small}.png"), ImageFormat.Png);
                }
                form.Scale(new SizeF(1.5F, 1.5F));
                form.PerformLayout();
                CheckTableBounds(form);
                page.SelectPluginsTab();
                form.PerformLayout();
                using var scaled = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                scaled.Save(Path.Combine(RenderOutput(), $"Settings-Plugins-{populated}-{fontSize:0}-{small}-scale150.png"), ImageFormat.Png);
                Assert.IsFalse(form.Visible);
            }
        }
        finally { WindowsFormsSettings.DefaultFont = originalFont; AppearanceObject.DefaultFont = originalAppearance; }
        await Task.CompletedTask;
    });

    [TestMethod]
    public Task PluginManagementLivesInSettingsAndSwitchPersistsWithoutLosingEdits() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        var company = new Company(new(LexwareProductLine.Pro, "fixture", "1"), "Testmandant");
        await workspace.Companies.SelectAsync(company);
        await form.OpenPartyAsync(new(company.Key, PartyKind.Customer, "1"));
        Assert.AreEqual(2, plugin.Created);
        using var settings = form.CreateSettingsDialog(true);
        var page = Field<SettingsPage>(settings, "settingsPage");
        _ = settings.Handle;
        CreateHandles(settings);
        await page.ReloadAsync();
        Assert.AreEqual("Plugins", settings.SettingsTabs.SelectedTabPage.Text);
        var management = Field<PluginPage>(page, "pluginPage");
        Assert.AreEqual(2, ((Array)Field<GridControl>(management, "catalogGrid").DataSource).Length);
        Find<CheckEdit>(page, "notificationsEdit").Checked = false;
        var catalog = Field<DevExpress.XtraGrid.Views.Items.ItemsView>(management, "catalogView");
        catalog.FocusedRowHandle = 1;
        await management.HandleCardActionAsync("activate", 1);
        Assert.AreEqual(WawiCallPro.Utilities.Operations.OperationEvent.SettingsProductPluginChanged, page.LastSettingsNotice);
        Assert.IsEmpty(management.Controls.Find("statusLabel", true));
        Assert.AreEqual(2, plugin.Disposed);
        Assert.IsNull(workspace.Companies.Current.Company);
        Assert.AreEqual("Test.Dummy", (await workspace.Settings.LoadAsync()).Options.User.ActivePluginId);
        Assert.IsFalse(Find<CheckEdit>(page, "notificationsEdit").Checked);
        await page.SaveAsync(default);
        Assert.IsFalse((await workspace.Settings.LoadAsync()).Options.User.ShowCallNotifications);
        Assert.AreEqual("Test.Dummy", (await workspace.Settings.LoadAsync()).Options.User.ActivePluginId);
        catalog.FocusedRowHandle = 0;
        await management.HandleCardActionAsync("activate", 0);
        Assert.AreEqual("Test.Lexware", (await workspace.Settings.LoadAsync()).Options.User.ActivePluginId);
        Assert.IsFalse((await workspace.Settings.LoadAsync()).Options.User.ShowCallNotifications);
        await Assert.ThrowsAsync<TelephonyException>(() => workspace.TelephonyConnection!.ConnectAsync());
        await Task.Delay(10);
        Assert.Contains("SIP-Konto", Field<LabelControl>(page, "sipStatus").Text);
        await settings.StopAsync();
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task ApplicationBrandHasSvgAndMultiResolutionExecutableIcon() => RunStaAsync(() =>
    {
        using var form = new MainForm();
        Assert.IsNotNull(form.IconOptions.SvgImage);
        Assert.IsNotNull(form.IconOptions.Icon);
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("WawiCallPro.App.AppIcon.ico")!;
        using var reader = new BinaryReader(stream);
        Assert.AreEqual((ushort)0, reader.ReadUInt16());
        Assert.AreEqual((ushort)1, reader.ReadUInt16());
        Assert.AreEqual((ushort)7, reader.ReadUInt16());
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "WawiCallProSolution.sln"))) repository = repository.Parent;
        Assert.IsNotNull(repository);
        var config = typeof(MainForm).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        var edition = ApplicationDescriptor.FromAssembly(typeof(MainForm).Assembly).ProductLine;
        var executable = Path.Combine(repository.FullName, "WawiCallPro.App", "bin", config, "net11.0-windows10.0.19041.0", "WawiCallPro.App." + edition + ".exe");
        Assert.IsTrue(File.Exists(executable));
        using var extracted = Icon.ExtractAssociatedIcon(executable);
        Assert.IsNotNull(extracted);
        using var bitmap = extracted.ToBitmap();
        var blue = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 8);
        Assert.IsTrue(Math.Abs(blue.R - 18) < 10 && Math.Abs(blue.G - 104) < 10 && Math.Abs(blue.B - 196) < 10, "Executable does not contain the application brand icon.");
        form.ClientSize = new Size(1240, 780);
        CreateHandles(form);
        form.PerformLayout();
        using var preview = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
        var destination = Path.Combine(repository.FullName, ".artifacts", "lx-startup-log");
        Directory.CreateDirectory(destination);
        preview.Save(Path.Combine(destination, "Main-icon.png"), ImageFormat.Png);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ToolbarButtonGroupsReactToTextFontDpiAndDynamicControls() => RunStaAsync(() =>
    {
        using var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 3 };
        using var first = new SimpleButton { Text = "Laden" };
        using var second = new SimpleButton { Text = "Speichern" };
        table.Controls.Add(first, 0, 0); table.Controls.Add(second, 1, 0);
        UiButtonSizing.Attach(table);
        Assert.AreEqual(first.Size, second.Size);
        var original = first.Size;
        first.Text = "Gesamten Gesprächsverlauf aktualisieren";
        Assert.IsTrue(first.Width > original.Width);
        Assert.AreEqual(first.Size, second.Size);
        using var font = new Font(first.Font.FontFamily, first.Font.Size + 8);
        second.Font = font;
        Assert.IsTrue(first.Height > original.Height, $"Original: {original}; resized: {first.Size}; fonts: {first.Font} / {second.Font}");
        Assert.AreEqual(first.Size, second.Size);
        first.Size = new(first.Width + 30, first.Height + 10);
        typeof(Control).GetMethod("OnDpiChangedAfterParent", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(first, [EventArgs.Empty]);
        Assert.AreEqual(first.Size, second.Size);
        using var added = new SimpleButton { Text = "Abbrechen" };
        table.Controls.Add(added, 2, 0);
        Assert.AreEqual(first.Size, added.Size);
        Assert.IsFalse(added.AutoSize);
        Assert.IsTrue(added.Width - TextRenderer.MeasureText(added.Text, added.Font).Width >= added.LogicalToDeviceUnits(24));
        UiButtonSizing.Attach(table);
        second.Text = "OK";
        Assert.AreEqual(first.Size, second.Size);
        Assert.AreEqual(first.Size, added.Size);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task LogSearchCtrlFTogglesFromTheLogEditorAndCloseButton() => RunStaAsync(() =>
    {
        using var host = new MainForm();
        host.PrepareForBackgroundRun();
        using var panel = new LogPanel();
        host.Controls.Add(panel); panel.BringToFront(); host.Show();
        panel.Append("Isolated search message");
        var list = Field<ListBoxControl>(panel, "listLog");
        var search = Field<LogListBoxSearchController>(panel, "searchController");
        var editor = Field<ButtonEdit>(search, "_txtSearch");
        var button = Field<DevExpress.XtraEditors.Controls.EditorButton>(search, "closeButton");
        Assert.AreEqual(1, editor.Properties.Buttons.Count);
        Assert.AreSame(button, editor.Properties.Buttons[0]);
        Assert.AreEqual(DevExpress.XtraEditors.Controls.ButtonPredefines.Clear, button.Kind);
        Assert.AreEqual("Suchtext", editor.Properties.NullValuePrompt);
        Assert.IsFalse(search.Visible);
        foreach (var useClearButton in new[] { false, true })
        {
            list.Focus();
            var key = new KeyEventArgs(Keys.Control | Keys.F);
            Assert.IsTrue(search.HandleLogKeyDown(key));
            Assert.IsTrue(key.Handled && key.SuppressKeyPress);
            Assert.IsTrue(search.Visible);
            Assert.IsTrue(editor.ContainsFocus);
            Assert.IsFalse(Field<LabelControl>(search, "_lblResult").Visible);
            editor.Text = "s";
            Assert.IsFalse(Field<LabelControl>(search, "_lblResult").Visible);
            editor.Text = "search";
            Assert.IsTrue(Field<LabelControl>(search, "_lblResult").Visible);
            Assert.Contains("<backcolor=Yellow>", list.Items[0].ToString()!);
            if (useClearButton) editor.PerformClick(button);
            else
            {
                var message = Message.Create(editor.Handle, 0x0100, (IntPtr)Keys.F, IntPtr.Zero);
                var handled = (bool)typeof(Control).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(editor, [message, Keys.Control | Keys.F])!;
                Assert.IsTrue(handled);
            }
            Assert.IsFalse(search.Visible);
            Assert.AreEqual("", editor.Text);
            Assert.DoesNotContain("<backcolor=Yellow>", list.Items[0].ToString()!);
            Assert.IsTrue(list.ContainsFocus);
        }
        Assert.IsFalse(search.HandleLogKeyDown(new KeyEventArgs(Keys.Control | Keys.Shift | Keys.F)));
        Assert.IsFalse(search.HandleLogKeyDown(new KeyEventArgs(Keys.Control | Keys.Alt | Keys.F)));
        Assert.IsFalse(search.Visible);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task LogListMatchesLxFormattingSearchAndPlainTextWithoutVisibleWindows() => RunStaAsync(() =>
    {
        AppUiStartup.Apply();
        var originalFont = WindowsFormsSettings.DefaultFont;
        var originalAppearance = AppearanceObject.DefaultFont;
        var originalSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var originalPalette = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSvgPaletteName;
        try
        {
            foreach (var (skin, palette, family, size, width) in new[] {
                ("Basic", "Blue Dark", "Tahoma", 8F, 600), ("Basic", "", "Segoe UI", 10F, 1000),
                ("Office 2019 Black", "", "Segoe UI", 16F, 600) })
            {
                DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin, palette);
                using var font = new Font(family, size);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                var logs = new LogWindowService();
                logs.LogNormal("Verbindung bereit"); logs.LogWarning("Verbindung prüfen"); logs.LogError("Fehler <tag> mit mehrzeiligem Inhalt\nWeitere Information");
                using var panel = new LogPanel(); panel.Bind(logs);
                using var host = new MainForm(); host.PrepareForBackgroundRun(); host.Font = font;
                host.Controls.Add(panel); panel.BringToFront(); host.Show();
                var list = Field<ListBoxControl>(panel, "listLog");
                Assert.AreEqual(3, list.ItemCount);
                Assert.AreEqual(SelectionMode.MultiExtended, list.SelectionMode);
                Assert.Contains("<color=Gold>", list.Items[1].ToString()!);
                Assert.Contains("<color=Red>", list.Items[2].ToString()!);
                Assert.DoesNotContain("<tag>", list.Items[2].ToString()!);
                Assert.DoesNotContain("<color", LogListBoxText.ToPlainText(list.Items[2].ToString()!));
                var search = Field<LogListBoxSearchController>(panel, "searchController");
                Assert.IsTrue(search.HandleLogKeyDown(new KeyEventArgs(Keys.Control | Keys.F)));
                panel.Size = new Size(width, 260);
                CreateHandles(panel); panel.PerformLayout();
                Assert.IsFalse(Field<LabelControl>(search, "_lblResult").Visible);
                var emptyDestination = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "lx-startup-log");
                Directory.CreateDirectory(emptyDestination);
                using (var emptySearch = new Bitmap(panel.Width, panel.Height))
                {
                    panel.DrawToBitmap(emptySearch, new Rectangle(Point.Empty, panel.Size));
                    emptySearch.Save(Path.Combine(emptyDestination, $"Log-empty-search-{skin}-{width}-{size:0}.png"), ImageFormat.Png);
                }
                Field<TextEdit>(search, "_txtSearch").Text = "Verbindung";
                Assert.Contains("2 Treffer", Field<LabelControl>(search, "_lblResult").Text);
                Assert.Contains("<backcolor=Yellow>", list.Items[0].ToString()!);
                panel.Size = new Size(width, 260);
                CreateHandles(panel); panel.PerformLayout();
                CheckTableBounds(panel);
                Assert.IsTrue(list.Bottom <= search.Top, "The search bar belongs below the log list, as in LxTranslate.");
                Assert.IsTrue(search.Height <= Math.Ceiling(search.Font.GetHeight() * 2),
                    $"Search bar is too tall for a single input row: {search.Height}");
                using var bitmap = new Bitmap(panel.Width, panel.Height);
                panel.DrawToBitmap(bitmap, new Rectangle(Point.Empty,panel.Size));
                var destination = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "lx-startup-log");
                Directory.CreateDirectory(destination);
                bitmap.Save(Path.Combine(destination, $"Log-{skin}-{width}-{size:0}.png"), ImageFormat.Png);
                if (width == 600 && size == 16F)
                {
                    panel.Scale(new SizeF(1.5F, 1.5F));
                    panel.PerformLayout(); CheckTableBounds(panel);
                    using var scaled = new Bitmap(panel.Width, panel.Height);
                    panel.DrawToBitmap(scaled, new Rectangle(Point.Empty, panel.Size));
                    scaled.Save(Path.Combine(destination, $"Log-{skin}-scale150.png"), ImageFormat.Png);
                    list.Items.Clear();
                    LogListBoxSearchController.ApplyCurrentSearch(list);
                    Assert.Contains("0 Treffer", Field<LabelControl>(search, "_lblResult").Text);
                    CheckTableBounds(panel);
                    using var emptyLog = new Bitmap(panel.Width, panel.Height);
                    panel.DrawToBitmap(emptyLog, new Rectangle(Point.Empty, panel.Size));
                    emptyLog.Save(Path.Combine(destination, $"Log-{skin}-empty-scale150.png"), ImageFormat.Png);
                }
                var listHeightWithSearch = list.Height;
                typeof(LogListBoxSearchController).GetMethod("SearchKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(search, [null, new KeyEventArgs(Keys.Escape)]);
                panel.PerformLayout();
                Assert.IsTrue(list.Height > listHeightWithSearch, "Closing search must return its space to the log list.");
                Assert.AreEqual(0.0, host.Opacity);
                Assert.IsFalse(host.ShowInTaskbar);
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = originalFont; AppearanceObject.DefaultFont = originalAppearance;
            if (string.IsNullOrEmpty(originalPalette)) DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(originalSkin);
            else DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(originalSkin, originalPalette);
        }
        return Task.CompletedTask;
    });

    [TestMethod]
    public async Task LogQueueIsBoundedAndBackendFormattersAndSecretsNeverReachDisplay()
    {
        var logs = new LogWindowService();
        using var provider = new UiLogProvider(logs);
        var logger = provider.CreateLogger("Foreign.Library");
        logger.Log(LogLevel.Error, new EventId(7), "private-password-token", new IOException("private-exception"),
            (_, _) => throw new AssertFailedException("The UI provider must not call foreign formatters."));
        OperationEvents.Write(logger, OperationEvent.HostStarted);
        var entries = logs.Drain();
        Assert.AreEqual(2, entries.Count);
        Assert.AreEqual("Anwendungsdienste sind bereit.", entries[1].Message);
        Assert.IsTrue(entries.All(entry => !entry.Message.Contains("private", StringComparison.Ordinal)));
        await Task.Run(() => { for (var i=0;i<2200;i++) logs.LogNormal("Testmeldung"); });
        var count = 0; while ((entries = logs.Drain()).Count > 0) count += entries.Count;
        Assert.AreEqual(2000, count);
    }

    [TestMethod]
    public void LogWindowSkipsRoutinePluginMessagesButShowsWarningsAndErrors()
    {
        var logs = new LogWindowService();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(new UiLogProvider(logs)));
        var plugin = new QuantarixLogAdapter(factory);
        plugin.LogInfo("synthetic plugin startup");
        plugin.LogInfo("synthetic plugin discovery");
        plugin.LogInfo("synthetic plugin ready");
        plugin.LogWarning("synthetic confidential message");
        plugin.LogError("synthetic confidential message", new IOException("synthetic confidential exception"));
        OperationEvents.Write(factory.CreateLogger("Host"), OperationEvent.HostStarted);

        var entries = logs.Drain();
        CollectionAssert.AreEqual(new[] { LogLevel.Warning, LogLevel.Error, LogLevel.Information }, entries.Select(entry => entry.Level).ToArray());
        Assert.AreEqual("Anwendungsdienste sind bereit.", entries[2].Message);
        Assert.IsFalse(entries.Any(entry => entry.Message.Contains("synthetic", StringComparison.Ordinal)));
    }

    private static string RenderOutput([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", ".artifacts", "app-shell", "settings-ui"));
    private static void CreateHandles(Control control)
    {
        _ = control.Handle;
        foreach (Control child in control.Controls) CreateHandles(child);
    }
    private static void CheckTableBounds(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            if (parent.Visible && control is TableLayoutPanel { Visible: false }) continue;
            if (parent.Parent is CallControlPanel && !control.Visible) continue;
            if (parent is XtraTabControl tabs && control is XtraTabPage tab && tabs.SelectedTabPage != tab) continue;
            if (parent is DevExpress.XtraBars.Navigation.NavigationFrame frame && control is DevExpress.XtraBars.Navigation.NavigationPage page && frame.SelectedPage != page) continue;
            if (parent is TableLayoutPanel { AutoScroll: false } && control is LabelControl or SimpleButton or TextEdit)
                Assert.IsTrue(control.Left >= 0 && control.Top >= 0 && control.Right <= parent.ClientSize.Width + 1 && control.Bottom <= parent.ClientSize.Height + 1,
                    $"Clipped {control.Name}: {control.Bounds} in {parent.ClientSize}");
            CheckTableBounds(control);
        }
    }

    [TestMethod]
    public Task CacheCompaniesAreSelectedOnlyInSettingsAndRemainIndependentOfTheActiveCompany() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var page = new SettingsPage(); page.Bind(workspace);
        await InvokeActionAsync(page, "LoadCompanies_Click");
        var view = Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "cacheView");
        view.SelectRow(0);
        await page.SaveAsync(CancellationToken.None);
        var saved = await workspace.Settings.LoadAsync();
        var selected = saved.Options.Companies.Where(company => company.IncludeInPhoneCache).ToArray();
        Assert.HasCount(1, selected);
        Assert.AreEqual("Firma A", selected[0].DisplayName);
        Assert.IsNull(workspace.Companies.Current.Company);
        view.ClearSelection();
        await page.SaveAsync(CancellationToken.None);
        Assert.IsFalse((await workspace.Settings.LoadAsync()).Options.Companies.Any(company => company.IncludeInPhoneCache));
        Assert.IsNull(typeof(MainForm).GetField("companyLookup", BindingFlags.Instance | BindingFlags.NonPublic));
    });

    [TestMethod]
    public Task CacheRefreshSavesSelectionReportsResultsAndRestoresButtonsAfterCancellation() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await workspace.Database.CreateAndMigrateAsync();
        using var page = new SettingsPage();
        page.Bind(workspace);
        page.ConfigureLayoutPersistence(services.GetRequiredService<AppUiState>());
        await InvokeActionAsync(page, "LoadCompanies_Click");
        var view = Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "cacheView");
        view.SelectRow(0);
        await InvokeActionAsync(page, "RefreshCache_Click");
        var selected = (await workspace.Settings.LoadAsync()).Options.Companies.Single(company => company.IncludeInPhoneCache);
        var cache = services.GetRequiredService<IPartyCacheRepository>();
        Assert.AreEqual(1, (await cache.GetStateAsync(selected.Company)).Revision);
        Assert.AreEqual("+49301234567", (await cache.GetAsync(new(selected.Company, PartyKind.Customer, "01")))!.Phones.Single().E164);
        Assert.AreEqual(WawiCallPro.Utilities.Operations.OperationEvent.SettingsCacheUpdated, page.LastSettingsNotice);
        Assert.Contains("1 Nummern", view.GetRowCellValue(0, "CacheStatus").ToString()!);
        Assert.IsNull(workspace.Companies.Current.Company);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var directory = (TestDirectory)workspace.Directory;
        directory.Read = async query =>
        {
            entered.SetResult();
            await release.Task;
            return new(query.Company, new([], false));
        };
        typeof(SettingsPage).GetMethod("RefreshCache_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [null, EventArgs.Empty]);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.IsFalse(Field<SimpleButton>(page, "refreshCacheButton").Enabled);
            Assert.IsFalse(Field<GridControl>(page, "cacheGrid").Enabled);
            Assert.IsTrue(Field<SimpleButton>(page, "cancelCacheButton").Enabled);
            typeof(SettingsPage).GetMethod("CancelCache_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [null, EventArgs.Empty]);
            Assert.IsTrue(Field<PageOperation>(page, "_operation").IsRunning, "Cancellation must await the source response.");
        }
        finally { release.TrySetResult(); }
        // StopAsync also exercises closing the dialog while a cancelled source call is still completing.
        await page.StopAsync();
        Assert.AreEqual(1, (await cache.GetStateAsync(selected.Company)).Revision);
        Assert.IsTrue(Field<SimpleButton>(page, "refreshCacheButton").Enabled);
        Assert.IsTrue(Field<SimpleButton>(page, "saveButton").Enabled);
        Assert.IsTrue(Field<GridControl>(page, "cacheGrid").Enabled);
        Assert.IsFalse(Field<SimpleButton>(page, "cancelCacheButton").Enabled);
        Assert.AreEqual(WawiCallPro.Utilities.Operations.OperationEvent.SettingsCancelled, page.LastSettingsNotice);
    });

    [TestMethod]
    public Task SettingsRoundtripPreservesSecretsDeviceAndCompanyScopesAndRejectsAStaleEditor() => WithWorkspace(async (workspace, services, plugin) =>
    {
        var original = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(original.Options with
        {
            SipAccount = new SipAccountOptions { Server = "test.invalid", Username = "fixture", Password = workspace.Secrets.Protect("test-secret-sentinel", SipAccountOptions.PasswordPurpose) },
            Devices = original.Options.Devices with { CaptureDeviceId = "capture-fixture", PlaybackDeviceId = "playback-fixture" },
            Companies = [new CompanySettings { Company = new(LexwareProductLine.Pro, "fixture", "01"), DefaultPhoneRegion = "DE", LocalAreaCode = "030" }]
        }, original);
        var snapshot = await workspace.Settings.LoadAsync();
        using var first = new SettingsPage(); first.Bind(workspace); first.Apply(snapshot);
        using var second = new SettingsPage(); second.Bind(workspace); second.Apply(snapshot);
        Find<CheckEdit>(first, "notificationsEdit").Checked = false;
        Find<CheckEdit>(first, "sipEnabledEdit").Checked = true;
        var expert = (SipAdvancedSettings)Field<DevExpress.XtraVerticalGrid.PropertyGridControl>(first, "sipProperties").SelectedObject;
        expert.LocalPort = 5072;
        expert.RegistrationExpirySeconds = 300;
        await first.SaveAsync(CancellationToken.None);
        var saved = await workspace.Settings.LoadAsync();
        Assert.IsFalse(saved.Options.User.ShowCallNotifications);
        Assert.IsTrue(saved.Options.SipAccount!.RegisterOnStartup);
        Assert.AreEqual(5072, saved.Options.SipAccount.Connection.LocalPort);
        Assert.AreEqual(300, saved.Options.SipAccount.Connection.RegistrationExpirySeconds);
        Assert.AreEqual("capture-fixture", saved.Options.Devices.CaptureDeviceId);
        Assert.AreEqual("playback-fixture", saved.Options.Devices.PlaybackDeviceId);
        Assert.AreEqual(snapshot.Options.Companies[0], saved.Options.Companies[0]);
        using var password = workspace.Secrets.Unprotect(saved.Options.SipAccount!.Password!, SipAccountOptions.PasswordPurpose);
        Assert.AreEqual("test-secret-sentinel", password.Reveal());
        Assert.DoesNotContain("test-secret-sentinel", await File.ReadAllTextAsync(services.GetRequiredService<ConfigurationLocation>().FilePath));
        await Assert.ThrowsAsync<ConfigurationException>(() => second.SaveAsync(CancellationToken.None));
        Assert.AreEqual("SQLite", Field<LabelControl>(first, "providerValue").Text);
        Assert.AreEqual(CommunicationDatabaseProvider.Sqlite, (await workspace.Settings.LoadAsync()).Options.Database.Provider);
    });

    [TestMethod]
    public Task DatabaseRibbonAndHistoryUseRealStorageWithoutCreatingOnReadAndSaveANote() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var database = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        database.PrepareForBackgroundRun();
        _ = database.Handle;
        typeof(Form).GetMethod("OnLoad", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(database, [EventArgs.Empty]);
        await ClickRibbonAsync(database, "databaseStatusItem");
        Assert.IsFalse(File.Exists(Path.Combine(workspace.Paths.RootDirectory, "communications.db")));
        await workspace.Database.CreateAndMigrateAsync();
        await ClickRibbonAsync(database, "databaseStatusItem");
        Assert.Contains("betriebsbereit", Field<LabelControl>(database, "connectionLabel").Text);
        Assert.IsFalse(Field<LabelControl>(database, "connectionLabel").Visible);
        Assert.AreEqual(1, Field<TableLayoutPanel>(database, "contentLayout").RowCount);
        Assert.AreEqual(1, Field<DevExpress.XtraBars.Docking2010.Views.Tabbed.TabbedView>(database, "tabbedView").Documents.Count);
        Assert.IsTrue(Field<DevExpress.XtraBars.BarButtonItem>(database, "databaseBackupItem").Enabled);
        Assert.AreEqual(DatabaseSchemaState.Current, (await workspace.Database.GetStatusAsync()).State);
        var now = DateTimeOffset.UtcNow;
        var call = await services.GetRequiredService<ICallJournal>().BeginAsync(new CallSnapshot
        {
            Id = Guid.NewGuid(), Revision = 0, Direction = CallDirection.Incoming, State = CallState.Ringing,
            LocalAddress = new(NumberPresentation.Available, "100"), RemoteAddress = new(NumberPresentation.Available, "+49301234567"),
            StartedAtUtc = now, StateChangedAtUtc = now
        });
        database.Navigate("history");
        var history = ((Panel)Field<Dictionary<string, DevExpress.XtraBars.Docking2010.Views.BaseDocument>>(database, "_documents")
            ["history"].Control).Controls.OfType<HistoryPage>().Single();
        await WaitForOperationAsync(history);
        var historyView = Field<DevExpress.XtraGrid.Views.Grid.GridView>(history, "view");
        Assert.AreEqual(1, historyView.DataRowCount);
        Assert.AreEqual("+49301234567", historyView.GetRowCellValue(0, "Rufnummer"));
        Assert.Contains("+49301234567", Field<MemoEdit>(history, "detailsEdit").Text);
        Field<MemoEdit>(history, "noteEdit").Text = "Isolierte UI-Notiz";
        await InvokeActionAsync(history, "SaveNote_Click");
        Assert.AreEqual("Isolierte UI-Notiz", (await workspace.History.GetCallAsync(call.Id))!.Notes.Single().Text);
        history.Size = new Size(900, 650);
        CreateHandles(history);
        var historyTabs = Field<XtraTabControl>(history, "historyTabs");
        foreach (XtraTabPage tab in historyTabs.TabPages)
        {
            historyTabs.SelectedTabPage = tab;
            history.PerformLayout();
            using var bitmap = new Bitmap(history.Width, history.Height);
            history.DrawToBitmap(bitmap, new Rectangle(Point.Empty, history.Size));
            Directory.CreateDirectory(RenderOutput());
            bitmap.Save(Path.Combine(RenderOutput(), "History-populated-" + historyTabs.SelectedTabPageIndex + ".png"), ImageFormat.Png);
        }
    });

    [TestMethod]
    public Task HistoryLoadsEntireDateRangeAndKeepsActionsCompact() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await workspace.Database.CreateAndMigrateAsync();
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearance = AppearanceObject.DefaultFont;
        var oldSkin = DevExpress.LookAndFeel.UserLookAndFeel.Default.ActiveSkinName;
        var output = Path.Combine(RenderOutput(), "history-layout");
        Directory.CreateDirectory(output);
        try
        {
            foreach (var populated in new[] { false, true })
            {
                if (populated)
                {
                    var journal = services.GetRequiredService<ICallJournal>();
                    var now = DateTimeOffset.UtcNow;
                    for (var index = 0; index < 501; index++)
                        await journal.BeginAsync(new()
                        {
                            Id = Guid.NewGuid(), Revision = 0, Direction = CallDirection.Incoming, State = CallState.Ringing,
                            LocalAddress = new(NumberPresentation.Available, "100"),
                            RemoteAddress = new(NumberPresentation.Available, "caller-" + index),
                            StartedAtUtc = now, StateChangedAtUtc = now
                        });
                }
                foreach (var (width, family, fontSize, scale, skin, palette) in new[] {
                    (1400, "Segoe UI", 10F, 1F, "Basic", ""), (900, "Tahoma", 8F, 1.25F, "Basic", "Blue Dark"),
                    (640, "Segoe UI", 16F, 1F, "Office 2019 Black", ""), (720, "Segoe UI", 10F, 1.5F, "Basic", "") })
                {
                    DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(skin, palette);
                    using var font = new Font(family, fontSize);
                    WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = font;
                    using var page = new HistoryPage();
                    page.Font = font; page.Size = new(width, 560); page.Bind(workspace, null);
                    using var host = new MainForm();
                    host.PrepareForBackgroundRun(); host.MinimumSize = Size.Empty; host.Font = font;
                    host.Controls.Add(page); page.BringToFront(); host.ClientSize = page.Size;
                    host.Show();
                    CreateHandles(page);
                    if (scale != 1F) page.Scale(new SizeF(scale, scale));
                    page.PerformLayout();
                    await InvokeActionAsync(page, "Refresh_Click");
                    var view = Field<DevExpress.XtraGrid.Views.Grid.GridView>(page, "view");
                    CollectionAssert.AreEqual(new[] { "Beginn", "Richtung", "Rufnummer", "Mandant", "Rechner", "Zustand", "Dauer", "Playback" },
                        view.VisibleColumns.Select(column => column.FieldName).ToArray());
                    Assert.AreEqual(populated ? 501 : 0, view.DataRowCount);
                    Assert.AreEqual("Bis", Field<LabelControl>(page, "toLabel").Text);
                    Assert.IsFalse(view.OptionsFind.AlwaysVisible);
                    Assert.IsFalse(view.IsFindPanelVisible);
                    var historyGrid = Field<GridControl>(page, "grid");
                    historyGrid.Focus();
                    typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(historyGrid, [new KeyEventArgs(Keys.Control | Keys.F)]);
                    Assert.IsTrue(view.IsFindPanelVisible, "Ctrl+F must open the built-in GridView find panel.");
                    if (populated)
                    {
                        view.ApplyFindFilter("caller-500");
                        Assert.AreEqual(1, view.DataRowCount, "The built-in search must include records beyond the old first page.");
                        view.ApplyFindFilter("");
                        await WaitForOperationAsync(page);
                    }
                    var button = Field<SimpleButton>(page, "refreshButton");
                    view.HideFindPanel();
                    Assert.IsFalse(view.IsFindPanelVisible);
                    var from = Field<DateEdit>(page, "fromEdit");
                    var to = Field<DateEdit>(page, "toEdit");
                    Assert.AreEqual(from.Width, to.Width);
                    Assert.IsTrue(button.Height <= Math.Ceiling(button.Font.GetHeight() * 2.5) + page.LogicalToDeviceUnits(2), "The common toolbar metrics must not produce an oversized action.");
                    var fromLabel = Field<LabelControl>(page, "fromLabel");
                    Assert.IsTrue(Math.Abs(fromLabel.PointToScreen(new Point(0, fromLabel.Height / 2)).Y - from.PointToScreen(new Point(0, from.Height / 2)).Y) <= page.LogicalToDeviceUnits(2));
                    var filters = Field<TableLayoutPanel>(page, "filters");
                    if (filters.GetRow(button) == filters.GetRow(Field<TableLayoutPanel>(page, "fromGroup")))
                        Assert.IsTrue(Math.Abs(button.PointToScreen(new Point(0, button.Height / 2)).Y - from.PointToScreen(new Point(0, from.Height / 2)).Y) <= page.LogicalToDeviceUnits(2));
                    Assert.IsTrue(button.Width < page.ClientSize.Width / 2);
                    Assert.IsTrue(button.Width - TextRenderer.MeasureText(button.Text, button.Font).Width >= page.LogicalToDeviceUnits(24));
                    CheckTableBounds(page);
                    using var shot = new Bitmap(page.Width, page.Height);
                    page.DrawToBitmap(shot, new Rectangle(Point.Empty, page.Size));
                    shot.Save(Path.Combine(output, $"history-{populated}-{width}-{fontSize}-{scale}-{skin}-{palette}.png"), ImageFormat.Png);
                    await page.StopAsync();
                }
            }
        }
        finally
        {
            DevExpress.LookAndFeel.UserLookAndFeel.Default.SetSkinStyle(oldSkin);
            WindowsFormsSettings.DefaultFont = oldFont; AppearanceObject.DefaultFont = oldAppearance;
        }
    });

    [TestMethod]
    public Task ProtectedSipReplaySurvivesLostAcknowledgementAndPrecedesSqliteRecovery() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await workspace.Database.CreateAndMigrateAsync();
        var persistence = services.GetRequiredService<ISipCallPersistence>();
        var database = services.GetRequiredService<ApplicationConfigurationService>().Current.Options.Database;
        var origin = await services.GetRequiredService<ICallOriginProvider>().CaptureAsync();
        var now = DateTimeOffset.UtcNow.AddSeconds(-20);
        var ringing = new CallSnapshot { Id = Guid.NewGuid(), Revision = 1, Origin = origin, Direction = CallDirection.Incoming, State = CallState.Ringing,
            LocalAddress = new(NumberPresentation.Available, "isolated-line"), RemoteAddress = new(NumberPresentation.Withheld),
            StartedAtUtc = now, StateChangedAtUtc = now };
        var connected = ringing with { Revision = 2, State = CallState.Connected, AnsweredAtUtc = now.AddSeconds(3), StateChangedAtUtc = now.AddSeconds(3) };
        var ended = connected with { Revision = 3, State = CallState.Ended, EndedAtUtc = now.AddSeconds(10), StateChangedAtUtc = now.AddSeconds(10), EndReason = CallEndReason.RemoteHangup };
        var unfinished = ringing with { Id = Guid.NewGuid() };
        using (var original = new ProtectedSipCallOutbox(workspace.Paths, workspace.Secrets, workspace.Application))
        {
            await original.OpenAsync(database);
            foreach (var call in new[] { ringing, connected, ended, unfinished }) await original.AppendAsync(call);
            // The first commit succeeded but the process stopped before acknowledging its journal entry.
            await persistence.SaveAsync(ringing);
        }
        using (var restarted = new ProtectedSipCallOutbox(workspace.Paths, workspace.Secrets, workspace.Application))
        {
            foreach (var call in await restarted.OpenAsync(database))
            {
                await persistence.SaveAsync(call);
                restarted.Acknowledge(call);
            }
            await persistence.RecoverAsync();
        }
        var completed = (await workspace.History.GetCallAsync(ended.Id))!;
        Assert.AreEqual(ended, completed.Call);
        Assert.HasCount(3, completed.Events);
        Assert.AreEqual(TimeSpan.FromSeconds(7), completed.Call.EndedAtUtc - completed.Call.AnsweredAtUtc);
        var interrupted = (await workspace.History.GetCallAsync(unfinished.Id))!;
        Assert.AreEqual(CallEndReason.Interrupted, interrupted.Call.EndReason);
        Assert.AreEqual(origin, interrupted.Call.Origin);
        Assert.HasCount(2, interrupted.Events);
    });

    [TestMethod]
    public Task SipStatePersistenceRetainsOriginAndRecoversOnlyUnfinishedWorkstationCalls() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await workspace.Database.CreateAndMigrateAsync();
        var persistence = services.GetRequiredService<ISipCallPersistence>();
        var now = DateTimeOffset.UtcNow;
        var initial = new CallSnapshot { Id = Guid.NewGuid(), Revision = 0, Direction = CallDirection.Incoming, State = CallState.Created,
            LocalAddress = new(NumberPresentation.Available, "workstation"), RemoteAddress = new(NumberPresentation.Withheld),
            StartedAtUtc = now, StateChangedAtUtc = now };
        var saved = await persistence.SaveAsync(initial);
        Assert.IsNotNull(saved.Origin);
        var ringing = saved with { Revision = 1, State = CallState.Ringing, StateChangedAtUtc = now.AddSeconds(1) };
        await persistence.SaveAsync(ringing);
        var repository = services.GetRequiredService<ICallRepository>();
        var beforeRetry = (await repository.GetAsync(initial.Id))!;
        Assert.AreEqual(ringing, await persistence.SaveAsync(ringing));
        Assert.AreEqual(beforeRetry.Version, (await repository.GetAsync(initial.Id))!.Version);
        await persistence.RecoverAsync();
        var history = await workspace.History.GetCallAsync(initial.Id);
        Assert.IsNotNull(history);
        Assert.AreEqual(CallState.Failed, history.Call.State);
        Assert.AreEqual(CallEndReason.Interrupted, history.Call.EndReason);
        Assert.AreEqual(saved.Origin, history.Call.Origin);
        Assert.AreEqual(2L, history.Call.Revision);
        Assert.HasCount(2, history.Events);
        Assert.AreEqual(history.Call, await persistence.SaveAsync(ringing));
        Assert.HasCount(2, (await workspace.History.GetCallAsync(initial.Id))!.Events);
        await persistence.RecoverAsync();
        Assert.AreEqual(2L, (await workspace.History.GetCallAsync(initial.Id))!.Call.Revision);
    });

    [TestMethod]
    public Task DatabaseRibbonBlocksConcurrentCommandsAndShutdownAwaitsCancellation() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        _ = form.Handle;
        typeof(Form).GetMethod("OnLoad", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [EventArgs.Empty]);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<CancellationToken, Task> pending = async token =>
        {
            using var registration = token.Register(() => cancelled.TrySetResult());
            entered.SetResult();
            await release.Task;
            token.ThrowIfCancellationRequested();
        };
        var running = (Task)typeof(MainForm).GetMethod("RunDatabaseAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [pending])!;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.IsTrue(new[] { "databaseStatusItem", "databaseSetupItem", "databaseBackupItem", "databaseRestoreItem" }
                .All(name => !Field<DevExpress.XtraBars.BarButtonItem>(form, name).Enabled));
            Field<DevExpress.XtraBars.BarButtonItem>(form, "databaseSetupItem").PerformClick();
            Assert.IsFalse(File.Exists(Path.Combine(workspace.Paths.RootDirectory, "communications.db")));
            var closing = form.PrepareToCloseAsync();
            await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.IsFalse(closing.IsCompleted, "Shutdown must await the database operation before disposing its controls.");
            release.TrySetResult();
            await closing;
            await running;
        }
        finally { release.TrySetResult(); await running; }
    });

    [TestMethod]
    public Task NavigationReusesTabsAndCompanyBoundPluginViewsAreDisposedBeforeShutdown() => WithWorkspace(async (workspace, services, plugin) =>
    {
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        _ = form.Handle;
        typeof(Form).GetMethod("OnLoad", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, [EventArgs.Empty]);
        foreach (var name in new[] { "database", "history", "help", "about", "database" }) form.Navigate(name);
        Assert.AreSame(Field<DevExpress.XtraBars.Ribbon.RibbonPage>(form, "databaseRibbon"), Field<DevExpress.XtraBars.Ribbon.RibbonControl>(form, "ribbon").SelectedPage);
        Assert.AreEqual(4, Field<DevExpress.XtraBars.Docking2010.Views.Tabbed.TabbedView>(form, "tabbedView").Documents.Count);
        var navigation = Field<DevExpress.XtraBars.Navigation.AccordionControl>(form, "navigation");
        CollectionAssert.AreEqual(new[] { "Startseite", "Gesprächshistorie", "E-Mails", "Kunden und Lieferanten", "Einstellungen" }, navigation.Elements.Select(element => element.Text).ToArray());
        Assert.IsFalse(Field<DevExpress.XtraBars.Ribbon.RibbonControl>(form, "ribbon").Items.OfType<DevExpress.XtraBars.BarButtonItem>().Any(item => item.Caption.Contains("Plugin", StringComparison.OrdinalIgnoreCase)));
        using var navigationImage = new Bitmap(navigation.Width, navigation.Height);
        navigation.DrawToBitmap(navigationImage, new Rectangle(Point.Empty, navigation.Size));
        var navigationOutput = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(RenderOutput()))!, "lx-startup-log");
        Directory.CreateDirectory(navigationOutput);
        navigationImage.Save(Path.Combine(navigationOutput, "Navigation-text.png"), ImageFormat.Png);
        Assert.AreEqual(0, plugin.Created);
        var company = new Company(new(LexwareProductLine.Pro, "fixture", "1"), "Testmandant");
        await workspace.Companies.SelectAsync(company);
        await form.OpenPartyAsync(new(company.Key, PartyKind.Customer, "1"));
        Assert.AreEqual(2, plugin.Created);
        Assert.AreEqual(6, Field<DevExpress.XtraBars.Docking2010.Views.Tabbed.TabbedView>(form, "tabbedView").Documents.Count);
        await form.PrepareToCloseAsync();
        Assert.AreEqual(2, plugin.Disposed);
        Assert.IsFalse(form.Visible);
        Assert.IsTrue(new[] { "homeItem", "historyItem", "closeItem", "trayItem", "exitItem", "databaseStatusItem", "databaseSetupItem", "databaseBackupItem", "databaseRestoreItem", "settingsItem", "resetItem", "fontItem", "helpItem", "aboutItem" }
            .All(name => Field<DevExpress.XtraBars.BarButtonItem>(form, name).ImageOptions.SvgImage is not null));
    });

    [TestMethod]
    public Task ClosingAPageCancelsAndAwaitsItsOutstandingWork() => RunStaAsync(async () =>
    {
        using var owner = new Panel(); using var label = new LabelControl(); using var operation = new PageOperation(owner, label);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = operation.RunAsync(async token =>
        {
            started.SetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { await released.Task; }
        });
        await started.Task;
        var stop = operation.StopAsync();
        Assert.IsFalse(stop.IsCompleted);
        released.SetResult();
        await stop; await work;
        Assert.IsFalse(operation.IsRunning);
    });

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public Task SettingsClosesAfterOneRequestAndAwaitsPendingWork(bool useButton, bool pendingWork) => RunStaAsync(async () =>
    {
        using var dialog = new FrmSettings();
        dialog.PrepareForBackgroundRun();
        _ = dialog.Handle;
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task CheckCloseAsync()
        {
            try
            {
                var page = Field<SettingsPage>(dialog, "settingsPage");
                using var operation = new PageOperation(page, _ => { });
                typeof(SettingsPage).GetField("_operation", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, operation);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var work = pendingWork ? operation.RunAsync(async token =>
                {
                    try { await Task.Delay(Timeout.Infinite, token); }
                    finally { await release.Task; }
                }) : Task.CompletedTask;
                if (useButton) Field<SimpleButton>(page, "cancelButton").PerformClick();
                else dialog.Close();
                if (pendingWork)
                {
                    Assert.IsTrue(dialog.Visible);
                    release.SetResult();
                }
                var deadline = DateTime.UtcNow.AddSeconds(2);
                while (dialog.Visible && DateTime.UtcNow < deadline) await Task.Delay(10);
                Assert.IsFalse(dialog.Visible, "A single close request must close the modal dialog after its work stops.");
                await work;
                completed.TrySetResult();
            }
            catch (Exception exception) { completed.TrySetException(exception); }
            finally { if (dialog.Visible) dialog.Dispose(); }
        }
        dialog.BeginInvoke(new Action(() => _ = CheckCloseAsync()));
        dialog.ShowDialog();
        await completed.Task;
    });

    private sealed class PendingDatabaseSetup(WawiCallPro.Utilities.Persistence.IDatabaseSetupService inner) : WawiCallPro.Utilities.Persistence.IDatabaseSetupService
    {
        internal DatabaseConnectionTestResult Result { get; init; } = new(true, "Completed");
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<ConfigurationSnapshot> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public WawiCallPro.Utilities.Persistence.DatabaseSetupDraft ReadDraft(ConfigurationSnapshot snapshot) => inner.ReadDraft(snapshot);
        public async Task<WawiCallPro.Utilities.Persistence.DatabaseConnectionTestResult> TestAsync(WawiCallPro.Utilities.Persistence.DatabaseSetupDraft draft, CancellationToken cancellationToken = default)
        {
            using var registration = cancellationToken.Register(() => Cancelled.TrySetResult());
            Entered.TrySetResult();
            await Release.Task;
            cancellationToken.ThrowIfCancellationRequested();
            return Result;
        }
        public Task<DatabaseMigrationStatus> InspectAsync(WawiCallPro.Utilities.Persistence.DatabaseSetupDraft draft, CancellationToken cancellationToken = default) => inner.InspectAsync(draft, cancellationToken);
        public Task<DatabaseMigrationStatus> InitializeAsync(WawiCallPro.Utilities.Persistence.DatabaseSetupDraft draft, bool approveEmpty, IProgress<DatabaseMigrationProgress>? progress = null, CancellationToken cancellationToken = default) => inner.InitializeAsync(draft, approveEmpty, progress, cancellationToken);
        public Task SaveAsync(WawiCallPro.Utilities.Persistence.DatabaseSetupDraft draft, ConfigurationSnapshot expected, CancellationToken cancellationToken = default) => inner.SaveAsync(draft, expected, cancellationToken);
    }

    private static Task WithWorkspace(Func<AppWorkspace, IServiceProvider, TestPlugin, Task> action, ITelephonyService? telephony = null, Action<IServiceCollection>? configure = null) =>
        WithWorkspace(action, TimeSpan.FromSeconds(40), telephony, configure);

    private static Task WithWorkspace(Func<AppWorkspace, IServiceProvider, TestPlugin, Task> action, TimeSpan timeout,
        ITelephonyService? telephony = null, Action<IServiceCollection>? configure = null) => RunStaAsync(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "WawiCallPro-shell-" + Guid.NewGuid().ToString("N"));
        var plugin = new TestPlugin();
        using var context = new WindowsFormsSynchronizationContext();
        var host = WawiCallHost.CreateBuilder(typeof(MainForm).Assembly).ConfigureServices(services =>
        {
            services.AddSingleton(new ConfigurationLocation(root));
            services.AddSingleton<IHostLifetime, AppHostLifetime>();
            services.AddSingleton<IUiDispatcher>(new SynchronizationContextUiDispatcher(context));
            services.AddSingleton<IBusinessDirectory, TestDirectory>();
            WawiCallPro.Utilities.Persistence.PhoneSearchIndexRegistration.AddPhoneSearchIndex(services);
            services.AddSingleton<IProductPluginRuntime>(new TestRuntime(plugin));
            services.AddSingleton<WawiCallPro.Interfaces.PhoneNumbers.IPhoneCacheService, WawiCallPro.Utilities.Persistence.PhoneCacheService>();
            services.AddSingleton<IPluginViewAccess, PluginViewAccess>();
            services.AddSingleton(new WawiCallPro.Utilities.Plugins.SharedPluginContractAssembly(typeof(IWawiCallPluginSettings).Assembly));
            services.AddSingleton(new StartupExecutionMode(true));
            services.AddSingleton<AppUiState>(); services.AddSingleton<AppWorkspace>();
            services.AddSingleton<CallNotesSessionFactory>();
            WawiCallPro.Office.MailServiceRegistration.AddMailConnectors(services);
            services.AddSingleton<IAutoStartRegistry, StartupRegistryDouble>();
            services.AddSingleton<IAppAutoStart>(provider => new WindowsAppAutoStart(provider.GetRequiredService<IAutoStartRegistry>(),
                new("WawiCallPro.App.Test", "\"C:\\Fixture App\\WawiCallPro.App.Test.exe\""), new StartupExecutionMode(false)));
                services.AddSipTelephony(false);
            if (telephony is not null) services.AddSingleton(telephony);
            if (telephony is ITelephonyConnection connection) services.AddSingleton(connection);
            configure?.Invoke(services);
        }).Build();
        try
        {
            await host.StartAsync();
            await action(host.Services.GetRequiredService<AppWorkspace>(), host.Services, plugin);
        }
        finally
        {
            await host.StopAsync();
            await ((IAsyncDisposable)host).DisposeAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }, timeout);

    private static async Task ClickRibbonAsync(MainForm form, string item)
    {
        Field<DevExpress.XtraBars.BarButtonItem>(form, item).PerformClick();
        await WaitForOperationAsync(form);
    }

    private static async Task InvokeActionAsync(Control page, string handler)
    {
        page.GetType().GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [null, EventArgs.Empty]);
        await WaitForOperationAsync(page);
    }
    private static async Task WaitForOperationAsync(Control page)
    {
        var operation = Field<PageOperation>(page, "_operation");
        var timeout = DateTime.UtcNow.AddSeconds(15);
        while (operation.IsRunning && DateTime.UtcNow < timeout) await Task.Delay(10);
        Assert.IsFalse(operation.IsRunning, "UI action did not finish.");
    }
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value)!;
    private static T Find<T>(Control parent, string name) where T : Control => parent.Controls.Find(name, true).OfType<T>().Single();
    private static Task RunStaAsync(Func<Task> action) => RunStaAsync(action, TimeSpan.FromSeconds(40));

    private static async Task RunStaAsync(Func<Task> action, TimeSpan timeout)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            using var context = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(context);
            EventHandler? start = null;
            start = async (_, _) =>
            {
                Application.Idle -= start;
                try { await action(); done.TrySetResult(); }
                catch (Exception exception) { done.TrySetException(exception); }
                finally { Application.ExitThread(); }
            };
            Application.Idle += start;
            ThreadExceptionEventHandler failure = (_, args) => { done.TrySetException(args.Exception); Application.ExitThread(); };
            Application.ThreadException += failure;
            try { Application.Run(); }
            finally { Application.ThreadException -= failure; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        try { await done.Task.WaitAsync(timeout); }
        finally { Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(2))); }
    }
    private sealed class StartupRegistryDouble : IAutoStartRegistry
    {
        internal string? Command;
        internal bool FailRead;
        internal bool FailWrite;
        internal int Writes;
        internal int Deletes;
        public string? Read(string name) => FailRead ? throw new UnauthorizedAccessException("registry-read-sentinel") : Command;
        public void Write(string name, string command) { if (FailWrite) throw new UnauthorizedAccessException("registry-write-sentinel"); Command = command; Writes++; }
        public void Delete(string name) { Command = null; Deletes++; }
    }
    private sealed class TestDirectory(ApplicationDescriptor application) : IBusinessDirectory
    {
        internal Func<PartyQuery, Task<PartyPage>>? Read;
        internal Func<CancellationToken, Task<ImmutableArray<Company>>>? ReadCatalog;
        internal Func<PartyKey, CancellationToken, Task<Party?>>? ReadParty;
        private LexwareProductLine ProductLine => Enum.Parse<LexwareProductLine>(application.ProductLine);
        public Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken cancellationToken = default) => ReadCatalog?.Invoke(cancellationToken) ?? Task.FromResult(ImmutableArray.Create(
            new Company(new(ProductLine, "installation-A", "1"), "Firma A"),
            new Company(new(ProductLine, "installation-B", "1"), "Firma B")));
        public Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken cancellationToken = default) => Read is not null ? Read(query) : Task.FromResult(new PartyPage(query.Company, new([new Party
        {
            Key = new(query.Company, PartyKind.Customer, "01"), DisplayName = "Testkunde",
            Phones = [new("+49 30 1234567", PhoneKind.Telephone, new("fixture", "01", "telephone"))]
        }], false)));
        public Task<Party?> GetPartyAsync(PartyKey key, CancellationToken cancellationToken = default) => ReadParty?.Invoke(key, cancellationToken) ?? Task.FromResult<Party?>(new() { Key = key, DisplayName = "Aktuelle Stammdaten", Number = "100" });
    }
    private sealed class TestRuntime(TestPlugin plugin) : IProductPluginRuntime, IProductPluginSelection, IProductPluginAvailability
    {
        internal bool BusinessAvailable = true;
        internal ProductPluginChoice TestSource { get; set; } = new("Test.Dummy", "Dummy-Plugin (Testbetrieb)", "1.0");
        public bool CanUseActivePlugin => BusinessAvailable || ActivePluginId == TestSource.Id;
        public bool CanActivate(string id) => BusinessAvailable || id == TestSource.Id;
        internal bool HasCatalog = true;
        public bool IsLoaded => true;
        public string? ActivePluginId { get; private set; } = "Test.Lexware";
        internal Action? ReadCatalog;
        public IReadOnlyList<ProductPluginChoice> GetAvailablePlugins()
        {
            ReadCatalog?.Invoke();
            return !HasCatalog ? [] : [new("Test.Lexware", "Lexware – Testadapter", "1.0"), TestSource];
        }
        public Task SwitchAsync(string id, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); ActivePluginId = id; return Task.CompletedTask; }
        public Task<T> UseAsync<T>(Func<IWawiCallPlugin, CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default) => operation(plugin, cancellationToken);
    }
    private sealed class TestPlugin : IWawiCallPluginMasterData, IWawiCallPluginViews, IAsyncWawiCallPluginViews, IWawiCallPluginWorkspaces, IWawiCallPluginSettings, IWawiCallPluginShell, IBusinessDirectoryConnectionState
    {
        internal Action<IPluginShellUi>? ShellRegistration;
        public void RegisterShell(IPluginShellUi host) => ShellRegistration?.Invoke(host);
        internal bool ConnectionConfigured = true;
        public bool IsConnectionConfigured => ConnectionConfigured;
        internal Func<long>? ReadConnectionRevision;
        public long ConnectionRevision => ReadConnectionRevision?.Invoke() ?? 0;
        internal Func<IPluginConnectionEditContext, IPluginSettingsView>? SettingsFactory;
        public bool HasConnectionSettings => SettingsFactory is not null;
        public string ConnectionSettingsTitle { get; set; } = "Zugang";
        public IPluginSettingsView CreateConnectionSettings(IPluginConnectionEditContext context) => SettingsFactory!(context);
        public IPluginLifetimeResource CreatePartySearch(IPartySearchWorkspaceFactory factory) => factory.Create();
        internal int Created;
        internal int Disposed;
        internal Func<string, PartyKey, CancellationToken, Task<IPluginViewLease>>? CreateAsync;
        internal readonly List<Control> CreatedControls = [];
        internal readonly List<PartyKey> CreatedParties = [];
        public string Name => "Isoliertes Ansichtsplugin";
        public Version Version { get; } = new(1, 0);
        public LexwareProductLine ProductLine { get; set; } = LexwareProductLine.Pro;
        public IBusinessDirectory Directory => throw new NotSupportedException();
        public IPartyMasterDataDirectory MasterData { get; set; } = null!;
        public void Initialize(Quantarix.Plugin.Abstractions.IPluginHost host) { }
        public void Configure(IWawiCallHostServices services) { }
        public void Execute() => throw new NotSupportedException();
        public void Shutdown() { }
        internal IReadOnlyList<PluginViewDescriptor>? ViewDescriptors;
        public IReadOnlyList<PluginViewDescriptor> GetViews() => ViewDescriptors ?? [new("master", "Stammdaten"), new("orders", "Aufträge")];
        public IPluginViewLease CreateView(string id, PartyKey party)
        { Created++; var panel = new Panel(); CreatedControls.Add(panel); CreatedParties.Add(party); return new Lease(panel, () => Disposed++); }
        public Task<IPluginViewLease> CreateViewAsync(string id, PartyKey party, CancellationToken cancellationToken) =>
            CreateAsync?.Invoke(id, party, cancellationToken) ?? Task.FromResult(CreateView(id, party));
        private sealed class Lease(Control view, Action disposed) : IPluginViewLease, IPluginViewEditState
        {
            public Control View => view;
            public bool HasUnsavedChanges => view.Tag is true;
            public void Dispose() { view.Dispose(); disposed(); }
        }
    }
}
