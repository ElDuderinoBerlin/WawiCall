using System.Collections.Immutable;
using System.IO;
using System.Reflection;
using System.Text.Json;
using DevExpress.XtraBars.Docking;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraTab;
using Microsoft.Extensions.Logging;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Diagnostics;

/// <summary>Runs shortcut handlers on the app's STA with an isolated profile and simulated telephony.</summary>
internal sealed class HotkeyAudit(string directory, Func<MainForm> createForm, AppWorkspace workspace, ICallJournal journal)
{
    private const string TestNumber = "+493023125000";
    private static readonly Company TestCompany = new(new(LexwareProductLine.Pro, "audit", "1"), "Tastenkürzel-Test");
    private static readonly JsonSerializerOptions ReportFormat = new() { WriteIndented = true };
    private readonly List<AuditCase> _cases = [];

    internal async Task<bool> RunAsync(CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        await RunCaseAsync("Globale Kürzel", CheckGlobalAsync, token);
        await RunCaseAsync("Telefonie und Notizen", CheckTelephonyAsync, token);
        await RunCaseAsync("Historie und Logfenster", CheckHistoryAsync, token);
        await RunCaseAsync("Weitere Gesprächsaktionen", CheckCallActionsAsync, token);
        var passed = _cases.All(test => test.Passed);
        var report = new
        {
            CompletedAtUtc = DateTimeOffset.UtcNow,
            Executable = Environment.ProcessPath,
            Build = typeof(MainForm).Assembly.GetName().Version?.ToString(),
            Mode = "Hintergrundtest mit WinForms, simulierter Hotkey-Registrierung und simulierter Telefonie",
            ManualCoverage = "Windows-Zustellung der Hotkeys, Vordergrundwechsel zwischen Programmen, physische Tastatureingaben und SIP",
            Passed = passed,
            Cases = _cases
        };
        await File.WriteAllTextAsync(Path.Combine(directory, "hotkey-audit.json"), JsonSerializer.Serialize(report, ReportFormat), token);
        return passed;
    }

    private async Task RunCaseAsync(string name, Func<AuditCase, CancellationToken, Task> execute, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var test = new AuditCase(name);
        _cases.Add(test);
        try { await execute(test, token); }
        catch (Exception exception) when (exception is not OperationCanceledException || !token.IsCancellationRequested)
        {
            test.Error = exception.ToString();
        }
    }

    private async Task CheckGlobalAsync(AuditCase test, CancellationToken token)
    {
        const string binding = "F6";
        var snapshot = await workspace.Settings.LoadAsync(token);
        var preferences = snapshot.Options.User with { ShowWindowHotkey = binding };
        await workspace.Settings.SaveAsync(snapshot.Options with { User = preferences }, snapshot, token);
        var reloaded = (await workspace.Settings.LoadAsync(token)).Options.User;
        test.Check("Belegung aus dem Testprofil neu laden", binding, reloaded.ShowWindowHotkey);

        using var form = OpenMainForm();
        try
        {
            var backend = new AuditHotkeyBackend();
            var log = new LogWindowService();
            using var logFactory = LoggerFactory.Create(builder => builder.AddProvider(new UiLogProvider(log)));
            var factory = new AppHotkeyFactory(backend, new(false), logFactory.CreateLogger<AppHotkeyFactory>());
            using var session = factory.Create(form.Handle, reloaded,
                action => form.ExecuteHotkey(action, IntPtr.Zero));
            var id = backend.RegisteredId;
            using var collision = factory.Create(form.Handle, reloaded, _ => throw new InvalidOperationException("Doppelbelegung wurde ausgelöst."));
            test.Check("Doppelbelegung protokolliert", true, log.Drain().Any(entry => entry.Level == LogLevel.Warning));
            form.WindowState = FormWindowState.Minimized;
            GlobalHotkeySettings.TryGetRegistration(binding, out var key, out var modifiers);
            var message = new IntPtr((key << 16) | modifiers);
            test.Check("Globale Nachricht zuordnen", true, session.TryDispatch(new(id), message));
            test.Check("Minimiertes Hauptfenster wiederherstellen", FormWindowState.Normal, form.WindowState);
            form.WindowState = FormWindowState.Maximized;
            form.ExecuteHotkey(AppHotkeyAction.ShowWindow, form.Handle);
            test.Check("Aktives Hauptfenster in die Taskleiste minimieren", FormWindowState.Minimized, form.WindowState);
            test.Check("Hauptfenster behält seinen Taskleisteneintrag", true, form.Visible);
            session.TryDispatch(new(id), message);
            test.Check("Maximiertes Hauptfenster wiederherstellen", FormWindowState.Maximized, form.WindowState);

            var taskbarSettings = await workspace.Settings.LoadAsync(token);
            await workspace.Settings.SaveAsync(taskbarSettings.Options with
            {
                User = preferences with { ShowWindowHotkeyMinimizesToTray = true }
            }, taskbarSettings, token);
            form.ExecuteHotkey(AppHotkeyAction.ShowWindow, form.Handle);
            test.Check("Infobereich nach Wahl der Option", false, form.Visible);
            session.TryDispatch(new(id), message);
            test.Check("Ausgeblendetes Hauptfenster wiederherstellen", true, form.Visible);

            var saved = await workspace.Settings.LoadAsync(token);
            await workspace.Settings.SaveAsync(saved.Options with { User = preferences with { ShowWindowHotkey = null } }, saved, token);
            var cleared = (await workspace.Settings.LoadAsync(token)).Options.User;
            session.Dispose();
            using var disabled = factory.Create(form.Handle, cleared, _ => throw new InvalidOperationException("Deaktiviertes Kürzel wurde ausgelöst."));
            test.Check("Deaktivierte Belegung nach Neuladen", null, cleared.ShowWindowHotkey);
            test.Check("Deaktiviertes Kürzel und alte Nachricht ignorieren", true,
                backend.RegisteredId == 0 && !disabled.TryDispatch(new(id), message));
        }
        finally { await form.PrepareToCloseAsync(); }
    }

    private async Task CheckTelephonyAsync(AuditCase test, CancellationToken token)
    {
        var phone = new AuditPhone(NewCall());
        using var dialog = CreateCaller(phone);
        using var notes = workspace.CallNotes.Create(phone.Call.Id);
        dialog.BindNotes(notes);
        dialog.Show();
        try
        {
            SendShortcut(dialog, Keys.Alt | Keys.H);
            test.Check("Halten während des Klingelns blockiert", 0, phone.Commands.Count);
            SendShortcut(dialog, Keys.Alt | Keys.A);
            test.Check("Klingelnden Anruf annehmen", "Answer", phone.Commands.LastOrDefault());
            SendShortcut(dialog, Keys.Alt | Keys.N);
            test.Check("Notiz-Tab geöffnet", Field<XtraTabPage>(dialog.Page, "notesTab"),
                Field<XtraTabControl>(dialog.Page, "tabs").SelectedTabPage);
            test.Check("Cursor im Notizfeld", true, dialog.Page.IsEditingText);
            UpdateCall(dialog, phone, CallState.Connected);
            SendShortcut(dialog, Keys.Alt | Keys.H);
            test.Check("Verbundenes Gespräch halten", "Hold", phone.Commands.LastOrDefault());
            UpdateCall(dialog, phone, CallState.Held);
            SendShortcut(dialog, Keys.Alt | Keys.H);
            test.Check("Gehaltenes Gespräch fortsetzen", "Resume", phone.Commands.LastOrDefault());
        }
        finally { await dialog.StopAsync(); }

        var dialing = new AuditPhone(NewCall() with { State = CallState.Ended });
        using var dial = new FrmDial(dialing, dialing, TestCompany.Key);
        dial.PrepareForBackgroundRun();
        dial.SetAutomationNumber(TestNumber);
        dial.Show();
        await dial.ReloadAsync();
        Field<TextEdit>(dial, "destinationEdit").Focus();
        SendShortcut(dial, Keys.Enter, repeat: true);
        test.Check("Wiederholtes Enter wählt nicht", false, dialing.Commands.Contains("Dial"));
        SendShortcut(dial, Keys.Enter);
        test.Check("Enter im Rufnummernfeld wählt Testnummer", TestNumber, dialing.Destination);

        using var form = OpenMainForm();
        try
        {
            using var modal = new FrmCallerLookup();
            modal.PrepareForBackgroundRun();
            modal.Shown += (_, _) =>
            {
                try
                {
                    var previous = form.GetActiveDocumentView();
                    form.ExecuteHotkey(AppHotkeyAction.OpenHistory, IntPtr.Zero);
                    test.Check("Modaler Dialog behält Vorrang", true, ReferenceEquals(modal, form.RestoreFromTray()));
                    test.Check("Globales Kürzel wechselt hinter Dialog keine Ansicht", true, ReferenceEquals(previous, form.GetActiveDocumentView()));
                }
                catch (Exception exception) { test.Error = exception.ToString(); }
                finally { modal.DialogResult = DialogResult.Cancel; }
            };
            modal.ShowDialog(form);

            var microphone = new AuditPhone(NewCall());
            await form.ObserveCallAsync(microphone.Call);
            form.ExecuteHotkey(AppHotkeyAction.OpenCallerLookup, IntPtr.Zero);
            var lookup = form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == microphone.Call.Id);
            var controls = Field<CallControlPanel>(lookup, "callControls");
            controls.Bind(microphone, microphone.Call);
            form.ExecuteHotkey(AppHotkeyAction.ToggleMicrophoneMute, IntPtr.Zero);
            test.Check("Globales Stummschalten während des Klingelns blockiert", false, microphone.Audio.MicrophoneMuted);
            microphone.Call = microphone.Call with { State = CallState.Connected, Revision = microphone.Call.Revision + 1 };
            await form.ObserveCallAsync(microphone.Call);
            form.ExecuteHotkey(AppHotkeyAction.ToggleMicrophoneMute, IntPtr.Zero);
            test.Check("Globales Stummschalten im Audiomodell", true, microphone.Audio.MicrophoneMuted);
            test.Check("Stummschaltung an der Schaltfläche", "Stumm aufheben", Field<SimpleButton>(controls, "muteMicrophone").Text);
            microphone.Call = microphone.Call with { State = CallState.Held, Revision = microphone.Call.Revision + 1 };
            await form.ObserveCallAsync(microphone.Call);
            form.ExecuteHotkey(AppHotkeyAction.ToggleMicrophoneMute, IntPtr.Zero);
            test.Check("Globales Stummschalten im gehaltenen Gespräch blockiert", true, microphone.Audio.MicrophoneMuted);
        }
        finally { await form.PrepareToCloseAsync(); }
    }

    private async Task CheckHistoryAsync(AuditCase test, CancellationToken token)
    {
        await workspace.Database.CreateAndMigrateAsync(null, token);
        using var form = OpenMainForm();
        try
        {
            form.Navigate("history");
            var history = (HistoryPage)form.GetActiveDocumentView()!;
            var view = Field<GridView>(history, "view");
            var grid = Field<GridControl>(history, "grid");
            var tabs = Field<XtraTabControl>(history, "historyTabs");
            var list = Field<XtraTabPage>(history, "callsTab");
            var details = Field<XtraTabPage>(history, "notesTab");
            grid.Focus();
            SendShortcut(history, Keys.Enter);
            test.Check("Leere Historie bleibt auf der Liste", list, tabs.SelectedTabPage);
            SendShortcut(history, Keys.Control | Keys.F);
            test.Check("Suche bei leerer Historie öffnen", true, view.IsFindPanelVisible);
            var call = await journal.BeginAsync(NewCall() with { Revision = 0, State = CallState.Created }, token);
            await history.ShowCallAsync(call.Id, token);
            view.HideFindPanel();
            grid.Focus();
            SendShortcut(history, Keys.Enter);
            test.Check("Enter öffnet ausgewählten Eintrag", details, tabs.SelectedTabPage);
            SendShortcut(history, Keys.Control | Keys.F);
            test.Check("Suche aus Gesprächsdetails öffnet Liste", list, tabs.SelectedTabPage);
            await Task.Yield();
            test.Check("Das Suchfeld ist sichtbar", true, view.IsFindPanelVisible);
            var focused = FindFocusedControl(form);
            var focusedTypes = focused is null ? [] : Ancestors(focused).Select(control => control.GetType().Name).ToArray();
            test.Check("Suchfeld hat den Fokus", "FindControl",
                focusedTypes.Contains("FindControl") ? "FindControl" : string.Join(" > ", focusedTypes));
            SendShortcut(history, Keys.Enter);
            test.Check("Enter bei aktiver Suche öffnet keine Details", list, tabs.SelectedTabPage);

            var log = Field<DockPanel>(form, "outputDock");
            log.Hide();
            SendShortcut(form, Keys.Control | Keys.Shift | Keys.L);
            test.Check("Logfenster anzeigen", DockVisibility.Visible, log.Visibility);

            var help = Field<DockPanel>(form, "helpDock");
            help.Hide();
            SendShortcut(form, Keys.F1);
            test.Check("F1 zeigt das Hilfe-Panel", DockVisibility.Visible, help.Visibility);
            SendShortcut(form, Keys.F1, repeat: true);
            test.Check("Gehaltenes F1 lässt das Hilfe-Panel geöffnet", DockVisibility.Visible, help.Visibility);
            SendShortcut(form, Keys.F1);
            test.Check("Erneutes F1 blendet das Hilfe-Panel aus", DockVisibility.Hidden, help.Visibility);
        }
        finally { await form.PrepareToCloseAsync(); }
    }

    private async Task CheckCallActionsAsync(AuditCase test, CancellationToken token)
    {
        var phone = new AuditPhone(NewCall());
        using var dialog = CreateCaller(phone);
        using var notes = workspace.CallNotes.Create(phone.Call.Id);
        dialog.BindNotes(notes);
        dialog.Show();
        try
        {
            SendShortcut(dialog, Keys.Alt | Keys.L);
            SendShortcut(dialog, Keys.Alt | Keys.R);
            SendShortcut(dialog, Keys.Alt | Keys.B, repeat: true);
            test.Check("Auflegen, Aufnahme und wiederholtes Ablehnen beim Klingeln blockiert", 0, phone.Commands.Count);
            SendShortcut(dialog, Keys.Alt | Keys.B);
            test.Check("Klingelnden Anruf ablehnen", "Reject", phone.Commands.LastOrDefault());

            UpdateCall(dialog, phone, CallState.Connected);
            SendShortcut(dialog, Keys.Alt | Keys.B);
            SendShortcut(dialog, Keys.Alt | Keys.L, repeat: true);
            test.Check("Ablehnen und wiederholtes Auflegen im Gespräch blockiert", 1, phone.Commands.Count);
            phone.RecordingState = LiveRecordingState.Recording;
            UpdateCall(dialog, phone, CallState.Connected);
            SendShortcut(dialog, Keys.Alt | Keys.N);
            SendShortcut(dialog, Keys.Alt | Keys.L);
            SendShortcut(dialog, Keys.Alt | Keys.R);
            test.Check("Auflegen und Aufnahme im Notizfeld blockiert", 1, phone.Commands.Count);

            var panel = Field<CallControlPanel>(dialog, "callControls");
            Field<SimpleButton>(panel, "endButton").Focus();
            SendShortcut(dialog, Keys.Alt | Keys.R, repeat: true);
            test.Check("Wiederholte Aufnahmetaste stoppt nicht", LiveRecordingState.Recording, phone.RecordingState);
            SendShortcut(dialog, Keys.Alt | Keys.R);
            test.Check("Aufnahme im Gespräch stoppen", LiveRecordingState.Completed, phone.RecordingState);
            SendShortcut(dialog, Keys.Alt | Keys.L);
            test.Check("Laufendes Gespräch auflegen", "HangUp", phone.Commands.LastOrDefault());

            var consent = false;
            using var recordingHost = new FrmCallerLookup();
            recordingHost.PrepareForBackgroundRun();
            using var recording = new CallControlPanel(() => consent) { RecordingConsentRequired = () => true };
            // Exercise the same recording action with controlled consent instead of opening a prompt.
            recordingHost.Controls.Add(recording);
            recording.Bind(phone, phone.Call);
            recordingHost.Show();
            recording.TryCallShortcut(Keys.Alt | Keys.R, canExecute: true);
            test.Check("Aufnahme ohne Freigabe blockiert", LiveRecordingState.Completed, phone.RecordingState);
            consent = true;
            recording.TryCallShortcut(Keys.Alt | Keys.R, canExecute: true);
            test.Check("Aufnahmeaktion nach simulierter Zustimmung", LiveRecordingState.Recording, phone.RecordingState);
            await recording.StopAsync();
        }
        finally { await dialog.StopAsync(); }

        using var form = OpenMainForm();
        try
        {
            form.Navigate("history");
            var history = (HistoryPage)form.GetActiveDocumentView()!;
            var call = await journal.BeginAsync(NewCall() with { Revision = 0, State = CallState.Created }, token);
            await history.ShowCallAsync(call.Id, token);
            using var dial = new FrmDial();
            var deliveries = 0;
            history.CallbackRequested += number => { deliveries++; dial.SetAutomationNumber(number); };
            Field<GridControl>(history, "grid").Focus();
            SendShortcut(history, Keys.Control | Keys.R, repeat: true);
            test.Check("Wiederholung bereitet keinen Rückruf vor", 0, deliveries);
            SendShortcut(history, Keys.Control | Keys.R);
            test.Check("Rückruf liefert genau eine Nummer", 1, deliveries);
            test.Check("Rückruf belegt Nummer im Wähldialog vor", TestNumber, Field<TextEdit>(dial, "destinationEdit").Text);
            test.Check("Rückruf startet kein Gespräch", null, dial.CallId);
        }
        finally { await form.PrepareToCloseAsync(); }
    }

    private MainForm OpenMainForm()
    {
        var form = createForm();
        form.PrepareForBackgroundRun();
        form.Show();
        return form;
    }

    private FrmCallerLookup CreateCaller(AuditPhone phone)
    {
        var dialog = new FrmCallerLookup(workspace, null);
        dialog.PrepareForBackgroundRun();
        dialog.BindCall(phone.Call, (_, _) => Task.CompletedTask);
        Field<CallControlPanel>(dialog, "callControls").Bind(phone, phone.Call);
        return dialog;
    }

    private static CallSnapshot NewCall()
    {
        var now = DateTimeOffset.UtcNow;
        return new()
        {
            Id = Guid.NewGuid(), Revision = 1, Direction = CallDirection.Incoming, State = CallState.Ringing,
            LocalAddress = new(NumberPresentation.Unknown), RemoteAddress = new(NumberPresentation.Available, TestNumber),
            StartedAtUtc = now, StateChangedAtUtc = now
        };
    }

    private static void UpdateCall(FrmCallerLookup dialog, AuditPhone phone, CallState state)
    {
        phone.Call = phone.Call with { Revision = phone.Call.Revision + 1, State = state };
        dialog.ObserveCall(phone.Call);
    }

    private static T Field<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static Control? FindFocusedControl(Control control)
    {
        if (control.Focused) return control;
        return control.Controls.Cast<Control>().Where(child => child.ContainsFocus)
            .Select(FindFocusedControl).FirstOrDefault(focused => focused is not null);
    }

    private static IEnumerable<Control> Ancestors(Control control)
    {
        for (Control? current = control; current is not null; current = current.Parent)
            yield return current;
    }

    private static void SendShortcut(Control control, Keys key, bool repeat = false)
    {
        var messageType = (key & Keys.Alt) != 0 ? 0x0104 : 0x0100;
        var message = Message.Create(control.Handle, messageType, (IntPtr)(key & Keys.KeyCode),
            new IntPtr(repeat ? 0x40000001 : 1));
        control.GetType().GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(control, [message, key]);
    }

    private sealed record AuditCheck(string Name, string? Expected, string? Actual, bool Passed);

    private sealed record AuditCase(string Name)
    {
        public List<AuditCheck> Checks { get; } = [];
        public string? Error { get; set; }
        public bool Passed => Error is null && Checks.Count > 0 && Checks.All(check => check.Passed);

        internal void Check<T>(string name, T expected, T actual) =>
            Checks.Add(new(name, Describe(expected), Describe(actual), EqualityComparer<T>.Default.Equals(expected, actual)));

        private static string? Describe<T>(T value) => value is Control control ? control.Name : value?.ToString();
    }

    private sealed class AuditHotkeyBackend : IAppHotkeyBackend
    {
        public int RegisteredId { get; private set; }

        public bool Register(IntPtr window, int id, int modifiers, int key)
        {
            if (RegisteredId != 0) return false;
            RegisteredId = id;
            return true;
        }

        public bool Unregister(IntPtr window, int id)
        {
            if (RegisteredId != id) return false;
            RegisteredId = 0;
            return true;
        }
    }

    private sealed class AuditPhone(CallSnapshot call) : ITelephonyService, IConversationAudioService, ILiveCallRecordingService, IBusinessDirectory
    {
        internal CallSnapshot Call { get; set; } = call;
        internal List<string> Commands { get; } = [];
        internal string? Destination { get; private set; }
        internal ConversationAudioSnapshot Audio { get; private set; } = new(70, false, 0, 0);
        internal LiveRecordingState RecordingState { get; set; }
        public RegistrationSnapshot Registration { get; } = new(RegistrationState.Registered, DateTimeOffset.UtcNow);
        public event EventHandler<RegistrationChangedEventArgs>? RegistrationChanged { add { } remove { } }
        public event EventHandler<CallChangedEventArgs>? CallChanged { add { } remove { } }
        public event EventHandler<LiveRecordingChangedEventArgs>? RecordingChanged { add { } remove { } }

        public ImmutableArray<CallSnapshot> GetCalls() => [Call];
        public Task AnswerAsync(Guid callId, CancellationToken cancellationToken = default) => Record("Answer", callId);
        public Task RejectAsync(Guid callId, CancellationToken cancellationToken = default) => Record("Reject", callId);
        public Task HangUpAsync(Guid callId, CancellationToken cancellationToken = default) => Record("HangUp", callId);
        public Task HoldAsync(Guid callId, CancellationToken cancellationToken = default) => Record("Hold", callId);
        public Task ResumeAsync(Guid callId, CancellationToken cancellationToken = default) => Record("Resume", callId);
        public Task SendDtmfAsync(Guid callId, char digit, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task TransferAsync(Guid callId, string destination, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<Guid> DialAsync(CompanyKey company, string destination, CancellationToken cancellationToken = default)
        {
            if (company != TestCompany.Key) throw new InvalidOperationException("Unexpected test company.");
            Commands.Add("Dial");
            Destination = destination;
            return Task.FromResult(Guid.NewGuid());
        }

        public ConversationAudioSnapshot? GetAudio(Guid callId) => callId == Call.Id ? Audio : null;
        public Task SetPlaybackVolumeAsync(Guid callId, int percent, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SetMicrophoneVolumeAsync(Guid callId, int percent, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SetMicrophoneMutedAsync(Guid callId, bool muted, CancellationToken cancellationToken = default)
        {
            Audio = Audio with { MicrophoneMuted = muted };
            return Record("Mute", callId);
        }

        public LiveRecordingSnapshot GetRecording(Guid callId) => new(callId, null, RecordingState);

        public Task StartLiveRecordingAsync(Guid callId, CancellationToken cancellationToken = default)
        {
            RecordingState = LiveRecordingState.Recording;
            return Record("StartRecording", callId);
        }

        public Task StopLiveRecordingAsync(Guid callId, CancellationToken cancellationToken = default)
        {
            RecordingState = LiveRecordingState.Completed;
            return Record("StopRecording", callId);
        }

        public Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<ImmutableArray<Company>>([TestCompany]);
        public Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Party?> GetPartyAsync(PartyKey key, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        private Task Record(string action, Guid callId)
        {
            if (callId != Call.Id) throw new InvalidOperationException("Unexpected test call ID.");
            Commands.Add(action);
            return Task.CompletedTask;
        }
    }
}
