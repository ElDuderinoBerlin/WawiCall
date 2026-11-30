using System.Net;
using DevExpress.XtraEditors;
using Microsoft.Extensions.Logging;
using WawiCallPro.App.Hosting;

namespace WawiCallPro.App.Views;

public partial class LogPanel : XtraUserControl
{
    private ILogWindowService? _logs;
    public LogPanel()
    {
        InitializeComponent();
        searchController.Bind(listLog);
        LogListBoxClipboardHelper.AttachContextMenu(listLog);
        LogListBoxToolTipHelper.Attach(listLog, components!);
    }
    internal void Bind(ILogWindowService logs) { _logs = logs; Drain(); refreshTimer.Start(); }
    internal void Append(string message, LogLevel level = LogLevel.Information)
    {
        Append(new(DateTimeOffset.Now, level, message));
        LogListBoxSearchController.ApplyCurrentSearch(listLog);
        listLog.TopIndex = listLog.ItemCount - 1;
    }
    private void Append(UiLogEntry entry)
    {
        var text = WebUtility.HtmlDecode(entry.Message).Replace("<", "‹", StringComparison.Ordinal);
        var shortText = text;
        if (entry.Level >= LogLevel.Warning && text.Length > 115)
        {
            var firstSentence = text.IndexOf(". ", StringComparison.Ordinal);
            shortText = firstSentence is > 15 and < 115 ? text[..(firstSentence + 1)] : text[..112].TrimEnd() + " …";
        }
        var body = entry.Level switch
        {
            LogLevel.Warning => $"<b><color=Gold>Warnung:</color></b> <color=Gold>{shortText}</color>",
            LogLevel.Error or LogLevel.Critical => $"<b><color=Red>Fehler:</color></b> <color=Red>{shortText}</color>",
            _ => text
        };
        listLog.Items.Add(new LogListBoxItem($"<color=Gray>{entry.Timestamp:HH:mm:ss}</color>: {body}")
        {
            FileRecord = entry.FileRecord,
            FullText = entry.Level >= LogLevel.Warning ? text : null
        });
        while (listLog.ItemCount > 2000) listLog.Items.RemoveAt(0);
    }
    internal void Drain()
    {
        if (_logs is null) return;
        var entries = _logs.Drain();
        if (entries.Count == 0) return;
        listLog.BeginUpdate();
        try { foreach (var entry in entries) Append(entry); }
        finally { listLog.EndUpdate(); }
        LogListBoxSearchController.ApplyCurrentSearch(listLog);
        listLog.TopIndex = listLog.ItemCount - 1;
    }
    private void Refresh_Tick(object? sender, EventArgs e) => Drain();
    private async void Log_MouseDoubleClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var index = listLog.IndexFromPoint(e.Location);
        if (index < 0 || !listLog.GetItemRectangle(index).Contains(e.Location) || listLog.Items[index] is not LogListBoxItem item)
            return;

        using var waiting = new UiWaitCursor(this);
        var location = item.FileRecord is { } record ? await Task.Run(record.Locate) : null;
        if (IsDisposed || Disposing) return;
        if (location is not { } file)
            XtraMessageBox.Show(this, "Zu diesem Eintrag ist keine Logdatei verfügbar.", "Protokoll");
        else if (!LogFileLauncher.Open(file.Path, file.Line))
            XtraMessageBox.Show(this, "Die Logdatei konnte nicht geöffnet werden.", "Protokoll");
    }

    private void Log_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!searchController.HandleLogKeyDown(e)) LogListBoxClipboardHelper.HandleKeyDown(listLog, e);
    }
}
