using DevExpress.XtraEditors;
using System.ComponentModel;
using WawiCallPro.App.Hosting;
using WawiCallPro.Audio;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Views;

public partial class FrmSettings : XtraForm
{
    private bool _canClose;
    private bool _closing;
    private bool _backgroundRun;
    private string? _explicitTab;
    private bool _sizingMinimum;
    private Task? _stopTask;
    private DialogResult _closeResult = DialogResult.Cancel;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<DialogResult>? ConfirmUnsavedChanges { get; set; }
    internal void PrepareForBackgroundRun()
    {
        _backgroundRun = true;
        Opacity = 0;
        ShowInTaskbar = false;
    }
    protected override bool ShowWithoutActivation => _backgroundRun || base.ShowWithoutActivation;
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            if (_backgroundRun) parameters.ExStyle |= 0x08000000;
            return parameters;
        }
    }
    public FrmSettings()
    {
        InitializeComponent(); UiButtonSizing.Attach(this); AppIconHelper.Apply(this);
        Opacity = 0;
        WindowWorkArea.Attach(this);
        settingsPage.CloseRequested += Settings_CloseRequested;
        settingsPage.SaveCompleted += Settings_SaveCompleted;
        settingsPage.RestartRequested += Settings_RestartRequested; settingsPage.ContentSizeChanged += ContentSize_Changed;
        SizeChanged += ContentSize_Changed; FontChanged += ContentSize_Changed; DpiChanged += ContentSize_DpiChanged; Shown += Settings_Shown;
    }
    private void ContentSize_Changed(object? sender, EventArgs e)
    {
        if (_sizingMinimum || !IsHandleCreated || IsDisposed || settingsPage.Width < LogicalToDeviceUnits(300)) return;
        _sizingMinimum = true;
        try
        {
            var height = settingsPage.GetMinimumWindowHeight() + layout.Padding.Vertical + settingsPage.Margin.Vertical
                + Height - ClientSize.Height;
            var area = WindowWorkArea.GetArea(this);
            MinimumSize = WindowWorkArea.LimitMinimum(new Size(LogicalToDeviceUnits(680), height), area);
            WindowWorkArea.Constrain(this, area);
            settingsPage.FitSipViewport(Height >= area.Height - LogicalToDeviceUnits(2));
        }
        finally { _sizingMinimum = false; }
    }
    internal event EventHandler? CallTabTitleSaved
    {
        add => settingsPage.CallTabTitleSaved += value;
        remove => settingsPage.CallTabTitleSaved -= value;
    }

    internal bool RestartRequested { get; private set; }
    private void ContentSize_DpiChanged(object? sender, DpiChangedEventArgs e) => ContentSize_Changed(sender, e);
    private void Settings_RestartRequested(object? sender, EventArgs e)
    {
        RestartRequested = true;
        Settings_SaveCompleted(sender, e);
    }
    public FrmSettings(AppWorkspace workspace, Func<Task>? beforePluginSwitch = null, Func<Task>? afterPluginSwitch = null) : this()
    {
        settingsPage.Bind(workspace, deferInitialBinding: true);
        settingsPage.ConfigurePluginSwitch(beforePluginSwitch, afterPluginSwitch);
    }
    internal void SelectPluginsTab() => SelectAutomationTab("plugin");
    internal void SelectMailTab() { _explicitTab = "settings-mail"; settingsPage.SelectMailTab(); }
    internal void SelectAutomationTab(string id)
    {
        if (id == "settings") return;
        _explicitTab = id;
        settingsPage.SelectAutomationTab(id);
    }
    internal bool TryCaptureRegisteredHotkey(string? value) => settingsPage.TryCaptureRegisteredHotkey(value);
    internal void ConfigureAudioDevices(WawiCallPro.Interfaces.Audio.IAudioDeviceCatalog catalog) => settingsPage.ConfigureAudioDevices(catalog);
    internal void ConfigureAnnouncementSpeech(
        Func<AnnouncementSpeechProvider, CancellationToken, Task<IAnnouncementSpeech?>>? resolve) =>
        settingsPage.ConfigureAnnouncementSpeech(resolve);
    internal DevExpress.XtraTab.XtraTabControl SettingsTabs => settingsPage.SettingsTabs;
    internal async Task<bool> PrepareAsync(CancellationToken token = default)
    {
        await settingsPage.ReloadAsync().WaitAsync(token);
        if (_explicitTab is null) settingsPage.RestoreSettingsTab();
        return settingsPage.HasLoadedSettings;
    }
    internal Task StopAsync() => _stopTask ??= settingsPage.StopAsync();
    internal void ConfigureLayoutPersistence(AppUiState? state)
    {
        settingsPage.ConfigureLayoutPersistence(state);
        state?.AttachWindow(this, "FrmSettings");
    }
    private void Settings_CloseRequested(object? sender, EventArgs e) => Close();
    private void Settings_SaveCompleted(object? sender, EventArgs e) { _closeResult = DialogResult.OK; Close(); }
    private void Settings_Shown(object? sender, EventArgs e)
    {
        // A restored size can still be propagating through the nested tabs during Shown.
        BeginInvoke(CompleteInitialLayout);
    }

    private void CompleteInitialLayout()
    {
        if (IsDisposed || _closing) return;
        try
        {
            if (_explicitTab is { } tab)
            {
                settingsPage.SelectAutomationTab(tab);
                if (!_backgroundRun) settingsPage.RememberSettingsTab();
            }
            PerformLayout();
            settingsPage.PerformLayout();
            ContentSize_Changed(this, EventArgs.Empty);
            Refresh();
        }
        finally
        {
            if (!_backgroundRun && !IsDisposed) Opacity = 1;
        }
    }
    private async void Settings_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_canClose) return;
        e.Cancel = true;
        DialogResult = DialogResult.None;
        if (_closing) return;
        _closing = true;
        try
        {
            if (_closeResult != DialogResult.OK && e.CloseReason == CloseReason.UserClosing && settingsPage.HasUnsavedChanges())
            {
                var decision = ConfirmUnsavedChanges?.Invoke() ?? XtraMessageBox.Show(this,
                    "Die Einstellungen enthalten ungespeicherte Änderungen. Möchten Sie die Änderungen speichern?\n\n"
                    + "Ja speichert die Änderungen. Nein verwirft sie. Abbrechen kehrt zu den Einstellungen zurück.",
                    "Ungespeicherte Einstellungen", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button3);
                if (decision == DialogResult.Yes)
                {
                    if (!await settingsPage.SaveForCloseAsync()) return;
                    _closeResult = DialogResult.OK;
                }
                else if (decision != DialogResult.No) return;
            }

            try { await StopAsync(); }
            catch (Exception) { settingsPage.ReportCloseFailure(); }
            _canClose = true;
            // A modal dialog ignores a nested Close while the original FormClosing is still running.
            if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(() => { DialogResult = _closeResult; Close(); }));
        }
        catch (Exception) { settingsPage.ReportCloseFailure(); }
        finally { _closing = false; }
    }
    private void DisposePage() { }
}
