using DevExpress.XtraBars.Docking2010.Views;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Plugin.Windows;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App;

public partial class MainForm
{
    private readonly Dictionary<Guid, (BaseDocument? Document, CallDetailsPage Page)> _callPages = [];
    private readonly HashSet<Guid> _callNotificationsHandled = [];
    private readonly HashSet<Guid> _callsDrawingMainWindowAttention = [];
    private readonly IncomingCallWindowAttention _incomingMainWindowAttention = new();
    private readonly Dictionary<Guid, FrmToast> _callToasts = [];
    private AppToast? _incomingCallToast;
    private readonly List<Task> _callUpdates = [];
    private Task _pendingCallUpdates = Task.CompletedTask;
    internal Task PendingCallUpdates => _pendingCallUpdates;
    private void QueueCall(CallSnapshot call)
    {
        if (_closing || _workspace is null) return;
        _callUpdates.RemoveAll(task => task.IsCompleted);
        _callUpdates.Add(ObserveCallSafelyAsync(call));
        _pendingCallUpdates = Task.WhenAll(_callUpdates.ToArray());
    }
    private async Task ObserveCallSafelyAsync(CallSnapshot call)
    {
        try { await ObserveCallAsync(call); }
        catch (OperationCanceledException) { }
        catch (Exception exception) { if (!IsDisposed) connectionLabel.Text = PageOperation.Describe(exception); }
    }
    internal async Task ObserveCallAsync(CallSnapshot call)
    {
        if (_closing || _workspace is null) return;
        if (_callPages.TryGetValue(call.Id, out var existing))
        {
            await existing.Page.ObserveAsync(call);
            var current = existing.Page.Call;
            if (current.State != CallState.Ringing) StopMainWindowAttention(current.Id);
            if (_callToasts.TryGetValue(current.Id, out var toast))
            {
                if (current.State == CallState.Ringing) UpdateIncomingToast(toast, current, FindCallLookup(current.Id));
                else toast.Close();
            }
            foreach (var lookup in PhoneWindows<FrmCallerLookup>().Where(form => form.CallId == call.Id).ToArray())
            {
                lookup.ObserveCall(existing.Page.Call);
                if (current.State is not (CallState.Ended or CallState.Failed)) continue;
                await lookup.CompleteCallAsync(call.Id);
                if (!lookup.Visible && lookup.CallId == call.Id && existing.Page.Context is null) lookup.Dispose();
            }
            if (current.State is CallState.Ended or CallState.Failed
                && _workspace.Telephony is ICallConferenceService conference
                && conference.GetConferenceSuccessor(current.Id) is { } survivorId
                && _workspace.Telephony.GetCalls().FirstOrDefault(candidate => candidate.Id == survivorId
                    && candidate.State is CallState.Connected or CallState.Held) is { } survivor)
            {
                var survivorPage = _callPages.TryGetValue(survivorId, out var tracked) ? tracked.Page : TrackCall(survivor);
                if (FindCallLookup(current.Id) is { CanReuse: true })
                    await OpenCallLookupAsync(survivorPage, false);
            }
            if (existing.Page.IsDisposed) return;
            await ShowCallNotificationAsync(existing.Page);
            if (current.State is CallState.Ended or CallState.Failed && FindCallLookup(current.Id) is null)
                await ReleaseUnassignedCallAsync(current.Id);
            return;
        }
        if (_workspace.Telephony is ICallConsultationService consultation && consultation.IsConsultationCall(call.Id)) return;
        if (call.State is CallState.Ended or CallState.Failed) return;
        var page = TrackCall(call);
        await OpenCallLookupAsync(page, true);
    }

    private CallDetailsPage TrackCall(CallSnapshot call, bool restoreSavedView = false)
    {
        var page = new CallDetailsPage { Dock = DockStyle.Fill };
        page.Bind(_workspace!, call);
        page.ConfigureTabPersistence(_state, restoreSavedView);
        page.ChooseRequested += Call_ChooseRequested;
        _callPages.Add(call.Id, (null, page));
        page.TabTitleChanged += RefreshCallTabTitle;
        page.AssignmentAccepted += Call_AssignmentAccepted;
        page.AssignmentCleared += Call_AssignmentCleared;
        return page;
    }

    private async Task ReleaseUnassignedCallAsync(Guid callId)
    {
        if (!_callPages.TryGetValue(callId, out var item) || item.Document is not null) return;
        try { await item.Page.StopAsync(); }
        finally
        {
            if (_callPages.TryGetValue(callId, out var current) && current.Page == item.Page)
            {
                _callPages.Remove(callId);
                item.Page.Dispose();
            }
        }
    }

    private async void History_ConversationRequested(Guid callId)
    {
        try { await OpenHistoricalConversationAsync(callId); }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception error) { if (!_closing && !IsDisposed) connectionLabel.Text = PageOperation.Describe(error); }
    }

    internal async Task OpenHistoricalConversationAsync(Guid callId)
    {
        if (_closing || _workspace is null) return;
        if (_callPages.TryGetValue(callId, out var existing))
        {
            if (existing.Document is { } document) ActivateDocument(document);
            return;
        }
        var history = await _workspace.History.GetCallAsync(callId);
        if (_closing || IsDisposed || history?.Call.Id != callId || !history.Parties.Any(party => party.IsSelected)) return;
        if (_callPages.TryGetValue(callId, out existing))
        {
            if (existing.Document is { } document) ActivateDocument(document);
            return;
        }
        var page = TrackCall(history.Call, restoreSavedView: true);
        try
        {
            await page.RestoreFromHistoryAsync(history);
            Call_AssignmentAccepted(page);
        }
        finally { await ReleaseUnassignedCallAsync(callId); }
    }

    private void Call_AssignmentAccepted(CallDetailsPage page)
    {
        if (_closing || IsDisposed || page.IsDisposed || page.Context is null
            || !_callPages.TryGetValue(page.Call.Id, out var item) || item.Page != page) return;
        var document = item.Document;
        if (document is null)
        {
            var host = new Panel { Dock = DockStyle.Fill };
            host.Controls.Add(page);
            document = tabbedView.AddDocument(host);
            _callPages[page.Call.Id] = (document, page);
            RefreshCallTabTitle(page);
        }
        // Select the conversation inside the main window without taking focus from the call dialog.
        ActivateDocument(document);
    }

    private void Call_AssignmentCleared(CallDetailsPage page)
    {
        if (!_callPages.TryGetValue(page.Call.Id, out var item) || item.Page != page
            || item.Document is not { Control: Panel host } document) return;
        _callPages[page.Call.Id] = (null, page);
        host.Controls.Remove(page);
        if (ReferenceEquals(_lastDocument, document)) _lastDocument = null;
        _viewHistory.Remove(document);
        tabbedView.RemoveDocument(host);
        host.Dispose();
        UpdateViewNavigation();
    }

    private void RefreshCallTabTitles()
    {
        foreach (var (_, page) in _callPages.Values) RefreshCallTabTitle(page);
    }

    private void RefreshCallTabTitle(CallDetailsPage page)
    {
        if (_workspace is null || page.Context is null || !_callPages.TryGetValue(page.Call.Id, out var item)
            || item.Document is not { } document) return;
        document.Caption = page.FormatTabTitle(_workspace.Configuration.UserSettings.CallTabTitle);
        if (document is DevExpress.XtraBars.Docking2010.Views.Tabbed.Document tab)
        {
            var title = page.FormatTabTitle("{Kunde} · {Mandant} · {Rufnummer}");
            tab.Tooltip = title + Environment.NewLine + page.Call.StartedAtUtc.LocalDateTime.ToString("g");
        }
    }

    private async void Call_ChooseRequested(CallDetailsPage page)
    {
        try { await OpenCallLookupAsync(page, false); }
        catch (Exception exception) { connectionLabel.Text = PageOperation.Describe(exception); }
    }
    private async Task OpenCallLookupAsync(CallDetailsPage page, bool incoming)
    {
        if (page.IsDisposed || _closing) return;
        if (FindCallLookup(page.Call.Id) is { } existing)
        {
            if (!incoming)
            {
                _callNotificationsHandled.Add(page.Call.Id);
                if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
                existing.Show();
                if (!_backgroundRun)
                {
                    existing.Activate();
                    existing.Page.FocusMatches();
                }
            }
            return;
        }
        using var waiting = incoming ? null : new UiWaitCursor(this);
        var preferences = _workspace!.Configuration.UserSettings;
        FrmCallerLookup? reusable = null;
        if (!incoming && _workspace.Telephony is ICallConferenceService conference)
            reusable = PhoneWindows<FrmCallerLookup>().LastOrDefault(form => form.CanReuse
                && form.CallId is { } previousId && conference.GetConferenceSuccessor(previousId) == page.Call.Id);
        if (incoming && page.Call.Direction == CallDirection.Incoming
            && preferences.ShowCallNotifications)
        {
            var candidates = PhoneWindows<FrmCallerLookup>().Where(form => form.CanReuse).ToArray();
            reusable = candidates.LastOrDefault(form => form.Page.MatchesIncomingNumber(page.Call));
            if (reusable is null && preferences.ReuseCallDialog)
                reusable = candidates.LastOrDefault();
        }
        var lookup = reusable ?? CreateCallerDialog();
        var previousCallId = reusable?.CallId;
        if (_backgroundRun) lookup.PrepareForBackgroundRun();
        var opacity = lookup.Opacity;
        if (reusable is not null) lookup.Opacity = 0;
        try
        {
            reusable?.PrepareForReuse();
            lookup.BindCall(page.Call, page.AcceptAsync);
            var callId = page.Call.Id;
            lookup.Page.CandidateAccepted += party =>
            {
                if (lookup.CallId == callId && page.Context?.Party == party) Call_AssignmentAccepted(page);
            };
            lookup.Page.StatusChanged += (sender, _) =>
            {
                if (lookup.CallId != callId || sender is not CallerLookupPage caller) return;
                if (caller.Decision is { } decision) page.DisplayLookupChoices(decision);
                if (caller.Decision?.Selection is null) page.UpdateOpenAssociation(caller.CompactStatusText);
            };
            lookup.BindNotes(page.Notes);
            if (reusable is null)
            {
                TrackPhoneWindow(lookup);
                lookup.FormClosed += CallLookup_Closed;
            }
            if (incoming) await ShowCallNotificationAsync(page);
            else
            {
                _callNotificationsHandled.Add(page.Call.Id);
                lookup.Show();
                if (!_backgroundRun) lookup.Page.FocusMatches();
            }
        }
        finally
        {
            if (reusable is not null && !lookup.IsDisposed) lookup.Opacity = opacity;
        }
        if (previousCallId is { } endedCallId) await ReleaseUnassignedCallAsync(endedCallId);
        if (incoming) await Task.Yield();
        if (_closing || page.IsDisposed || lookup.IsDisposed || lookup.CallId != page.Call.Id) return;
        if (page.Call.State is CallState.Ended or CallState.Failed)
        {
            await lookup.CompleteCallAsync(page.Call.Id);
            return;
        }
        await lookup.Page.SearchAsync();
        await page.Notes.LoadAsync();
    }

    private async void CallLookup_Closed(object? sender, FormClosedEventArgs e)
    {
        if (_closing || Disposing || sender is not FrmCallerLookup { CallId: { } callId }
            || !_callPages.TryGetValue(callId, out var item) || item.Page.Call.State is not (CallState.Ended or CallState.Failed)) return;
        try { await ReleaseUnassignedCallAsync(callId); }
        catch (Exception exception) { if (!IsDisposed) connectionLabel.Text = PageOperation.Describe(exception); }
    }

    private Task ShowCallNotificationAsync(CallDetailsPage page)
    {
        if (_closing || page.IsDisposed || page.Call.Direction != CallDirection.Incoming || page.Call.State != CallState.Ringing
            || !_callNotificationsHandled.Add(page.Call.Id)) return Task.CompletedTask;
        try
        {
            var preferences = _workspace!.Configuration.UserSettings;
            var lookup = FindCallLookup(page.Call.Id);
            if (preferences.ShowIncomingCallToasts)
            {
                try { ShowIncomingCallToast(page, lookup); }
                catch (Exception) { _workspace!.LogWindow?.LogWarning("Anruf-Toast konnte nicht angezeigt werden."); }
            }
            PresentMainWindowForIncomingCall(page.Call.Id, preferences.MainWindowAttention);
            if (preferences.ShowCallNotifications && lookup is not null)
            {
                var attention = GetCallerWindowAttention(preferences);
                if (page.HasUniqueIncomingMatch && attention == IncomingWindowAttention.Foreground)
                {
                    lookup.ShowForIncoming(IncomingWindowAttention.TaskbarFlash);
                    if (preferences.MainWindowAttention == IncomingWindowAttention.None)
                        PresentMainWindowForIncomingCall(page.Call.Id, IncomingWindowAttention.Foreground);
                }
                else lookup.ShowForIncoming(attention);
            }
        }
        catch (Exception exception) { if (!_closing && !IsDisposed) connectionLabel.Text = PageOperation.Describe(exception); }
        return Task.CompletedTask;
    }

    private IncomingWindowAttention GetCallerWindowAttention(UserSettings preferences) =>
        preferences.CallerWindowAttention == IncomingWindowAttention.Foreground && FindModalWindow() is not null
            ? IncomingWindowAttention.TaskbarFlash : preferences.CallerWindowAttention;

    private void PresentMainWindowForIncomingCall(Guid callId, IncomingWindowAttention attention)
    {
        switch (attention)
        {
            case IncomingWindowAttention.Foreground:
                if (RestoreFromTray() is { } target && !_backgroundRun)
                {
                    _callsDrawingMainWindowAttention.Add(callId);
                    _incomingMainWindowAttention.BringToFront(target);
                }
                break;
            case IncomingWindowAttention.TaskbarFlash:
                ShowMinimizedInTaskbar();
                if (!_backgroundRun)
                {
                    _callsDrawingMainWindowAttention.Add(callId);
                    _incomingMainWindowAttention.Flash(this);
                }
                break;
        }
    }

    private void StopMainWindowAttention(Guid callId)
    {
        if (_callsDrawingMainWindowAttention.Remove(callId) && _callsDrawingMainWindowAttention.Count == 0)
            _incomingMainWindowAttention.Stop();
    }

    private FrmCallerLookup? FindCallLookup(Guid id) =>
        PhoneWindows<FrmCallerLookup>().FirstOrDefault(form => form.CallId == id);

    private void ShowIncomingCallToast(CallDetailsPage page, FrmCallerLookup? lookup)
    {
        var call = page.Call;
        var card = (_incomingCallToast ??= new AppToast(components)).ShowCard(this, "Eingehender Anruf",
            DescribeIncomingCaller(call, lookup), call.StartedAtUtc.LocalDateTime.ToString("T"),
            [
                new("Annehmen", _ => RunIncomingToastCommandAsync(call.Id, answer: true)),
                new("Ablehnen", _ => RunIncomingToastCommandAsync(call.Id, answer: false)),
                new("Details", _ => OpenIncomingToastDetailsAsync(page))
            ], _backgroundRun);
        _callToasts.Add(call.Id, card);
        card.FormClosed += (_, _) => _callToasts.Remove(call.Id);
    }

    private static void UpdateIncomingToast(FrmToast toast, CallSnapshot call, FrmCallerLookup? lookup) =>
        toast.SetContent("Eingehender Anruf", DescribeIncomingCaller(call, lookup), call.StartedAtUtc.LocalDateTime.ToString("T"));

    private static string DescribeIncomingCaller(CallSnapshot call, FrmCallerLookup? lookup)
    {
        var address = call.RemoteAddress;
        var source = address.Presentation == NumberPresentation.Available
            ? string.IsNullOrWhiteSpace(address.OriginalValue) ? address.E164 : address.OriginalValue
            : null;
        if (address.Presentation == NumberPresentation.Withheld) return "Rufnummer unterdrückt";
        var number = string.Concat((source ?? "").Where(character => !char.IsControl(character)).Take(96)).Trim();
        if (number.Length == 0) return "Rufnummer unbekannt";
        return lookup?.Page.DescribeIncomingRegion(address) is { Length: > 0 } region ? number + " (" + region + ")" : number;
    }

    private async Task RunIncomingToastCommandAsync(Guid id, bool answer)
    {
        if (_closing || _workspace?.Telephony is not { } phone) return;
        if (!phone.GetCalls().Any(call => call.Id == id && call.Direction == CallDirection.Incoming && call.State == CallState.Ringing))
        {
            if (_callToasts.TryGetValue(id, out var stale)) stale.Close();
            return;
        }
        if (answer) await phone.AnswerAsync(id, _telephonyUiLifetime.Token);
        else await phone.RejectAsync(id, _telephonyUiLifetime.Token);
        if (_callToasts.TryGetValue(id, out var toast)) toast.Close();
    }

    private async Task OpenIncomingToastDetailsAsync(CallDetailsPage page)
    {
        if (page.IsDisposed || !ReferenceEquals(RestoreFromTray(), this)) return;
        await OpenCallLookupAsync(page, false);
        if (_callToasts.TryGetValue(page.Call.Id, out var toast)) toast.Close();
    }
    private bool HasUnsavedBusinessChanges => _pluginPages.Values.Any(view => view.HasUnsavedChanges)
        || _callPages.Values.Any(entry => entry.Page.HasUnsavedChanges);

    internal void EnsureViewsCanClose()
    {
        if (HasUnsavedBusinessChanges) throw new UnsavedPluginChangesException();
    }
    private async Task EndActiveCallsAsync()
    {
        if (_workspace?.Telephony is not { } phone) return;
        foreach (var call in phone.GetCalls().Where(AppTelephonyService.IsActive))
        {
            try { await phone.HangUpAsync(call.Id); }
            catch (TelephonyException error) when (error.Code == "CallNotActive"
                && !phone.GetCalls().Any(current => current.Id == call.Id && AppTelephonyService.IsActive(current)))
            {
                // The remote party ended this call before our command reached the service.
            }
        }
        EnsureCallsAreIdle();
    }
    private void EnsureCallsAreIdle(Guid? callId = null)
    {
        // The service is authoritative even before queued UI events create or update a call page.
        if (_workspace?.Telephony?.GetCalls().Any(call => (callId is null || call.Id == callId)
            && AppTelephonyService.IsActive(call)) != true) return;
        RestartRequested = false;
        throw new ActiveCallCloseException();
    }
    internal void ReportActiveCall() => connectionLabel.Text = new ActiveCallCloseException().Message;
    internal void ReportUnsavedChanges() => connectionLabel.Text = new UnsavedPluginChangesException().Message;
}
