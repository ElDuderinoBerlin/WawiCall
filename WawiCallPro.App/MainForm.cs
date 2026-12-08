using System.Reflection;
using DevExpress.XtraBars;
using DevExpress.XtraBars.Helpers;
using DevExpress.XtraBars.Ribbon;
using DevExpress.XtraEditors;
using DevExpress.XtraTab;
using DevExpress.XtraBars.Docking;
using DevExpress.XtraBars.Docking2010.Views;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Hosting;
using WawiCallPro.Utilities.Licensing;

namespace WawiCallPro.App;

public partial class MainForm : RibbonForm
{
    private readonly ApplicationDescriptor? _application;
    private readonly ApplicationConfigurationService? _configuration;
    private readonly AppWorkspace? _workspace;
    private readonly AppUiState? _state;
    private readonly WawiCallPro.Interfaces.Audio.IAudioDeviceCatalog? _audioDevices;
    private readonly WawiCallPro.Interfaces.Office.IMailViewSource? _mailSource;
    private readonly IPartySearchWorkspaceAccess? _partyWorkspaces;
    private readonly Dictionary<BaseDocument, IPluginViewHandle> _pluginPages = [];
    private readonly Dictionary<string, BaseDocument> _documents = [];
    private BaseDocument? _lastDocument;
    private PageOperation? _operation;
    private Task _selectionTask = Task.CompletedTask;
    private bool _backgroundRun;
    private bool _startupWithoutActivation;
    private bool _startupPlacementPrepared;
    private bool _removingDocument;
    private bool _openingAbout;
    private bool _loaded;
    private bool _closing;
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool RestartRequested { get; set; }

    public MainForm() { InitializeComponent(); UiButtonSizing.Attach(this); AppIconHelper.Apply(this); ConfigureIcons(); }
    public MainForm(ApplicationDescriptor application) : this() => _application = application ?? throw new ArgumentNullException(nameof(application));
    public MainForm(ApplicationDescriptor application, ApplicationConfigurationService configuration) : this(application) => _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    public MainForm(ApplicationDescriptor application, ApplicationConfigurationService configuration, AppWorkspace workspace, AppUiState state) : this(application, configuration)
    { _workspace = workspace; _state = state; }

    public MainForm(ApplicationDescriptor application, ApplicationConfigurationService configuration, AppWorkspace workspace, AppUiState state, ILogWindowService logs)
        : this(application, configuration, workspace, state) => logPanel.Bind(logs);

    public MainForm(ApplicationDescriptor application, ApplicationConfigurationService configuration, AppWorkspace workspace, AppUiState state,
        ILogWindowService logs, WawiCallPro.Interfaces.Audio.IAudioDeviceCatalog audioDevices)
        : this(application, configuration, workspace, state, logs) => _audioDevices = audioDevices ?? throw new ArgumentNullException(nameof(audioDevices));

    public MainForm(ApplicationDescriptor application, ApplicationConfigurationService configuration, AppWorkspace workspace, AppUiState state,
        ILogWindowService logs, WawiCallPro.Interfaces.Audio.IAudioDeviceCatalog audioDevices, WawiCallPro.Interfaces.Office.IMailViewSource mailSource)
        : this(application, configuration, workspace, state, logs, audioDevices) => _mailSource = mailSource ?? throw new ArgumentNullException(nameof(mailSource));

    public MainForm(ApplicationDescriptor application, ApplicationConfigurationService configuration, AppWorkspace workspace, AppUiState state,
        ILogWindowService logs, WawiCallPro.Interfaces.Audio.IAudioDeviceCatalog audioDevices, WawiCallPro.Interfaces.Office.IMailViewSource mailSource,
        IPartySearchWorkspaceAccess partyWorkspaces) : this(application, configuration, workspace, state, logs, audioDevices, mailSource)
        => _partyWorkspaces = partyWorkspaces;

    internal void PrepareForBackgroundRun()
    {
        _backgroundRun = true;
        ShowInTaskbar = false;
        Opacity = 0;
    }
    internal void ShowAfterStartup(bool preserveForeground)
    {
        _startupWithoutActivation = preserveForeground;
        try { Show(); }
        finally { _startupWithoutActivation = false; }
    }

    protected override bool ShowWithoutActivation => _backgroundRun || _startupWithoutActivation || base.ShowWithoutActivation;
    protected override void SetVisibleCore(bool value)
    {
        if (value && !_startupPlacementPrepared && _state is { } state)
        {
            _startupPlacementPrepared = true;
            var startMinimized = WindowState == FormWindowState.Minimized;
            // DPI restoration first moves the HWND to the working area's origin. Do that while it is hidden.
            state.Restore(this);
            if (startMinimized)
            {
                _lastWindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
                WindowState = FormWindowState.Minimized;
            }
        }
        base.SetVisibleCore(value);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            if (_backgroundRun) parameters.ExStyle |= 0x08000000;
            return parameters;
        }
    }

    private void MainForm_Load(object? sender, EventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        var app = _application ?? ApplicationDescriptor.FromAssembly(Assembly.GetExecutingAssembly());
        Text = FormatWindowCaption(app, null);
        if (_workspace?.Licenses is { } licenses) _ = LoadWindowCaptionAsync(app, licenses);
        if (_workspace?.Telephony?.Registration.State is null or WawiCallPro.Interfaces.Telephony.RegistrationState.Stopped)
            connectionLabel.Text = _configuration?.Current.IsSipConfigured == true
                ? "SIP-Konto konfiguriert. Telefonie noch nicht verbunden."
                : "Kein SIP-Konto konfiguriert.";
        statusItem.Caption = app.ProductLine + " · " + (_workspace?.Plugins.IsLoaded == true ? "Warenwirtschaftsplugin geladen" : "Kein Warenwirtschaftsplugin geladen");
        _operation = new PageOperation(this, connectionLabel);
        BindTelephony();
        UpdateBusinessActions();
        UpdateDatabaseActions();
        ConfigureAppearanceRibbon();
        windowsAppModeItem.Checked = WindowsFormsSettings.TrackWindowsAppMode == DevExpress.Utils.DefaultBoolean.True;
        windowsAccentItem.Checked = WindowsFormsSettings.TrackWindowsAccentColor == DevExpress.Utils.DefaultBoolean.True;
        windowsAccentItem.CheckedChanged += WindowsAccent_CheckedChanged;
        _state?.Restore(dockManager);
        var workspaceTab = _state?.ReadTab("MainWorkspace");
        if (_configuration?.Current.Options.User.ShowStartPage != false) Navigate("home");
        if (workspaceTab is "history" or "mail" or "help" || workspaceTab == "parties" && _workspace?.CanUseBusinessDirectory == true)
            Navigate(workspaceTab);
        _state?.RestoreRibbonTab(ribbon);
        ribbon.SelectedPageChanged += (_, _) =>
        {
            if (Visible && !_closing) _state?.SaveTab("MainRibbon", ribbon.SelectedPage?.Name);
        };
        _ = ReloadPluginShellAsync();
        _ = ReloadCompaniesAsync();
        ObservePhoneCacheActivity();
        AppendOutput("Anwendung gestartet.");
    }

    private void ConfigureAppearanceRibbon()
    {
        SkinHelper.InitTrackWindowsAppMode(windowsAppModeItem);
        SkinHelper.InitResetToOriginalPalette(originalPaletteItem);
        SkinHelper.InitTrackWindowsAccentColor(windowsAccentItem);
        SkinHelper.InitCustomAccentColor(ribbon.Manager, customAccentItem);
        SkinHelper.InitCustomAccentColor2(ribbon.Manager, customAccent2Item);
        windowsAppModeItem.Caption = "Windows-App-Modus verwenden";
        originalPaletteItem.Caption = "Originale Palette";
        windowsAccentItem.Caption = "Windows-Akzentfarbe";
        customAccentItem.Caption = "Benutzerdefinierte Farbe";
        customAccent2Item.Caption = "Benutzerdefinierte Farbe 2";
        windowsAppModeItem.Hint = "Hellen oder dunklen Windows-App-Modus übernehmen.";
        originalPaletteItem.Hint = "Die ursprünglichen Akzentfarben der Palette wiederherstellen.";
        windowsAccentItem.Hint = "Die Akzentfarbe aus den Windows-Einstellungen übernehmen.";
        customAccentItem.Hint = "Die erste Akzentfarbe auswählen.";
        customAccent2Item.Hint = "Die zweite Akzentfarbe für den Bézier-Skin auswählen.";
    }

    private void WindowsAccent_CheckedChanged(object? sender, ItemClickEventArgs e)
    {
        if (!windowsAccentItem.Checked) return;
        // DevExpress has already installed the current Windows color in the primary accent.
        WindowsFormsSettings.SetAccentColor2(Color.Empty);
    }

    private async Task LoadWindowCaptionAsync(ApplicationDescriptor app, IProductLicenseService licenses)
    {
        try
        {
            var license = await licenses.ValidateAsync(CancellationToken.None);
            if (!_closing && !IsDisposed) Text = FormatWindowCaption(app, license);
        }
        catch (Exception)
        {
            if (!_closing && !IsDisposed) AppendOutput("Die Lizenzangabe für den Fenstertitel konnte nicht gelesen werden.");
        }
    }

    internal static string FormatWindowCaption(ApplicationDescriptor app, ProductLicenseSnapshot? license)
    {
#if DEMO
        const string edition = "Demo";
#else
        var edition = (license is { Status: LicenseStatus.Valid } ? license.Type : null) switch
        {
            Quantarix.License.Core.Models.LicenseType.NFR => "NFR",
            Quantarix.License.Core.Models.LicenseType.Pro => "Professional",
            Quantarix.License.Core.Models.LicenseType.Premium => "Premium",
            _ => "Standard"
        };
#endif
        var productLine = app.ProductLine == "FinOffice" ? "Financial Office" : "Professional";
        var title = $"{app.Name} {edition} {ApplicationVersion.Display} - für Lexware {productLine}";
        if (license?.Trial is { } trial)
        {
            var days = trial.RemainingDays == 1 ? "Tag" : "Tage";
            title += $" (noch {trial.RemainingDays} {days}, bis {trial.EndUtc.LocalDateTime:dd.MM.yyyy HH:mm})";
        }
        return title;
    }

    internal void Navigate(string id)
    {
        if (_closing) return;
        if (id == "parties") { if (_selectionTask.IsCompleted) _selectionTask = OpenPartyWorkspaceAsync(); return; }
        if (id == "caller") { OpenCallerLookup(); return; }
        if (id is "settings" or "plugin") { OpenSettings(id == "plugin"); return; }
        if (id == "database") { ribbon.SelectedPage = databaseRibbon; return; }
        if (_documents.TryGetValue(id, out var existing)) { ActivateDocument(existing); return; }
        Control content;
        string caption;
        switch (id)
        {
            case "home":
                var dashboard = new HomeDashboard();
                dashboard.Bind(_workspace, _configuration, _application ?? ApplicationDescriptor.FromAssembly(typeof(MainForm).Assembly));
                dashboard.Navigate += Navigate;
                content = dashboard; caption = "Startseite"; break;
            case "history":
                var history = new HistoryPage(); if (_workspace is not null) history.Bind(_workspace, _state);
                history.CallbackRequested += PrepareHistoryCallback;
                history.ConversationRequested += History_ConversationRequested;
                content = history; caption = "Gesprächshistorie"; break;
            case "mail":
                var mail = new MailPage(); if (_mailSource is not null) mail.Bind(_mailSource, _state);
                if (_workspace?.Mail is not null) mail.ConfigureMailActions(_workspace.Mail, true);
                content = mail; caption = "E-Mails"; break;
            default:
                var start = new StartPage(); start.Navigate += Navigate;
                if (id == "help") start.SetContent("WawiCallPro verwenden",
                    "1. Im Ribbon-Tab Datenbank den Einrichtungsassistenten öffnen.\n2. Datenbankverbindung testen, einrichten und übernehmen; danach die Anwendung neu starten.\n3. SIP-Konto in den Einstellungen konfigurieren und anmelden.\n4. Die Mandanten für den Telefon-Cache unter Einstellungen auswählen.\n5. Gespeicherte Gespräche und Notizen finden Sie in der Gesprächshistorie.",
                    "Die Telefonie verwendet SIPSorcery und CSCore. Kunden- und Lieferantenansichten stellt das aktive Warenwirtschaftsplugin bereit.", false);
                else if (id == "about") start.SetContent("Über WawiCallPro",
                    "WawiCallPro " + ApplicationVersion.Display + "\nProduktlinie: " + (_application?.ProductLine ?? "Designer") + "\nTelefonie: SIPSorcery\nKommunikationsdatenbank: SQLite, PostgreSQL, SQL Server oder MySQL/MariaDB.",
                    "Kunden- und Lieferantenansichten stellt das jeweilige Warenwirtschaftsplugin bereit.", false);
                else start.SetContent("Willkommen bei WawiCallPro",
                    "Öffnen Sie die Arbeitsbereiche über die Navigation. Die individuellen Fach-Tabs stellt das aktive Warenwirtschaftsplugin bereit.", connectionLabel.Text, false);
                content = start; caption = id == "help" ? "Hilfe" : id == "about" ? "Über WawiCallPro" : "Startseite"; break;
        }
        content.Dock = DockStyle.Fill;
        var host = new Panel { Dock = DockStyle.Fill };
        host.Controls.Add(content);
        var document = tabbedView.AddDocument(host);
        document.Caption = caption;
        _documents.Add(id, document);
        ActivateDocument(document);
        AppendOutput(caption + " geöffnet.");
        if (content is HistoryPage historyPage) _ = historyPage.LoadAsync();
    }

    internal async Task OpenPartyAsync(PartyKey party, CancellationToken token = default)
    {
        if (_workspace is null || _closing) return;
        if (_workspace.Companies.Current.Company?.Key != party.Company) throw new InvalidOperationException("Der Geschäftspartner gehört nicht zum gewählten Mandanten.");
        using var operation = _workspace.Companies.BeginOperation(token);
        var plugin = await _workspace.GetPluginAsync(operation.CancellationToken);
        await ClosePluginPagesAsync();
        foreach (var descriptor in plugin.Views)
        {
            var handle = await _workspace.Views.OpenAsync(descriptor.Id, party, operation.CancellationToken);
            try
            {
                var published = await operation.PublishAsync(_workspace.Dispatcher, () =>
                {
                    handle.View.Dock = DockStyle.Fill;
                    var host = new Panel { Dock = DockStyle.Fill };
                    host.Controls.Add(handle.View);
                    var document = tabbedView.AddDocument(host);
                    document.Caption = descriptor.DisplayName;
                    _pluginPages.Add(document, handle);
                    ActivateDocument(document);
                });
                if (!published) await handle.DisposeAsync();
            }
            catch { await handle.DisposeAsync(); throw; }
        }
        if (plugin.Views.IsEmpty) connectionLabel.Text = "Das aktive Warenwirtschaftsplugin stellt noch keine Fachansichten bereit.";
    }

    private async Task ClosePluginPagesAsync(bool discardUnsavedChanges = false)
    {
        foreach (var page in _pluginPages.Keys.ToArray()) await CloseDocumentAsync(page, discardUnsavedChanges);
    }
    internal async Task PrepareToCloseAsync(Func<bool>? confirmDiscard = null)
    {
        var discardUnsavedChanges = HasUnsavedBusinessChanges;
        if (discardUnsavedChanges && confirmDiscard?.Invoke() != true)
            throw new UnsavedPluginChangesException();
        await EndActiveCallsAsync();
        _closing = true; tray.Visible = false;
        _incomingMainWindowAttention.Stop();
        if (_settingsDialog is { Visible: false } preparingSettings) await preparingSettings.StopAsync();
        await StopPluginShellAsync();
        var stopCompanies = StopCompanyRestoreAsync();
        var stopParties = StopPartyOpeningAsync();
        await Task.WhenAll(stopCompanies, stopParties);
        await StopMailOperationAsync();
        var stopNotes = _callPages.Values.Select(call => call.Page.Notes.StopAsync()).Concat(
            _documents.Values.Select(document => document.Control).OfType<Panel>()
                .SelectMany(host => host.Controls.OfType<HistoryPage>()).Select(history => history.StopAsync())).ToArray();
        var stopMail = _documents.Values.Select(document => document.Control).OfType<Panel>()
            .SelectMany(host => host.Controls.OfType<MailPage>()).Select(mail => mail.StopAsync()).ToArray();
        await Task.WhenAll(stopNotes.Concat(stopMail));
        if (_operation is not null) await _operation.StopAsync();
        foreach (var page in _documents.Values.ToArray()) await StopPageAsync(page.Control);
        foreach (var settings in OwnedForms.OfType<FrmSettings>()) await settings.StopAsync();
        foreach (var lookup in PhoneWindows<FrmCallerLookup>().ToArray()) await lookup.StopAsync();
        foreach (var dial in PhoneWindows<FrmDial>().ToArray()) await dial.StopAsync();
        foreach (var audio in OwnedForms.OfType<FrmAudioConvert>()) await audio.StopAsync();
        foreach (var audio in OwnedForms.OfType<FrmAudioMix>()) await audio.StopAsync();
        foreach (var announcements in OwnedForms.OfType<FrmAnnouncements>()) await announcements.StopAsync();
        foreach (var call in _callPages.Values.ToArray()) await call.Page.StopAsync();
        await PendingCallUpdates;
        foreach (var setup in OwnedForms.OfType<FrmDatabaseSetup>()) await setup.StopAsync();
        await ClosePluginPagesAsync(discardUnsavedChanges);
        if (!_backgroundRun) { _state?.Save(this); _state?.Save(dockManager); }
    }

    internal bool ConfirmDiscardBusinessChanges() => XtraMessageBox.Show(this,
        "In den Fachansichten gibt es ungespeicherte Änderungen. Änderungen verwerfen und WawiCallPro beenden?",
        "WawiCallPro beenden", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
        == DialogResult.Yes;
    private static Task StopPageAsync(Control? control) => (control is Panel { Controls.Count: > 0 } host ? host.Controls[0] : control) switch
    {
        HistoryPage page => page.StopAsync(), CallDetailsPage page => page.StopAsync(), MailPage page => page.StopAsync(), _ => Task.CompletedTask
    };
    private async void ClosePage_Click(object sender, ItemClickEventArgs e)
    {
        if (tabbedView.ActiveDocument is not { } page) return;
        try { await CloseDocumentAsync(page); }
        catch (OperationCanceledException) { }
        catch (Exception exception) { connectionLabel.Text = PageOperation.Describe(exception); }
    }
    private async Task CloseDocumentAsync(BaseDocument page, bool discardUnsavedChanges = false)
    {
        if (!discardUnsavedChanges && _pluginPages.TryGetValue(page, out var guarded) && guarded.HasUnsavedChanges)
            throw new UnsavedPluginChangesException();
        foreach (var call in _callPages.Where(pair => ReferenceEquals(pair.Value.Document, page)).ToArray())
        {
            EnsureCallsAreIdle(call.Key);
            if (call.Value.Page.HasUnsavedChanges) throw new UnsavedPluginChangesException();
            await call.Value.Page.Notes.StopAsync();
            foreach (var lookup in PhoneWindows<FrmCallerLookup>().Where(form => form.CallId == call.Key).ToArray()) { await lookup.StopAsync(); lookup.Close(); }
            _callPages.Remove(call.Key);
            StopMainWindowAttention(call.Key);
        }
        await StopPageAsync(page.Control);
        if (_pluginPages.Remove(page, out var handle)) await handle.DisposeAsync();
        foreach (var key in _automationParties.Where(pair => ReferenceEquals(pair.Value, page)).Select(pair => pair.Key).ToArray()) _automationParties.Remove(key);
        foreach (var key in _documents.Where(pair => ReferenceEquals(pair.Value, page)).Select(pair => pair.Key).ToArray())
        {
            _documents.Remove(key);
            if (!_closing && _state?.ReadTab("MainWorkspace") == key) _state.SaveTab("MainWorkspace", "");
        }
        var control = page.Control;
        if (ReferenceEquals(_lastDocument, page)) _lastDocument = null;
        _removingDocument = true;
        try { tabbedView.Controller.Close(page); }
        finally { _removingDocument = false; }
        control?.Dispose();
    }
    private async void Document_Closing(object sender, DocumentCancelEventArgs e)
    {
        if (_removingDocument) return;
        e.Cancel = true;
        try { await CloseDocumentAsync(e.Document); }
        catch (OperationCanceledException) { }
        catch (Exception exception) { connectionLabel.Text = PageOperation.Describe(exception); }
    }
    private void MainForm_SizeChanged(object? sender, EventArgs e)
    {
        if (!_inTray && WindowState != FormWindowState.Minimized) _lastWindowState = WindowState;
        ribbon.Minimized = DpiLayoutMetrics.MinimizeRibbon(ClientSize.Height, Font.Size, DeviceDpi);
    }
    private void MainForm_DpiChanged(object? sender, DpiChangedEventArgs e) => MainForm_SizeChanged(sender, e);
    private void ConnectionStatus_Changed(object? sender, EventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(connectionLabel.Text)) AppendOutput(connectionLabel.Text);
    }

    private void AppendOutput(string message) => logPanel.Append(message);
    private void Home_Click(object sender, ItemClickEventArgs e) => Navigate("home");
    private void History_Click(object sender, ItemClickEventArgs e) => Navigate("history");
    private void Mail_Click(object sender, ItemClickEventArgs e) => Navigate("mail");
    private void Caller_Click(object sender, ItemClickEventArgs e) => Navigate("caller");
    internal FrmCallerLookup CreateCallerDialog() => _workspace is null ? new FrmCallerLookup() : new FrmCallerLookup(_workspace, _state);
    private void OpenCallerLookup()
    {
        if (_workspace?.CanUseBusinessDirectory != true) { UpdateBusinessActions(); return; }
        if (PhoneWindows<FrmCallerLookup>().FirstOrDefault(form => form.CallId is null) is { } existing)
        {
            if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
            existing.Show(); if (!_backgroundRun) existing.Activate(); return;
        }
        using var waiting = new UiWaitCursor(this);
        var form = CreateCallerDialog();
        if (_backgroundRun) form.PrepareForBackgroundRun();
        TrackPhoneWindow(form);
        form.Show();
    }
    private void Settings_Click(object sender, ItemClickEventArgs e) => OpenSettings();
    private void Help_Click(object sender, ItemClickEventArgs e) => ToggleHelp();
    private async void About_Click(object sender, ItemClickEventArgs e)
    {
        if (_closing || FindModalWindow() is not null || _openingAbout) return;
        _openingAbout = true;
        try
        {
            using var dialog = new FrmUeber();
            if (_backgroundRun) dialog.PrepareForBackgroundRun();
            _state?.AttachWindow(dialog, "FrmUeber");
            if (_workspace?.Licenses is { } licenses)
            {
                using var waiting = new UiWaitCursor(this);
                await dialog.LoadLicenseAsync(licenses, CancellationToken.None);
            }
            if (!_closing && !IsDisposed && FindModalWindow() is null) dialog.ShowDialog(this);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!_closing && !IsDisposed) AppendOutput("Der Über-Dialog konnte nicht geöffnet werden.");
        }
        finally { _openingAbout = false; }
    }
    private void ToggleHelp()
    {
        if (helpDock.Visibility == DockVisibility.Visible) helpDock.Hide();
        else helpDock.Show();
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Shift | Keys.L) && !_closing)
        {
            if (FindModalWindow() is null && (msg.LParam.ToInt64() & 0x40000000) == 0)
            {
                if (outputDock.Visibility == DockVisibility.Visible) outputDock.Hide();
                else outputDock.Show();
            }
            return true;
        }
        if (keyData != Keys.F1) return base.ProcessCmdKey(ref msg, keyData);
        if (!_closing && FindModalWindow() is null && (msg.LParam.ToInt64() & 0x40000000) == 0)
            ToggleHelp();
        return true;
    }
    private void HomeNavigation_Click(object? sender, EventArgs e) => Navigate("home");
    private void HistoryNavigation_Click(object? sender, EventArgs e) => Navigate("history");
    private void MailNavigation_Click(object? sender, EventArgs e) => Navigate("mail");
    private void SettingsNavigation_Click(object? sender, EventArgs e) => OpenSettings();
    private void HelpNavigation_Click(object? sender, EventArgs e) => helpDock.Show();
    internal FrmSettings CreateSettingsDialog(bool plugins = false)
    {
        var settings = _workspace is null ? new FrmSettings() : new FrmSettings(_workspace, PreparePluginSwitchAsync, () => ReloadPluginShellAsync(selectRibbon: true));
        if (_backgroundRun) settings.PrepareForBackgroundRun();
        settings.ConfigureLayoutPersistence(_state);
        settings.FormClosed += MailSettingsClosed;
        settings.FormClosed += CompanySettings_Closed;
        settings.FormClosed += (_, _) =>
        {
            foreach (var call in _callPages.Values)
            {
                call.Page.RefreshTagVisibility();
                call.Page.RefreshTopArticlesVisibility();
            }
        };
        settings.CallTabTitleSaved += (_, _) => RefreshCallTabTitles();
        if (_audioDevices is not null) settings.ConfigureAudioDevices(_audioDevices);
        settings.ConfigureAnnouncementSpeech(ResolveCloudAnnouncementSpeech);
        if (plugins) settings.SelectPluginsTab();
        return settings;
    }
    private async Task PreparePluginSwitchAsync()
    {
        EnsureViewsCanClose();
        await EndActiveCallsAsync();
        var resetCompanies = StopCompanyRestoreAsync();
        var stopParties = StopPartyOpeningAsync();
        await Task.WhenAll(resetCompanies, stopParties);
        foreach (var dial in PhoneWindows<FrmDial>().ToArray()) { await dial.StopAsync(); dial.Close(); }
        foreach (var host in _documents.Values.Select(document => document.Control).OfType<Panel>())
            foreach (var history in host.Controls.OfType<HistoryPage>())
                history.SavePendingNotes();
        foreach (var call in _callPages.Values.ToArray())
        {
            if (call.Document is { } document) await CloseDocumentAsync(document);
            else
            {
                var lookups = PhoneWindows<FrmCallerLookup>().Where(form => form.CallId == call.Page.Call.Id).ToArray();
                foreach (var lookup in lookups) await lookup.StopAsync();
                await ReleaseUnassignedCallAsync(call.Page.Call.Id);
                foreach (var lookup in lookups) lookup.Close();
            }
        }
        if (_workspace is not null) await _workspace.Companies.SelectAsync(null);
        await ClosePluginPagesAsync();
        await StopPluginShellAsync();
    }
    private FrmSettings? _settingsDialog;

    private void OpenSettings(bool plugins = false, string? selectedTab = null) =>
        _ = ShowSettingsAsync(selectedTab ?? (plugins ? "plugin" : "settings"));

    internal async Task<bool> ShowSettingsAsync(string selectedTab, Action? shown = null, CancellationToken token = default)
    {
        if (_closing || IsDisposed || _settingsDialog is not null || FindModalWindow() is not null) return false;
        try
        {
            using var waiting = new UiWaitCursor(this);
            using var settings = CreateSettingsDialog();
            _settingsDialog = settings;
            try
            {
                settings.SelectAutomationTab(selectedTab);
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                if (!await settings.PrepareAsync(token) || _closing || IsDisposed || !Visible || FindModalWindow() is not null)
                    return false;
                if (shown is not null) settings.Shown += (_, _) => shown();
                waiting.Dispose();
                settings.ShowDialog(this);
            }
            finally
            {
                try { await settings.StopAsync(); }
                finally { _settingsDialog = null; }
            }
            if (_closing || IsDisposed) return true;
            if (settings.RestartRequested) { RestartRequested = true; Close(); return true; }
            foreach (var document in _documents.Values)
                if (document.Control is Panel { Controls.Count: > 0 } host && host.Controls[0] is HomeDashboard dashboard)
                    dashboard.RefreshStatus();
            UpdateDatabaseActions();
            statusItem.Caption = (_application?.ProductLine ?? _workspace?.Application.ProductLine ?? "") + " · "
                + (_workspace?.Plugins.IsLoaded == true ? "Warenwirtschaftsplugin geladen" : "Kein Warenwirtschaftsplugin geladen");
            UpdateBusinessActions();
            if (selectedTab == "settings-mail") await UpdateMailActionsAsync();
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception)
        {
            if (!_closing && !IsDisposed)
                AppendOutput("Der Einstellungsdialog konnte nicht geöffnet oder abgeschlossen werden.");
            return false;
        }
    }
    private void UpdateBusinessActions()
    {
        callerItem.Enabled = _workspace?.CanUseBusinessDirectory == true;
        dialItem.Enabled = callerItem.Enabled || _workspace?.Telephony?.GetCalls()
            .Any(call => call.State == WawiCallPro.Interfaces.Telephony.CallState.Connected) == true;
        partiesItem.Enabled = partiesNav.Enabled = _workspace?.CanUseBusinessDirectory == true;
    }
    private void ShowNavigation_Click(object sender, ItemClickEventArgs e) => navigationDock.Show();
    private void ShowOutput_Click(object sender, ItemClickEventArgs e) => outputDock.Show();
    private void Exit_Click(object sender, ItemClickEventArgs e) => Close();
    private void Tray_Click(object sender, ItemClickEventArgs e)
    {
        MoveToTray();
    }
    private void Tray_DoubleClick(object? sender, EventArgs e) => RestoreFromTray();
    private void Font_Click(object sender, ItemClickEventArgs e) => OpenSettings(selectedTab: "settings-appearance");
    private void Reset_Click(object sender, ItemClickEventArgs e)
    {
        _state?.Reset(); WindowState = FormWindowState.Normal; ClientSize = new Size(1240, 780);
        navigationDock.DockTo(DockingStyle.Left);
        outputDock.DockTo(DockingStyle.Bottom);
        navigationDock.Show(); outputDock.Show(); helpDock.Hide();
        connectionLabel.Text = "Gespeichertes Fenster- und Spaltenlayout zurückgesetzt.";
    }
    private void ConfigureIcons()
    {
        foreach (var (item, file) in new[] { (navigateBackItem,"NavigateBack"), (navigateForwardItem,"NavigateForward"), (homeItem,"Home"), (historyItem,"History"), (mailItem,"Mail"), (partiesItem,"Caller"), (callerItem,"Caller"), (dialItem,"Dial"), (closeItem,"Close"), (trayItem,"Tray"), (exitItem,"Close"), (databaseStatusItem,"DatabaseCheck"), (databaseSetupItem,"Database"), (databaseBackupItem,"Export"), (databaseRestoreItem,"Import"), (settingsItem,"Settings"), (resetItem,"Reset"), (fontItem,"Font"), (helpItem,"Help"), (aboutItem,"About"), (navigationItem,"Home"), (outputItem,"History"), (trayShowItem,"Tray"), (trayHistoryItem,"History"), (traySettingsItem,"Settings"), (trayExitItem,"Close") })
        {
            item.ImageOptions.SvgImage = RibbonIconHelper.Load(file);
        }
        mailRefreshItem.ImageOptions.SvgImage = RibbonIconHelper.Load("Refresh");
        mailSettingsItem.ImageOptions.SvgImage = RibbonIconHelper.Load("Settings");
        mailCacheRebuildItem.ImageOptions.SvgImage = RibbonIconHelper.Load("MailCacheRebuild");
        mailCacheCancelItem.ImageOptions.SvgImage = RibbonIconHelper.Load("Close");
        audioConvertItem.ImageOptions.SvgImage = RibbonIconHelper.Load("AudioConvert");
        audioMixItem.ImageOptions.SvgImage = RibbonIconHelper.Load("AudioMix");
        announcementsItem.ImageOptions.SvgImage = RibbonIconHelper.Load("Announcements");
        recordingInventoryItem.ImageOptions.SvgImage = RibbonIconHelper.Load("DatabaseCheck");
        sipConnectItem.ImageOptions.SvgImage = RibbonIconHelper.Load("SipConnect");
    }
    private void DisposePage()
    {
        UnbindPhoneCacheActivity(); DisposeCompanyRestore(); DisposePluginShell(); DisposeMailOperation(); DisposePartyOpening();
        UnbindTelephony(); DisposePhoneWindows();
        foreach (var call in _callPages.Values.Where(call => call.Document is null)) call.Page.Dispose();
        tray.Visible = false; tray.Dispose(); _operation?.Dispose();
    }
    internal Control? GetActiveDocumentView() => (tabbedView.ActiveDocument ?? _lastDocument)?.Control is Panel { Controls.Count: > 0 } host ? host.Controls[0] : null;
    private void ActivateDocument(BaseDocument document)
    {
        if (IsWorkspaceDocument(document)) _viewHistory.Record(document);
        tabbedView.Controller.Activate(document);
        if (_backgroundRun && document is DevExpress.XtraBars.Docking2010.Views.Tabbed.Document tab)
            foreach (DevExpress.XtraBars.Docking2010.Views.Tabbed.DocumentGroup group in tabbedView.DocumentGroups)
                if (group.Items.Contains(tab)) group.SetSelected(tab);
        _lastDocument = document;
        SaveWorkspaceTab(document);
        if (GetActiveDocumentView() is MailPage) ribbon.SelectedPage = mailRibbon;
        else if (ribbon.SelectedPage == mailRibbon) ribbon.SelectedPage = startRibbon;
        UpdateViewNavigation();
    }
}
