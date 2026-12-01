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
                _ => null
            };
            if (settings.TryCaptureRegisteredHotkey(value)) return;
        }
        if (FindModalWindow() is not null)
        {
            RestoreFromTray();
            return;
        }

        if (action == AppHotkeyAction.ShowWindow)
        {
            if (Visible && WindowState != FormWindowState.Minimized && foreground == Handle) MoveToTray();
            else RestoreFromTray();
            return;
        }

        if (action == AppHotkeyAction.OpenCallerLookup)
        {
            OpenActiveCallerLookup();
            return;
        }

        if (action == AppHotkeyAction.OpenHistory)
        {
            if (ReferenceEquals(RestoreFromTray(), this)) Navigate("history");
            return;
        }

        var dial = OwnedForms.OfType<FrmDial>().FirstOrDefault(form => form.Visible && form.IsHandleCreated && form.Handle == foreground);
        if (dial is not null)
        {
            dial.Close();
            return;
        }

        if (ReferenceEquals(RestoreFromTray(), this)) Dial_Click(this, null!);
    }

    private async void OpenActiveCallerLookup()
    {
        var active = _callPages.Values.Where(entry => !entry.Page.IsDisposed
            && entry.Page.Call.State is CallState.Ringing or CallState.Connected or CallState.Held)
            .OrderByDescending(entry => ReferenceEquals(entry.Document, tabbedView.ActiveDocument))
            .ThenByDescending(entry => entry.Page.Call.State is CallState.Connected or CallState.Held)
            .ThenByDescending(entry => entry.Page.Call.StartedAtUtc)
            .FirstOrDefault().Page;
        if (active is null || !ReferenceEquals(RestoreFromTray(), this)) return;
        try { await OpenCallLookupAsync(active, false); }
        catch (Exception error) { if (!_closing && !IsDisposed) connectionLabel.Text = PageOperation.Describe(error); }
    }
}
