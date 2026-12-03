using DevExpress.XtraEditors;
using WawiCallPro.Plugin.Windows;
using WawiCallPro.App.Hosting;
using WawiCallPro.Database;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Persistence;

namespace WawiCallPro.App.Views;

/// <summary>Three-step setup adopted from LxTranslate. A candidate database never replaces live repositories.</summary>
public partial class FrmDatabaseSetup : XtraForm
{
    private const string ConnectionInstructions = "Verbindung eingeben und testen. „Einrichten“ legt das Schema an oder aktualisiert es.";
    private readonly IDatabaseSetupService? _service;
    private readonly CancellationTokenSource _lifetime = new();
    private ConfigurationSnapshot? _snapshot;
    private DatabaseSetupDraft? _preparedDraft;
    private Task _task = Task.CompletedTask;
    private int _step;
    private bool _busy;
    private bool _ready;
    private bool _canClose;
    private bool _closing;
    private bool _backgroundRun;
    private bool _resourcesDisposed;

    public FrmDatabaseSetup()
    {
        InitializeComponent();
        UiButtonSizing.Attach(this);
        AppIconHelper.Apply(this);
        Load += Setup_Load;
        FormClosing += Setup_FormClosing;
        _ucStep2.ConnectionChanged += Connection_Changed;
        FontChanged += Appearance_Changed;
        LookAndFeel.StyleChanged += Appearance_Changed;
        UpdateActions();
    }
    public FrmDatabaseSetup(IDatabaseSetupService service, AppUiState? state) : this()
    {
        _service = service;
        state?.AttachWindow(this, "FrmDatabaseSetup");
    }
    internal void PrepareForBackgroundRun() { _backgroundRun = true; Opacity = 0; ShowInTaskbar = false; }
    protected override bool ShowWithoutActivation => _backgroundRun || base.ShowWithoutActivation;
    protected override CreateParams CreateParams
    {
        get { var value = base.CreateParams; if (_backgroundRun) value.ExStyle |= 0x08000000; return value; }
    }
    internal Task CurrentOperation => _task;
    internal bool AppliedToActiveDatabase { get; private set; }
    internal async Task StopAsync()
    {
        if (!_resourcesDisposed) await _lifetime.CancelAsync();
        await _task;
    }
    private async void Setup_Load(object? sender, EventArgs e)
    {
        if (_service is null) return;
        await RunAsync(async token =>
        {
            _snapshot = await _service.LoadAsync(token);
            var draft = _service.ReadDraft(_snapshot);
            _ucStep1.SelectedDbType = draft.Type;
            _ucStep2.LoadDraft(draft);
            setupMessage.Text = "Datenbanktyp auswählen. Bestehende Daten bleiben erhalten; Änderungen erfolgen erst mit „Einrichten“.";
        });
    }
    private Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (_busy || _closing || _lifetime.IsCancellationRequested) return Task.CompletedTask;
        _busy = true;
        UpdateActions();
        return _task = ExecuteAsync(action);
    }
    private async Task ExecuteAsync(Func<CancellationToken, Task> action)
    {
        using var waiting = new UiWaitCursor(this);
        try { await action(_lifetime.Token); }
        catch (OperationCanceledException) { if (!IsDisposed) setupMessage.Text = "Vorgang abgebrochen. Bereits abgeschlossene Schemaänderungen bleiben erhalten."; }
        catch (Exception exception)
        {
            if (IsDisposed) return;
            var message = exception is ConfigurationException ? "Die Konfiguration konnte nicht übernommen werden. Bitte den Assistenten schließen und mit aktuellen Einstellungen erneut öffnen."
                : exception is DatabaseOperationException ? "Die Datenbank konnte nicht eingerichtet werden. Ziel, Zugriffsrechte und Schema prüfen. Fremde oder neuere Datenbanken werden nicht übernommen."
                : "Der Vorgang ist fehlgeschlagen. Verbindung, Dateipfad und Zugriffsrechte prüfen.";
            setupMessage.Text = message;
            if (_step == 2) _ucStep3.ShowResult(false, message);
        }
        finally { _busy = false; if (!IsDisposed) UpdateActions(); }
    }
    private void UpdateActions()
    {
        navFrame.Enabled = !_busy;
        btnBack.Visible = _step > 0;
        btnBack.Enabled = !_busy && !_ready;
        btnNext.Visible = _step < 2;
        btnNext.Enabled = !_busy && _snapshot is not null;
        btnNext.Text = _step == 1 ? "Einrichten" : "Weiter >";
        btnTestConnection.Visible = _step == 1;
        btnTestConnection.Enabled = !_busy;
        btnFinish.Visible = _step == 2;
        btnFinish.Enabled = !_busy && _ready;
        UiButtonSizing.Apply(btnBack, btnNext, btnFinish, btnTestConnection, btnCancel);
    }
    private void Appearance_Changed(object? sender, EventArgs e) { if (!IsDisposed) UpdateActions(); }
    private void DisposeRuntime()
    {
        if (_resourcesDisposed) return;
        _resourcesDisposed = true;
        LookAndFeel.StyleChanged -= Appearance_Changed;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
    private void SelectStep(int step)
    {
        testStatus.Visible = false;
        _step = step;
        navFrame.SelectedPage = step switch { 0 => pgDbType, 1 => pgConnection, _ => pgMigration };
        UpdateActions();
    }
    private async void BtnNext_Click(object? sender, EventArgs e)
    {
        if (_busy || _service is null || _snapshot is null) return;
        if (_step == 0)
        {
            _ucStep2.SelectProvider(_ucStep1.SelectedDbType);
            setupMessage.Text = ConnectionInstructions;
            SelectStep(1);
            return;
        }
        if (!_ucStep2.ValidateInputs()) { setupMessage.Text = "Bitte die Verbindungsparameter vervollständigen."; return; }
        var draft = _ucStep2.ReadDraft();
        await RunAsync(async token =>
        {
            DatabaseMigrationStatus status;
            using (LoadingIndicator.Show(_ucStep2))
                status = await _service.InspectAsync(draft, token);
            var approveEmpty = false;
            if (status.State == DatabaseSchemaState.EmptyDatabase)
            {
                approveEmpty = XtraMessageBox.Show(this, "Die vorhandene leere Datenbank ausdrücklich für WawiCallPro freigeben und das Schema anlegen?",
                    "Leere Datenbank übernehmen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                if (!approveEmpty) return;
            }
            SelectStep(2);
            _ucStep3.ShowProgress();
            var progress = new Progress<DatabaseMigrationProgress>(value =>
            {
                if (!IsDisposed && _busy && !_ready) _ucStep3.ShowProgress(value);
            });
            status = await _service.InitializeAsync(draft, approveEmpty, progress, token);
            _ready = status.State == DatabaseSchemaState.Current;
            if (_ready) _preparedDraft = draft;
            setupMessage.Text = _ready ? "Einrichtung abgeschlossen. Mit „Übernehmen“ speichern." : "Die Datenbank ist noch nicht betriebsbereit.";
            var result = !_ready ? "Verbindung und Schema prüfen. Über „Zurück“ können Sie die Eingaben korrigieren."
                : _service.UsesActiveDatabase(draft) ? "Das Schema ist aktuell. Die verwendete Datenbank ist sofort wieder einsatzbereit."
                : "Das Schema ist aktuell. „Übernehmen“ speichert das neue Datenbankziel. WawiCallPro neu starten, um zu diesem Ziel zu wechseln.";
            _ucStep3.ShowResult(_ready, result);
        });
    }
    private async void BtnTestConnection_Click(object? sender, EventArgs e)
    {
        if (_service is null || _busy) return;
        setupMessage.Text = ConnectionInstructions;
        if (!_ucStep2.ValidateInputs())
        {
            ShowTestStatus("Verbindungstest: Bitte die Verbindungsparameter prüfen.");
            return;
        }
        var draft = _ucStep2.ReadDraft();
        ShowTestStatus("Verbindung wird geprüft …");
        await RunAsync(async token =>
        {
            using var loading = LoadingIndicator.Show(_ucStep2);
            try
            {
                var result = await _service.TestAsync(draft, token);
                if (!_closing)
                    ShowTestStatus((result.Success ? "Test erfolgreich: " : "Test fehlgeschlagen: ") + result.Message);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                if (!_closing) ShowTestStatus("Verbindungstest abgebrochen.");
            }
            catch (Exception)
            {
                if (!_closing) ShowTestStatus("Verbindungstest fehlgeschlagen. Server, Port, Zugangsdaten und Verschlüsselung prüfen.");
            }
        });
    }

    private void Connection_Changed(object? sender, EventArgs e) => testStatus.Visible = false;

    private void ShowTestStatus(string message)
    {
        if (IsDisposed) return;
        testStatus.Text = message;
        testStatus.Visible = true;
    }
    private void BtnBack_Click(object? sender, EventArgs e) { if (!_busy && !_ready) SelectStep(Math.Max(0, _step - 1)); }
    private async void BtnFinish_Click(object? sender, EventArgs e)
    {
        if (!_ready || _service is null || _preparedDraft is null || _snapshot is null) return;
        await RunAsync(async token =>
        {
            using (LoadingIndicator.Show(_ucStep3))
                await _service.SaveAsync(_preparedDraft, _snapshot, token);
            AppliedToActiveDatabase = _service.UsesActiveDatabase(_preparedDraft);
            _canClose = true;
            DialogResult = DialogResult.OK;
            Close();
        });
    }
    private void BtnCancel_Click(object? sender, EventArgs e) => Close();
    private async void Setup_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_canClose) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        try
        {
            await StopAsync(); _canClose = true;
            if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Close));
        }
        finally { _closing = false; }
    }
}
