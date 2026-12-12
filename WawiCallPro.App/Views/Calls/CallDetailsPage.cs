using DevExpress.XtraEditors;
using DevExpress.XtraBars.Navigation;

using WawiCallPro.App.Hosting;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Plugin.Windows;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Views;

/// <summary>One call owns its selection and loads. Plugin views retain their original party and edits.</summary>
public partial class CallDetailsPage : XtraUserControl
{
    private AppWorkspace? _workspace;
    private AppUiState? _tabState;
    private string? _pendingTab;
    private bool _restoringCallTab;
    private ICallViewScope? _scope;
    private readonly CancellationTokenSource _stopping = new();
    private readonly List<Task> _loads = [];
    private Task _pendingLoads = Task.CompletedTask;
    private CallViewContext? _loadingContext;
    private Task? _currentLoad;
    private bool _masterDataLoading;
    private bool _businessViewsLoading;
    private bool _showingViewLoadProgress;
    private readonly Dictionary<Control, IPluginViewHandle> _views = [];
    private IPluginViewHandle? _recordView;
    private PartyKey? _recordViewSelection;
    private readonly Dictionary<Interfaces.Parties.PartyKey, MailPage> _mailViews = [];
    private Task? _stopTask;
    private CallerMatchDecision? _acceptedDecision;
    private bool _resourcesDisposed;
    private CallNotesSession? _notes;
    private string _lookupStatus = "";
    private int? _businessTraceConversation;
    internal event Action<CallDetailsPage>? ChooseRequested;
    internal event Action<CallDetailsPage>? TabTitleChanged;
    internal event Action<CallDetailsPage>? AssignmentAccepted;
    internal event Action<CallDetailsPage>? AssignmentCleared;
    private string? _tabOwnerName;

    internal string FormatTabTitle(string pattern)
    {
        var context = Context;
        var isContact = context?.Party.OwnerExternalId is not null;
        return CallTabTitlePattern.Format(pattern, Call, _tabOwnerName ?? (isContact ? null : context?.PartyName),
            context?.CompanyName, isContact ? context?.PartyName : null);
    }
    internal CallSnapshot Call => _scope!.Call;
    internal CallViewContext? Context => _scope?.Current;
    internal MailPage? ActiveMailView => tabs.SelectedPage?.Tag is CallViewContext mailContext
        && Context?.Party == mailContext.Party ? _mailViews.GetValueOrDefault(mailContext.Party) : null;
    internal bool HasUniqueIncomingMatch => _scope is not null && Call.Direction == CallDirection.Incoming
        && Context is not null && _acceptedDecision?.Kind == CallerMatchDecisionKind.Unique;
    internal Task PendingLoads => _pendingLoads;
    internal CallNotesSession Notes => _notes!;
    internal Task ToggleMicrophoneMuteAsync() => callControls.ToggleMicrophoneMuteAsync();
    internal bool HasUnsavedNotes => _notes?.HasUnsavedChanges == true;
    internal bool HasUnsavedChanges => _editingMasterData && masterEditor.HasUnsavedChanges
        || _recordView?.HasUnsavedChanges == true
        || _views.Values.Any(view => view.HasUnsavedChanges);
    public CallDetailsPage()
    {
        InitializeComponent();
        UiButtonSizing.Attach(this);
        DpiChangedAfterParent += Layout_Changed;
        HandleCreated += Layout_Changed;
        HandleDestroyed += (_, _) => _viewButtonLayoutQueued = false;
        FontChanged += Layout_Changed; SizeChanged += Layout_Changed;
        layout.SizeChanged += Layout_Changed;
        var appearance = LookAndFeel; appearance.StyleChanged += Layout_Changed;
        appearance.StyleChanged += ViewAppearance_Changed;
        Disposed += (_, _) =>
        {
            appearance.StyleChanged -= Layout_Changed;
            appearance.StyleChanged -= ViewAppearance_Changed;
        };
        RefreshViewButtons();
    }
    private bool _arranging;
    private void Layout_Changed(object? sender, EventArgs e)
    {
        if (_arranging || chooseButton is null || IsDisposed) return;
        _arranging = true;
        try
        {
            UiButtonSizing.Apply(chooseButton, reloadButton);
            QueueViewButtonLayout();
            AlignMasterEditor();
            UpdateDocumentsHeight();
            UpdateContentExtent();
        }
        finally { _arranging = false; }
    }
    internal void Bind(AppWorkspace workspace, CallSnapshot call)
    {
        _workspace = workspace; _scope = workspace.CallScopes.CreateForConversation(call);
        _choiceLine = (workspace.Telephony as ICallLineContextProvider)?.GetLineContext(call.Id);
        callControls.RecordingConsentRequired = () => workspace.Configuration.ConfirmManualRecordingConsent;
        callControls.Bind(workspace.Telephony, call);
        _notes = workspace.CallNotes.Create(call.Id);
        notesPanel.Bind(_notes);
        ShowCall();
    }

    internal async Task RestoreFromHistoryAsync(CallHistory history)
    {
        if (_scope is null || _stopTask is not null) return;
        var context = await _scope.RestoreAsync(history);
        if (IsDisposed || _stopping.IsCancellationRequested || context is null) return;
        var selected = history.Parties.Single(party => party.IsSelected);
        selectionLabel.Text = context.CompanyName + " · " + Role(context) + " " + context.PartyName;
        detailsLabel.Text = string.IsNullOrWhiteSpace(selected.Number) ? "" : "Nummer " + selected.Number;
        ShowCall();
        TabTitleChanged?.Invoke(this);
        if (_workspace?.CanUseBusinessDirectory == true) QueueLoad();
    }
    internal void ConfigureTabPersistence(AppUiState? state, bool restoreSaved)
    {
        _tabState = state;
        if (!restoreSaved) return;
        var saved = state?.ReadTab("CallDetails.View");
        var legacyTab = saved is null ? state?.ReadTab("CallDetails") : null;
        _pendingTab = saved ?? (legacyTab is null or "masterTab" ? state?.ReadTab("CallDetails.Business") : legacyTab)
            ?? PreferredCallView;
        if (_pendingTab == "notesTab")
        {
            _pendingTab = null;
            SelectCallTab(notesTab);
        }
    }

    private string PreferredCallView => _workspace?.Configuration.UserSettings.CustomerStartView switch
    {
        CustomerStartView.Orders => "orders",
        CustomerStartView.Purchases => "purchases",
        CustomerStartView.TopArticles => "top-items",
        CustomerStartView.OpenItems => "open-items",
        CustomerStartView.PaymentBehavior => "payment-behavior",
        CustomerStartView.RevenueTrend => "revenue-trend",
        CustomerStartView.Projects => "projects",
        CustomerStartView.Notes => "notesTab",
        CustomerStartView.Mail => "partyMail",
        _ => "masterTab"
    };

    private void AddContextTab(NavigationPage page)
    {
        tabs.Pages.Add(page);
        RefreshViewButtons();
        if (page.Name == _pendingTab)
        {
            _pendingTab = null;
            SelectCallTab(page);
        }
    }

    private void SelectCallTab(NavigationPage page)
    {
        _restoringCallTab = true;
        try { tabs.SelectedPage = page; }
        finally { _restoringCallTab = false; }
        LoadSelectedBusinessTab();
    }
    internal async Task ObserveAsync(CallSnapshot call)
    { if (_scope is not null && _stopTask is null) { await _scope.ObserveAsync(call); callControls.Observe(Call); ShowCall(); } }
    private void ShowCall()
    {
        if (_scope is null) return;
        callLabel.Text = "Anruf " + Call.StartedAtUtc.LocalDateTime.ToString("T") + " · "
            + (Call.RemoteAddress.Presentation == NumberPresentation.Withheld ? "Unterdrückte Nummer" : Call.RemoteAddress.OriginalValue ?? "Unbekannte Nummer")
            + " · " + (Call.State switch { CallState.Created => "Neu", CallState.Dialing => "Rufaufbau", CallState.Ringing => "Klingelt", CallState.Connected => "Verbunden", CallState.Held => "Gehalten", CallState.Ended => "Beendet", _ => "Fehlgeschlagen" });
        chooseButton.Visible = !_scope.IsEnded;
        reloadButton.Visible = Context is not null;
        reloadButton.Enabled = _workspace?.CanUseBusinessDirectory == true;
        UpdateChoiceControls();
    }

    internal void UpdateOpenAssociation(string lookupStatus)
    {
        if (IsDisposed) return;
        _lookupStatus = lookupStatus;
        if (Context is not null) return;
        selectionLabel.Text = string.IsNullOrWhiteSpace(lookupStatus) ? "Zuordnung offen" : "Zuordnung offen · " + lookupStatus;
    }

    internal async Task AcceptAsync(CallerMatchDecision decision, CancellationToken token)
    {
        if (_scope is null || _workspace is null || _stopTask is not null) return;
        var currentIndex = _workspace.PhoneSearch.GetStatus();
        if (currentIndex.Generation != decision.IndexGeneration || decision.Selection is not null
            && (currentIndex.State is not (PhoneSearchScopeState.Ready or PhoneSearchScopeState.Partial)
                || decision.Selection.Kind != CallerMatchSelectionKind.Manual && !currentIndex.IsComplete))
        { statusLabel.Text = "Suchstand geändert oder abgelaufen. Die Anrufauswahl wurde nicht übernommen; bitte erneut suchen."; return; }
        if (Context is { } current && current.Party != decision.Selection?.Party && HasUnsavedChanges)
        {
            var error = new UnsavedPluginChangesException();
            statusLabel.Text = error.Message;
            throw error;
        }
        var history = await _workspace.CallAssociations.SaveAsync(Call.Id, decision, token);
        if (_stopping.IsCancellationRequested) return;
        if (history.Parties.SingleOrDefault(party => party.IsSelected)?.Party != decision.Selection?.Party)
        {
            statusLabel.Text = "Die bereits gespeicherte manuelle Zuordnung bleibt erhalten. Bitte ausdrücklich erneut entscheiden."; return;
        }
        token.ThrowIfCancellationRequested();
        DisplayLookupChoices(decision);
        if (Context is { } unchanged && decision.Selection is { } retained && unchanged.Party == retained.Party)
        {
            if (_acceptedDecision?.Selection?.IsProvisional != retained.IsProvisional)
                statusLabel.Text = retained.IsProvisional ? "Vorläufige Zuordnung" : "Zuordnung bestätigt.";
            _acceptedDecision = decision;
            return;
        }
        var previousParty = Context?.Party;
        var context = await _scope.SelectAsync(decision);
        _acceptedDecision = decision;
        _tabOwnerName = null;
        TabTitleChanged?.Invoke(this);
        ShowCall();
        if (previousParty != context?.Party) CloseMasterEditor();
        foreach (var mail in tabs.Pages.OfType<NavigationPage>().Where(page => page.Tag is CallViewContext))
            mail.PageVisible = mail.Tag is CallViewContext saved && saved.Party == context?.Party;
        ResetBusinessNavigation();
        if (context is null)
        {
            if (previousParty is not null) AssignmentCleared?.Invoke(this);
            SetMasterDataLoading(false);
            UpdateOpenAssociation(_lookupStatus);
            detailsLabel.Text = "";
            ClearPartyRecord();
            statusLabel.Text = choiceEdit.Properties.DataSource is ChoiceRow[] { Length: > 0 }
                ? "Einen Treffer auswählen." : "";
            return;
        }
        selectionLabel.Text = context.CompanyName + " · " + Role(context) + " " + context.PartyName;
        if (_recordViewSelection != context.Party) ClearPartyRecord();
        var candidate = decision.Groups.SelectMany(group => group.Candidates).FirstOrDefault(hit => hit.Party == context.Party);
        var number = candidate?.OwnerNumber ?? candidate?.Number;
        if (_recordView is null) detailsLabel.Text = string.IsNullOrWhiteSpace(number) ? "" : "Nummer " + number;
        _pendingTab = previousParty is null ? PreferredCallView : null;
        if (_pendingTab == "notesTab")
        {
            _pendingTab = null;
            SelectCallTab(notesTab);
        }
        else SelectCallTab(masterTab);
        AssignmentAccepted?.Invoke(this);
        QueueLoad();
    }
    private void QueueLoad()
    {
        if (_scope?.Current is not { } context || _stopTask is not null) return;
        if (_loadingContext == context && _currentLoad is { IsCompleted: false }) return;
        _loadingContext = context;
        _businessViewsLoading = false;
        SetMasterDataLoading(true);
        _currentLoad = LoadAsync();
        TrackLoad(_currentLoad);
    }

    private void TrackLoad(Task task)
    {
        _loads.RemoveAll(previous => previous.IsCompletedSuccessfully);
        _loads.Add(task);
        _pendingLoads = Task.WhenAll(_loads.ToArray());
    }
    private async Task LoadAsync()
    {
        var workspace = _workspace!;
        using var operation = _scope!.BeginOperation(_stopping.Token);
        var context = operation.Context;
        var businessLoads = Task.CompletedTask;
        var mailLoad = Task.CompletedTask;
        try
        {
            var plugin = await workspace.GetPluginAsync(operation.CancellationToken);
            var hasRecordView = plugin.Views.Any(view => view.ProvidesPartyRecordView);
            var record = hasRecordView ? await LoadPartyRecordAsync(operation, plugin.SupportsMasterDataEditing) : null;
            if (hasRecordView && record is null) return;
            var party = record?.SelectedParty ?? await Task.Run(() => workspace.Directory.GetPartyAsync(context.Party, operation.CancellationToken), operation.CancellationToken);
            if (party is not null && party.Key != context.Party) throw new InvalidOperationException("Unexpected source identity.");
            var owner = record?.Owner ?? party;
            if (record is null && party is not null && context.Party.OwnerExternalId is { } ownerId)
            {
                var kind = context.Party.Kind == PartyKind.CustomerContact ? PartyKind.Customer : PartyKind.Supplier;
                var ownerKey = new PartyKey(context.Party.Company, kind, ownerId);
                try { owner = await workspace.Directory.GetPartyAsync(ownerKey, operation.CancellationToken); }
                catch (Exception error) when (error is not OperationCanceledException) { owner = null; }
                if (owner?.Key != ownerKey) owner = null;
            }
            if (!await operation.PublishAsync(workspace.Dispatcher, () =>
            {
                var contact = context.Party.OwnerExternalId is not null;
                _tabOwnerName = owner?.DisplayName;
                if (contact)
                    selectionLabel.Text = context.CompanyName + " · " + (owner is null ? "" : owner.DisplayName + " · ") + context.PartyName;
                else if (owner is not null)
                    selectionLabel.Text = context.CompanyName + " · " + owner.DisplayName;
                TabTitleChanged?.Invoke(this);
                if (!hasRecordView) ShowMasterPreview(owner);
                if (owner is null)
                {
                    ResetBusinessNavigation();
                    statusLabel.Text = "Stammdaten konnten nicht geladen werden.";
                }
            }) || party is null) return;

            if (owner is not null)
            {
                if (!await operation.PublishAsync(workspace.Dispatcher, () =>
                {
                    ShowBusinessNavigation(owner.Key, plugin.Views);
                    statusLabel.Text = _acceptedDecision?.Selection?.IsProvisional == true ? "Vorläufige Zuordnung" : "";
                })) return;
                if (!hasRecordView && plugin.SupportsMasterDataEditing && workspace.PartyMasterData is { } access
                    && workspace.CanUseBusinessDirectory)
                    await OpenMasterEditorAsync(operation, access, owner.Key);
                if (!await operation.PublishAsync(workspace.Dispatcher, () =>
                {
                    _businessViewsLoading = true;
                    SetMasterDataLoading(false);
                    businessLoads = PreloadBusinessViews(owner.Key);
                })) return;
            }
            else if (!IsDisposed && _loadingContext == context) SetMasterDataLoading(false);
            if (workspace.Mail is not null)
            {
                MailPage? mail = null;
                if (await operation.PublishAsync(workspace.Dispatcher, () =>
                {
                    if (_mailViews.ContainsKey(party.Key)) return;
                    mail = new MailPage { Dock = DockStyle.Fill };
                    mail.Bind(workspace.Mail.ForParty(party), null); mail.ConfigureMailActions(workspace.Mail, false);
                    mail.ConfigureFilterTabPersistence(_tabState, "CallDetails.MailFilter");
                    var mailTab = new NavigationPage { Name = "partyMail", Caption = context.CompanyName + " · " + context.PartyName + " · E-Mails", Tag = context };
                    mailTab.Controls.Add(mail); AddContextTab(mailTab); _mailViews.Add(party.Key, mail);
                }) && mail is not null) mailLoad = mail.ReloadAsync();
            }
            try
            {
                await businessLoads;
                if (owner is not null)
                    await operation.PublishAsync(workspace.Dispatcher, () =>
                    {
                        _businessViewsLoading = false;
                        RefreshViewLoadProgress();
                        if (record is not null) ReportRecordDisplayed("master-data");
                    });
            }
            finally { await mailLoad; }
        }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            try
            {
                await operation.PublishAsync(workspace.Dispatcher, () =>
                {
                    statusLabel.Text = PageOperation.Describe(exception);
                    if (_recordView is null)
                    {
                        detailsLabel.Text = "Stammdaten konnten nicht geladen werden.";
                        detailsLabel.Visible = true;
                    }
                });
            }
            catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested) { }
        }
        finally
        {
            if (!IsDisposed && _loadingContext == context)
            {
                _businessViewsLoading = false;
                SetMasterDataLoading(false);
            }
        }
    }

    private void SetMasterDataLoading(bool loading)
    {
        _masterDataLoading = loading;
        RefreshViewLoadProgress();
    }

    private void RefreshViewLoadProgress()
    {
        if (viewLoadProgress is null || IsDisposed) return;
        var selected = tabs.SelectedPage;
        var message = "";
        var loadingDocuments = false;
        if (Context is { } context)
        {
            var loadingRecord = _loadingContext == context && (_masterDataLoading || _businessViewsLoading);
            loadingDocuments = !loadingRecord && documentsSection.Expanded && _activeDocumentsHost is { } documents
                && _activeBusinessLoads.Contains((documents, context.Revision));
            if (loadingRecord)
                message = _masterDataLoading ? "Stammdaten werden geladen" : "Fachbereiche werden geladen";
            else if (selected is not null && _activeBusinessLoads.Contains((selected, context.Revision)))
                message = "Ansicht „" + selected.Caption + "“ wird geladen";
        }
        documentsLoadingLayout.Visible = loadingDocuments;
        if (loadingDocuments) documentsLoadingLayout.BringToFront();
        var loading = message.Length > 0;
        viewLoadingLabel.Text = message;
        viewLoadProgress.AccessibleName = message;
        if (_showingViewLoadProgress == loading) return;
        _showingViewLoadProgress = loading;
        if (loading)
        {
            viewLoadingLayout.Show();
            tabs.Enabled = false;
        }
        else
        {
            // Keep the frame laid out behind the spinner and finish enabling it before uncovering it.
            tabs.Enabled = true;
            tabs.SelectedPage?.PerformLayout();
            viewLoadingLayout.Hide();
            tabs.Refresh();
        }
    }

    private void ReportRecordDisplayed(string id)
    {
        if (_workspace?.BusinessCacheTrace is not { } trace) return;
        _businessTraceConversation ??= trace.NextConversation();
        trace.ReportView(_businessTraceConversation.Value, id, BusinessViewTraceState.Displayed);
    }

    private async Task LoadBusinessViewAsync(ICallViewOperation operation, Control page, PartyKey owner, string id, bool refresh)
    {
        var workspace = _workspace!;
        var trace = workspace.BusinessCacheTrace;
        if (trace is not null) _businessTraceConversation ??= trace.NextConversation();
        var conversation = _businessTraceConversation.GetValueOrDefault();
        var traceState = BusinessViewTraceState.Cancelled;
        trace?.ReportView(conversation, id, BusinessViewTraceState.Requested);
        IPluginViewHandle? handle = null;
        IPluginViewHandle? replaced = null;
        var progressKey = (page, operation.Context.Revision);
        try
        {
            if (!await operation.PublishAsync(workspace.Dispatcher, () =>
            {
                foreach (var previous in page.Controls.Cast<Control>()
                    .OfType<LabelControl>().ToArray()) previous.Dispose();
                _activeBusinessLoads.Add(progressKey);
                RefreshViewLoadProgress();
            })) return;
            if (id == "documents") await Task.Yield();
            handle = refresh ? await workspace.Views.RefreshAsync(id, owner, operation.CancellationToken)
                : await workspace.Views.OpenAsync(id, owner, operation.CancellationToken);
            var transferred = false;
            if (await operation.PublishAsync(workspace.Dispatcher, () =>
            {
                var previous = _views.GetValueOrDefault(page);
                if (previous is not null && (!refresh || previous.HasUnsavedChanges)) return;
                var view = handle.View;
                UiButtonSizing.Attach(view, useNativeHeight: true);
                page.SuspendLayout();
                try
                {
                    view.Visible = false;
                    view.Dock = DockStyle.Fill;
                    page.Controls.Add(view);
                    if (view is PartyOrderPage orders && _tabState is { } state)
                        orders.AttachLayout(state.Restore, state.Save);
                    if (view is PartyTopArticlesPage articles && _tabState is { } articleState)
                        articles.AttachLayout(articleState.Restore, articleState.Save);
                    if (page.Name == "projects" && view is PartyBusinessListPage projects && _tabState is { } projectState)
                        projects.AttachLayout(projectState.Restore, projectState.Save);
                    if (view is PartyOpenItemsPage openItems && _tabState is { } openItemState)
                        openItems.AttachLayout(openItemState.Restore, openItemState.Save);
                    if (view is PartyPaymentBehaviorPage payments && _tabState is { } paymentState)
                        payments.AttachLayout(paymentState.Restore, paymentState.Save);
                    if (view is PartyRevenueTrendPage revenue && _tabState is { } revenueState)
                        revenue.AttachLayout(revenueState.Restore, revenueState.Save);
                    if (workspace.Configuration.UserSettings.ShowCustomerListSearch)
                        ShowBusinessListSearch(view);
                    view.Visible = true;
                    _views[page] = handle;
                    if (previous is not null)
                    {
                        page.Controls.Remove(previous.View);
                        replaced = previous;
                    }
                    transferred = true;
                }
                finally { page.ResumeLayout(); }
                if (page.Visible) page.Invalidate(invalidateChildren: true);
            }) && transferred)
            {
                handle = null;
                traceState = BusinessViewTraceState.Displayed;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            traceState = BusinessViewTraceState.Failed;
            await operation.PublishAsync(workspace.Dispatcher, () =>
            {
                if (!_views.ContainsKey(page))
                    ShowBusinessMessage(page, "Fachansicht konnte nicht geladen werden. " + PageOperation.Describe(error)
                        + " Zum Wiederholen „Neu laden“ wählen.");
                else if (refresh)
                    statusLabel.Text = PageOperation.Describe(error);
            });
        }
        finally
        {
            if (_activeBusinessLoads.Remove(progressKey)) RefreshViewLoadProgress();
            trace?.ReportView(conversation, id, traceState);
            if (handle is not null) await handle.DisposeAsync();
            if (replaced is not null) await replaced.DisposeAsync();
        }
    }
    internal Task StopAsync() => _stopTask ??= StopCoreAsync();
    private async Task StopCoreAsync()
    {
        await _stopping.CancelAsync();
        await callControls.StopAsync();
        if (_notes is not null) await _notes.StopAsync();
        if (_scope is not null) await _scope.DisposeAsync();
        await Task.WhenAll(_mailViews.Values.Select(page => page.StopAsync()));
        await Task.WhenAll(_loads.ToArray());
        if (_recordView is { } recordView) await recordView.DisposeAsync();
        _recordView = null;
        _businessLoads.Clear();
        _activeBusinessLoads.Clear();
        _mailViews.Clear();
        foreach (var handle in _views.Values) await handle.DisposeAsync();
        _views.Clear();
    }
    private void Choose_Click(object? sender, EventArgs e) => ChooseRequested?.Invoke(this);
    private static string Role(CallViewContext context) => context.Party.Kind switch
    { Interfaces.Parties.PartyKind.Customer => "Kunde", Interfaces.Parties.PartyKind.Supplier => "Lieferant", Interfaces.Parties.PartyKind.CustomerContact => "Kundenkontakt", _ => "Lieferantenkontakt" };
    private void Reload_Click(object? sender, EventArgs e) => _ = RefreshDataAsync();

    internal async Task RefreshDataAsync()
    {
        if (_stopTask is not null || _workspace is null) return;
        if (tabs.SelectedPage == notesTab) { await notesPanel.RefreshDataAsync(); return; }
        if (ActiveMailView is { } mail) { await mail.ReloadAsync(); return; }
        if (!_workspace.CanUseBusinessDirectory) return;
        if (tabs.SelectedPage == masterTab)
        {
            var context = Context;
            if (masterEditor.HasUnsavedChanges || _recordView?.HasUnsavedChanges == true)
            {
                statusLabel.Text = "Stammdaten aktualisieren, sobald die Änderungen gespeichert oder verworfen sind.";
                return;
            }
            QueueLoad();
            if (_currentLoad is not null) await _currentLoad;
            if (Context == context && tabs.SelectedPage == masterTab && documentsSection.Expanded
                && _businessOwner is { } owner && _activeDocumentsHost is { } documents)
                await QueueBusinessView(documents, owner, "documents", refresh: true);
            return;
        }
        if (tabs.SelectedPage is NavigationPage page && _businessOwner is { } party
            && _businessPages.GetValueOrDefault((party, page.Name)) == page)
            await QueueBusinessView(page, party, page.Name, refresh: true);
    }
    private void DisposePage()
    {
        if (_resourcesDisposed) return;
        _resourcesDisposed = true; _stopping.Cancel(); _stopping.Dispose();
        _notes?.Dispose();
    }
}
