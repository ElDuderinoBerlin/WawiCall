using System.Collections.Immutable;
using WawiCallPro.Interfaces.History;

namespace WawiCallPro.App.Hosting;

/// <summary>Creates call-bound UI sessions; the owning call or history page stops and disposes them.</summary>
public sealed class CallNotesSessionFactory(ICallHistoryService history)
{
    private readonly PendingCallNotes? _pending;
    private readonly ILogWindowService? _log;

    internal CallNotesSessionFactory(ICallHistoryService history, PendingCallNotes pending, ILogWindowService log) : this(history)
    {
        _pending = pending;
        _log = log;
    }

    internal CallNotesSession Create(Guid callId) => new(history, callId, _pending, _log);
}

/// <summary>Shared by the popup and call page on the UI thread, independently of the current ERP selection.</summary>
internal sealed class CallNotesSession(ICallHistoryService history, Guid callId, PendingCallNotes? pending, ILogWindowService? log) : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private Guid _draftId = Guid.NewGuid();
    private Task _running = Task.CompletedTask;
    private Task? _stopTask;
    private bool _stopping;
    private bool _saving;
    private bool _disposed;
    internal event EventHandler? Changed;
    internal Guid CallId { get; } = callId;
    internal string Draft { get; private set; } = "";
    internal ImmutableArray<CallNote> Notes { get; private set; } = [];
    internal WawiCallPro.Interfaces.Telephony.CallSnapshot? StoredCall { get; private set; }
    internal ImmutableArray<CallPartySnapshot> StoredParties { get; private set; } = [];
    internal string Status { get; private set; } = "Notizen gehören zu diesem Gespräch, unabhängig von der Firmenzuordnung.";
    internal bool IsBusy { get; private set; }
    internal bool IsStopping => _stopping;
    internal Task PendingOperation => _running;
    internal bool HasUnsavedChanges => Draft.Length != 0 || IsBusy && _saving;

    internal void SetDraft(string text)
    {
        if (IsBusy || _stopping || _disposed || Draft == text) return;
        Draft = text;
        Status = Draft.Length == 0 ? "Kein ungespeicherter Entwurf." : "Ungespeicherter Entwurf für dieses Gespräch.";
        Publish();
    }

    internal void DiscardDraft()
    {
        if (IsBusy || _stopping || _disposed) return;
        _draftId = Guid.NewGuid();
        SetDraft("");
    }

    internal Task LoadAsync() => RunAsync(async token =>
    {
        var stored = await history.GetCallAsync(CallId, token).WaitAsync(token);
        token.ThrowIfCancellationRequested();
        if (stored is not null && (stored.Call.Id != CallId || stored.Notes.IsDefault || stored.Parties.IsDefault
            || stored.Notes.Any(note => note is null || note.CallId != CallId)
            || stored.Parties.Any(party => party is null || party.Party is null)))
            throw new InvalidOperationException("Unexpected call identity.");
        StoredCall = stored?.Call;
        StoredParties = stored?.Parties ?? [];
        var notes = stored?.Notes ?? [];
        if (stored is not null && pending is not null)
            notes = await pending.DeliverAsync(history, stored, token).WaitAsync(token);
        token.ThrowIfCancellationRequested();
        Notes = notes.OrderBy(note => note.CreatedAtUtc).ThenBy(note => note.Id).ToImmutableArray();
        Status = stored is null ? "Gespräch noch nicht in der Historie verfügbar. Der Entwurf bleibt erhalten; bitte später erneut versuchen."
            : "Gesprächsnotizen geladen. Ein vorhandener Entwurf bleibt erhalten.";
    }, false);

    internal Task SaveAsync()
    {
        if (string.IsNullOrWhiteSpace(Draft)) return Task.CompletedTask;
        var text = Draft;
        var id = _draftId; // Preserve the ID after errors, including a lost acknowledgement of a committed write.
        return RunAsync(async token =>
        {
            var note = await history.SaveNoteAsync(CallId, id, text, token);
            token.ThrowIfCancellationRequested();
            ConfirmSaved(id, note);
        }, true);
    }

    internal async Task SavePendingAsync()
    {
        if (IsBusy && !_saving) await _running;
        await SaveAsync();
    }

    private void ConfirmSaved(Guid id, CallNote note)
    {
        if (note.CallId != CallId || note.Id != id) throw new InvalidOperationException("Unexpected note identity.");
        Notes = Notes.Where(existing => existing.Id != id).Append(note).OrderBy(existing => existing.CreatedAtUtc).ThenBy(existing => existing.Id).ToImmutableArray();
        Draft = "";
        _draftId = Guid.NewGuid();
        Status = "Gesprächsnotiz gespeichert.";
    }

    private Task RunAsync(Func<CancellationToken, Task> action, bool saving)
    {
        if (IsBusy || _stopping || _disposed) return _running;
        IsBusy = true; _saving = saving;
        Status = saving ? "Notiz wird gespeichert …" : "Notizen werden geladen …";
        Publish();
        _running = RunCoreAsync(action);
        return _running;
    }
    private async Task RunCoreAsync(Func<CancellationToken, Task> action)
    {
        try { await action(_lifetime.Token); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) { if (!_stopping) Status = PageOperation.Describe(exception) + " Der Entwurf bleibt erhalten."; }
        finally { IsBusy = false; _saving = false; Publish(); }
    }
    private void Publish() { if (!_disposed) Changed?.Invoke(this, EventArgs.Empty); }
    internal Task StopAsync() => _stopTask ??= StopCoreAsync();
    private async Task StopCoreAsync()
    {
        _stopping = true; Publish();
        var text = Draft;
        var id = _draftId;
        // Stage first so an unreachable database cannot make closing lose the draft.
        if (!string.IsNullOrWhiteSpace(text) && pending is not null)
        {
            try { await Task.Run(() => pending.Stage(CallId, id, text)).WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (Exception error) { log?.LogWarning("Die lokale Sicherung der Gesprächsnotiz konnte nicht bestätigt werden.", error); }
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var token = deadline.Token;
        var cancellation = _saving ? Task.CompletedTask : _lifetime.CancelAsync();
        try
        {
            await cancellation.WaitAsync(token);
            await _running.WaitAsync(token);
            if (string.IsNullOrWhiteSpace(Draft)) return;

            var note = await Task.Run(() => history.SaveNoteAsync(CallId, id, text, token), token).WaitAsync(token);
            ConfirmSaved(id, note);
        }
        catch (Exception error)
        {
            log?.LogWarning("Gesprächsnotiz konnte beim Schließen nicht in der Datenbank bestätigt werden.", error);
        }
        finally
        {
            if (string.IsNullOrWhiteSpace(Draft) && !string.IsNullOrWhiteSpace(text))
                pending?.Acknowledge(CallId, id);
            Publish();
        }
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _stopping = true;
        _lifetime.Cancel(); _lifetime.Dispose(); Changed = null;
    }
}