using System.Text.Json;
using DevExpress.XtraBars.Docking2010.Views;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Automation;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App;

public partial class MainForm
{
#if WAWI_APP_TEST_HOOKS
    internal object AutomationDiagnostics() => new
    {
        Documents = _documents.Count + _pluginPages.Count,
        PartyViews = _automationParties.Count(item => _pluginPages.ContainsKey(item.Value)),
        GlobalCompanySelected = _workspace?.Companies.Current.Company is not null,
        FocusedHistoryCall = tabbedView.ActiveDocument?.Control?.Controls.OfType<HistoryPage>().FirstOrDefault()?.FocusedCallId,
        ActivePartyView = _automationParties.Where(item => item.Value == tabbedView.ActiveDocument)
            .Select(item => new
            {
                Id = item.Key.View == "master-data" ? "plugin:master-data" : item.Key.View,
                Company = item.Key.Party.Company.ExternalId,
                Role = item.Key.Party.Kind.ToString(),
                Type = GetActiveDocumentView()?.GetType().Name,
                DisplayedRole = (GetActiveDocumentView() as PartySearchPage)?.DisplayedParty?.Kind.ToString(),
                DisplayedCompany = (GetActiveDocumentView() as PartySearchPage)?.DisplayedParty?.Company.ExternalId
            }).FirstOrDefault(),
        ActiveOrderRows = GetActiveDocumentView() switch
        {
            PartyOrderPage orders => ReadOrderGridDiagnostics(orders),
            PartyTopArticlesPage articles when articles.Controls.Find("quantityPage", true).FirstOrDefault() is PartyOrderPage quantities
                => ReadOrderGridDiagnostics(quantities),
            _ => null
        },
        ActiveBusinessList = GetActiveDocumentView() is PartyBusinessListPage list ? new
        {
            Count = ((DevExpress.XtraGrid.Views.Grid.GridView)((DevExpress.XtraGrid.GridControl)list.Controls
                .Find("businessListGrid", true).Single()).MainView).DataRowCount,
            Status = list.Controls.Find("businessListStatus", true).Single().Text
        } : null,
        OwnedViews = OwnedForms.Concat(_phoneWindows).Where(form => !form.IsDisposed).Select(form => form.GetType().Name).ToArray(),
        VisibleOwnedViews = OwnedForms.Concat(_phoneWindows).Where(form => !form.IsDisposed && form.Visible).Select(form => form.GetType().Name).ToArray(),
        ModalViews = OwnedForms.Where(form => form is { Modal: true, Visible: true }).Select(form => form.GetType().Name).ToArray()
    };

    private static object ReadOrderGridDiagnostics(PartyOrderPage page)
    {
        var master = GridViewOf("masterGrid");
        var detail = GridViewOf("detailGrid");
        var articlesFirst = master.Columns["ArticleNumber"] is not null;
        var positions = page.ReadFocusedOrderPositions();
        return new
        {
            MasterCount = master.DataRowCount,
            DetailCount = articlesFirst ? detail.DataRowCount : positions.Count,
            FirstMaster = master.GetRowCellValue(0, articlesFirst ? "ArticleNumber" : "Number"),
            FirstDetail = articlesFirst ? detail.GetRowCellValue(0, "Number") : positions.FirstOrDefault()?.ArticleNumber,
            FirstArticleQuantity = articlesFirst ? master.GetRowCellValue(0, "Quantity") : null
        };

        DevExpress.XtraGrid.Views.Grid.GridView GridViewOf(string name) =>
            (DevExpress.XtraGrid.Views.Grid.GridView)((DevExpress.XtraGrid.GridControl)page.Controls.Find(name, true).Single()).MainView;
    }

#endif
    private readonly Dictionary<(PartyKey Party, string View), BaseDocument> _automationParties = [];
    private readonly Dictionary<FrmDial, (Interfaces.Companies.CompanyKey Company, string Number)> _automationDials = [];

    internal async Task PresentAutomationAsync(PresentationRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_closing || _workspace is null) throw new AutomationFault(AutomationFailure.Stopping);
        if (request.ActivateOnly) { RestoreFromTray(); return; }
        var id = request.ViewId;
#if WAWI_APP_TEST_HOOKS
        if (id == "window-screenshot")
        {
            if (request.Company is not null || request.Party is not null || request.ContextJson is not ("" or "{}"))
                throw new AutomationFault(AutomationFailure.InvalidArgument);
            try
            {
                var window = FindModalWindow() ?? this;
                var folder = System.IO.Path.Combine(_workspace.Paths.RootDirectory, "screenshots");
                System.IO.Directory.CreateDirectory(folder);
                var file = System.IO.Path.Combine(folder, $"window-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.png");
                using var screenshot = Diagnostics.UiAudit.Capture(window);
                using var output = new System.IO.FileStream(file, System.IO.FileMode.CreateNew, System.IO.FileAccess.Write);
                screenshot.Save(output, System.Drawing.Imaging.ImageFormat.Png);
            }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
            {
                throw new AutomationFault(AutomationFailure.ProviderUnavailable);
            }
            return;
        }
#endif
        var settings = id is "settings" or "plugin" or "number-diagnostics" || id.StartsWith("settings-", StringComparison.Ordinal);
        var modal = FindModalWindow();
        if (modal is not null)
        {
            if (settings && modal is FrmSettings existingSettings) { existingSettings.SelectAutomationTab(id); existingSettings.Activate(); return; }
            if (id == "database" && modal is FrmDatabaseSetup) { modal.Activate(); return; }
            if (id == "home") { modal.Activate(); return; }
            throw new AutomationFault(AutomationFailure.Busy);
        }
        if (request.Party is { } party)
        {
            if (!_workspace.CanUseBusinessDirectory) throw new AutomationFault(AutomationFailure.AccessDenied);
            await OpenAutomationPartyAsync(party, request.Number ?? "", id.StartsWith("plugin:", StringComparison.Ordinal) ? id[7..] : null, token);
            return;
        }
        if (id.StartsWith("plugin:", StringComparison.Ordinal) || id is "customer" or "supplier") throw new AutomationFault(AutomationFailure.InvalidArgument);
        if (settings)
        {
            if (_settingsDialog is not null) throw new AutomationFault(AutomationFailure.Busy);
            var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var presentation = ShowSettingsAsync(id, () => shown.TrySetResult(), token);
            await Task.WhenAny(shown.Task, presentation).WaitAsync(token);
            if (!shown.Task.IsCompleted)
                throw new AutomationFault(_closing ? AutomationFailure.Stopping : AutomationFailure.ProviderUnavailable);
            return;
        }
        if (id == "database")
        {
            if (_databaseBusy || _operation?.IsRunning == true) throw new AutomationFault(AutomationFailure.Busy);
            await ShowAutomationModalAsync(CreateDatabaseSetupDialog); return;
        }
        if (id == "recording-inventory")
        {
            if (_workspace.RecordingInventory is null) throw new AutomationFault(AutomationFailure.NotSupported);
            await ShowAutomationModalAsync(CreateRecordingInventoryDialog);
            return;
        }
        if (id == "announcements")
        {
            if (_workspace.AnnouncementAudio is null || _workspace.AnnouncementSpeech is null
                || _workspace.AudioFiles is null || _audioDevices is null)
                throw new AutomationFault(AutomationFailure.NotSupported);
            await ShowAutomationModalAsync(CreateAnnouncementsDialog);
            return;
        }
        if (id is "audio-convert" or "audio-mix")
        {
            if (_workspace.AudioFiles is null) throw new AutomationFault(AutomationFailure.NotSupported);
            await ShowAutomationModalAsync(id == "audio-convert" ? CreateAudioConvertDialog : CreateAudioMixDialog);
            return;
        }
        if (id == "log") { outputDock.Show(); return; }
        if (id == "parties")
        {
            if (!_workspace.CanUseBusinessDirectory) throw new AutomationFault(AutomationFailure.AccessDenied);
            if (!_selectionTask.IsCompleted) throw new AutomationFault(AutomationFailure.Busy);
            _selectionTask = OpenPartyWorkspaceAsync(); await _selectionTask;
            if (!_documents.ContainsKey("parties")) throw new AutomationFault(AutomationFailure.ProviderUnavailable);
            return;
        }
        if (id == "caller")
        {
            if (!_workspace.CanUseBusinessDirectory) throw new AutomationFault(AutomationFailure.AccessDenied);
            using var json = JsonDocument.Parse(request.ContextJson.Length == 0 ? "{}" : request.ContextJson);
            if (json.RootElement.TryGetProperty("callId", out var value))
            {
                if (!Guid.TryParseExact(value.GetString(), "D", out var callId) || callId == Guid.Empty) throw new AutomationFault(AutomationFailure.InvalidArgument);
                if (!_callPages.TryGetValue(callId, out var active)) throw new AutomationFault(AutomationFailure.NotSupported);
                await OpenCallLookupAsync(active.Page, false);
            }
            else OpenCallerLookup();
            return;
        }
        if (id == "dial")
        {
            if (!_workspace.CanUseBusinessDirectory || request.Company is null) throw new AutomationFault(AutomationFailure.InvalidArgument);
            var number = request.Number ?? "";
            var existing = PhoneWindows<FrmDial>().FirstOrDefault();
            if (existing is not null)
            {
                if (!_automationDials.TryGetValue(existing, out var context) || context.Company != request.Company || context.Number != number) throw new AutomationFault(AutomationFailure.Busy);
                if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
                existing.Show(); existing.Activate(); return;
            }
            var dial = new FrmDial(_workspace.Directory, _workspace.Telephony!, request.Company);
            dial.ConfigurePhoneSearch(_workspace.PartySearch, _state);
            dial.ConfigureRecentNumbers(_workspace, _state);
            _state?.AttachWindow(dial, "FrmDial"); dial.SetAutomationNumber(number);
            _automationDials.Add(dial, (request.Company, number));
            dial.FormClosed += (_, _) => _automationDials.Remove(dial);
            TrackPhoneWindow(dial);
            dial.Show(); return;
        }
        if (id is "call" or "history-call")
        {
            using var json = JsonDocument.Parse(request.ContextJson.Length == 0 ? "{}" : request.ContextJson);
            if (!json.RootElement.TryGetProperty("callId", out var value) || !Guid.TryParseExact(value.GetString(), "D", out var callId) || callId == Guid.Empty) throw new AutomationFault(AutomationFailure.InvalidArgument);
            var historyCompany = id == "history-call" ? request.Company ?? throw new AutomationFault(AutomationFailure.AccessDenied) : null;
            if (historyCompany is null && _callPages.TryGetValue(callId, out var active))
            {
                if (active.Document is { } assigned) ActivateDocument(assigned);
                else Navigate("history");
                return;
            }
            var key = historyCompany is null ? "call:" + callId.ToString("D")
                : "history-call:" + JsonSerializer.Serialize(historyCompany) + ":" + callId.ToString("D");
            if (_documents.TryGetValue(key, out var existing)) { ActivateDocument(existing); return; }
            var page = new HistoryPage(); page.Bind(_workspace, _state);
            try
            {
                if (historyCompany is null) await page.ShowCallAsync(callId, token);
                else await page.ShowScopedCallAsync(callId, historyCompany, token);
            }
            catch (AutomationCallNotFoundException) { page.Dispose(); throw new AutomationFault(AutomationFailure.NotFound); }
            catch { await page.StopAsync(); page.Dispose(); throw; }
            var host = new Panel { Dock = DockStyle.Fill }; page.Dock = DockStyle.Fill; host.Controls.Add(page);
            var document = tabbedView.AddDocument(host); document.Caption = "Gesprächsdetails";
            _documents.Add(key, document); ActivateDocument(document); return;
        }
        if (id is not ("home" or "history" or "help" or "about")) throw new AutomationFault(AutomationFailure.NotSupported);
        Navigate(id);
    }

    private async Task OpenAutomationPartyAsync(PartyKey party, string number, string? pluginView, CancellationToken token)
    {
        var sourcePlugin = (_workspace!.Plugins as Interfaces.Plugins.IProductPluginSelection)?.ActivePluginId;
        PluginViewDescriptor? descriptor = null;
        if (pluginView is not null)
        {
            var plugin = await _workspace.GetPluginAsync(token);
            descriptor = plugin.Views.FirstOrDefault(view => view.Id == pluginView)
                ?? throw new AutomationFault(AutomationFailure.NotSupported);
            if (descriptor.OwnerKind is { } supportedRole && supportedRole != party.Kind)
                throw new AutomationFault(AutomationFailure.NotSupported);
        }
        token.ThrowIfCancellationRequested();
        if (_closing || !_workspace.CanUseBusinessDirectory || sourcePlugin != (_workspace.Plugins as Interfaces.Plugins.IProductPluginSelection)?.ActivePluginId)
            throw new AutomationFault(AutomationFailure.NotReady);

        var opensPartyRecord = descriptor is null || descriptor.OpensPartyRecord;
        var key = (party, opensPartyRecord ? "master-data" : "plugin:" + pluginView);
        if (_automationParties.TryGetValue(key, out var existing) && _pluginPages.TryGetValue(existing, out var existingHandle)
            && (existingHandle.View is not PartySearchPage existingPage || existingPage.DisplayedParty == party))
        { ActivateDocument(existing); return; }
        IPluginViewHandle handle;
        if (opensPartyRecord)
        {
            if (_partyWorkspaces is null) throw new AutomationFault(AutomationFailure.NotSupported);
            handle = await _partyWorkspaces.OpenAsync(token);
            try
            {
                if (handle.View is not PartySearchPage page) throw new AutomationFault(AutomationFailure.NotSupported);
                await page.ShowRecordAsync(party, number, token);
            }
            catch { await handle.DisposeAsync(); throw; }
        }
        else
        {
            using var loading = pluginView is "orders" or "top-items" or "purchases" or "projects" ? LoadingIndicator.Show(this) : null;
            handle = await _workspace.Views.OpenAsync(pluginView!, party, token);
        }
        try
        {
            token.ThrowIfCancellationRequested();
            if (_closing || !_workspace.CanUseBusinessDirectory || sourcePlugin != (_workspace.Plugins as Interfaces.Plugins.IProductPluginSelection)?.ActivePluginId
                || handle.View.IsDisposed) throw new AutomationFault(AutomationFailure.NotReady);
            if (handle.View is PartyOrderPage orders && _state is { } state) orders.AttachLayout(state.Restore, state.Save);
            if (handle.View is PartyTopArticlesPage articles && _state is { } articleState) articles.AttachLayout(articleState.Restore, articleState.Save);
            if (handle.View is PartyBusinessListPage list && _state is { } listState) list.AttachLayout(listState.Restore, listState.Save);
            if (handle.View is PartyOpenItemsPage openItems && _state is { } openItemState) openItems.AttachLayout(openItemState.Restore, openItemState.Save);
            if (handle.View is PartyPaymentBehaviorPage payments && _state is { } paymentState) payments.AttachLayout(paymentState.Restore, paymentState.Save);
            if (handle.View is PartyRevenueTrendPage revenue && _state is { } revenueState) revenue.AttachLayout(revenueState.Restore, revenueState.Save);
            var host = new Panel { Dock = DockStyle.Fill }; handle.View.Dock = DockStyle.Fill; host.Controls.Add(handle.View);
            var document = tabbedView.AddDocument(host);
            document.Caption = (party.Kind == PartyKind.Customer ? "Kunde " : "Lieferant ") + number;
            if (descriptor is not null) document.Caption = descriptor.DisplayName + " · " + document.Caption;
            _pluginPages.Add(document, handle);
            if (!opensPartyRecord) _partyRefreshTargets.Add(document, (party, pluginView!));
            _automationParties[key] = document;
            ActivateDocument(document);
        }
        catch { await handle.DisposeAsync(); throw; }
    }

    private Task ShowAutomationModalAsync(Func<Form> factory, Action<Form>? closed = null)
    {
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        BeginInvoke(new Action(() =>
        {
            if (_closing)
            {
                shown.TrySetException(new AutomationFault(AutomationFailure.Stopping));
                return;
            }
            if (FindModalWindow() is not null)
            {
                shown.TrySetException(new AutomationFault(AutomationFailure.Busy));
                return;
            }
            try
            {
                using var waiting = new UiWaitCursor(this);
                using var dialog = factory();
                dialog.Shown += (_, _) => shown.TrySetResult();
                dialog.ShowDialog(this); closed?.Invoke(dialog);
            }
            catch (Exception)
            {
                if (!shown.TrySetException(new AutomationFault(AutomationFailure.ProviderUnavailable)))
                    AppendOutput("Der Dialog konnte nicht vollständig abgeschlossen werden. Bitte Einstellungen und Verbindungen prüfen.");
            }
            finally { if (!shown.Task.IsCompleted) shown.TrySetException(new AutomationFault(AutomationFailure.ProviderUnavailable)); }
        }));
        return shown.Task;
    }
}
