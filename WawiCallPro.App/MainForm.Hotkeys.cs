using Quantarix.Windows.Win32;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App;

public partial class MainForm
{
    private IAppHotkeyFactory? _hotkeyFactory;
    private UserSettings? _hotkeySettings;
    private AppHotkeySession? _hotkeys;

    internal void ConfigureHotkeys(IAppHotkeyFactory factory, UserSettings settings)
    {
        _hotkeys?.Dispose();
        _hotkeyFactory = factory;
        _hotkeySettings = settings;
        if (IsHandleCreated) _hotkeys = factory.Create(Handle, settings, ExecuteHotkey);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_hotkeyFactory is not null && _hotkeySettings is not null && !_closing)
            _hotkeys = _hotkeyFactory.Create(Handle, _hotkeySettings, ExecuteHotkey);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _hotkeys?.Dispose(); _hotkeys = null;
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == AppHotkeySession.MessageId && _hotkeys?.TryDispatch(message.WParam, message.LParam) == true) return;
        if (TryMinimizeToTray(message)) return;
        base.WndProc(ref message);
    }

    private void ExecuteHotkey(AppHotkeyAction action) => ExecuteHotkey(action, User32.GetForegroundWindow());

    internal void ExecuteHotkey(AppHotkeyAction action, IntPtr foreground)
    {
        if (_closing || !_loaded || IsDisposed) return;
        if (_settingsDialog is { ContainsFocus: true } settings && Form.ActiveForm == settings)
        {
            // Windows posts WM_HOTKEY to this window instead of a key-down to the focused editor.
            var value = action switch
            {
                AppHotkeyAction.ShowWindow => _hotkeySettings?.ShowWindowHotkey,
                AppHotkeyAction.OpenDial => _hotkeySettings?.DialHotkey,
                AppHotkeyAction.OpenCallerLookup => _hotkeySettings?.CallerLookupHotkey,
                AppHotkeyAction.OpenHistory => _hotkeySettings?.HistoryHotkey,
                AppHotkeyAction.ToggleMicrophoneMute => _hotkeySettings?.MuteMicrophoneHotkey,
                _ => null
            };
            if (settings.TryCaptureRegisteredHotkey(value)) return;
        }
        if (action == AppHotkeyAction.ShowWindow)
        {
            if (Visible && WindowState != FormWindowState.Minimized && foreground == Handle && FindModalWindow() is null)
            {
                if (MinimizeToTrayEnabled)
                    MoveToTray();
                else
                {
                    _lastWindowState = WindowState;
                    WindowState = FormWindowState.Minimized;
                }
            }
            else ShowMainWindowFromHotkey();
            return;
        }

        if (FindModalWindow() is not null)
        {
            if (action != AppHotkeyAction.ToggleMicrophoneMute) RestoreFromTray();
            return;
        }

        if (action == AppHotkeyAction.OpenCallerLookup)
        {
            var caller = OwnedForms.OfType<FrmCallerLookup>().FirstOrDefault(form =>
                form.Visible && form.WindowState != FormWindowState.Minimized && form.IsHandleCreated && form.Handle == foreground);
            if (caller?.CallId is { } callId && _callPages.TryGetValue(callId, out var call) &&
                call.Page.Call.State is CallState.Ringing or CallState.Connected or CallState.Held)
            {
                caller.Hide();
                return;
            }
            OpenActiveCallerLookup();
            return;
        }

        if (action == AppHotkeyAction.OpenHistory)
        {
            if (foreground == Handle && Visible && WindowState != FormWindowState.Minimized &&
                GetActiveDocumentView() is HistoryPage)
            {
                if (_viewHistory.GoBack() is { } previous) ActivateDocument(previous);
                else Navigate("home");
                UpdateViewNavigation();
            }
            else if (ReferenceEquals(RestoreFromTray(), this)) Navigate("history");
            return;
        }

        if (action == AppHotkeyAction.ToggleMicrophoneMute)
        {
            ToggleActiveMicrophone();
            return;
        }

        var dial = OwnedForms.OfType<FrmDial>().FirstOrDefault(form =>
            form.Visible && form.WindowState != FormWindowState.Minimized && form.IsHandleCreated && form.Handle == foreground);
        if (dial is not null)
        {
            dial.Close();
            return;
        }

        if (ReferenceEquals(RestoreFromTray(), this))
        {
            if (OwnedForms.OfType<FrmDial>().FirstOrDefault(form => !form.IsDisposed) is { WindowState: FormWindowState.Minimized } minimized)
                minimized.WindowState = FormWindowState.Normal;
            Dial_Click(this, null!);
        }
    }

    private void ShowMainWindowFromHotkey()
    {
        if (RestoreFromTray(activate: false) is not { IsHandleCreated: true } target || _backgroundRun) return;
        var shortcut = _hotkeySettings?.ShowWindowHotkey;
        if (User32.SetForegroundWindow(target.Handle))
        {
            _workspace?.LogWindow?.LogNormal($"Tastenkürzel {shortcut}: WawiCallPro wurde aktiviert.");
            return;
        }

        if (User32.SetWindowPos(target.Handle, IntPtr.Zero, 0, 0, 0, 0, SetWindowPosFlags.SWP_NOSIZE |
            SetWindowPosFlags.SWP_NOMOVE | SetWindowPosFlags.SWP_NOACTIVATE | SetWindowPosFlags.SWP_NOOWNERZORDER))
        {
            _workspace?.LogWindow?.LogWarning($"Tastenkürzel {shortcut}: Fenster angezeigt. Windows hat den Fokuswechsel abgelehnt.");
        }
        else
        {
            _workspace?.LogWindow?.LogWarning($"Tastenkürzel {shortcut}: Windows hat sowohl den Fokuswechsel als auch das Anheben des Fensters abgelehnt.");
        }
    }

    private async void OpenActiveCallerLookup()
    {
        var active = FindHotkeyCall(state => state is CallState.Ringing or CallState.Connected or CallState.Held);
        if (active is null || !ReferenceEquals(RestoreFromTray(), this)) return;
        try { await OpenCallLookupAsync(active, false); }
        catch (Exception error) { if (!_closing && !IsDisposed) connectionLabel.Text = PageOperation.Describe(error); }
    }

    private CallDetailsPage? FindHotkeyCall(Func<CallState, bool> matches) =>
        _callPages.Values.Where(entry => !entry.Page.IsDisposed && matches(entry.Page.Call.State))
            .OrderByDescending(entry => ReferenceEquals(entry.Document, tabbedView.ActiveDocument))
            .ThenByDescending(entry => entry.Page.Call.State is CallState.Connected or CallState.Held)
            .ThenByDescending(entry => entry.Page.Call.StartedAtUtc)
            .FirstOrDefault().Page;

    private async void ToggleActiveMicrophone()
    {
        var active = FindHotkeyCall(state => state == CallState.Connected);
        if (active is null) return;
        try
        {
            if (FindCallLookup(active.Call.Id) is { } dialog) await dialog.ToggleMicrophoneMuteAsync();
            else await active.ToggleMicrophoneMuteAsync();
        }
        catch (Exception error) { if (!_closing && !IsDisposed) connectionLabel.Text = PageOperation.Describe(error); }
    }
}
