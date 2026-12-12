using DevExpress.XtraBars.Docking2010.Views;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App;

public partial class MainForm
{
    private readonly Dictionary<BaseDocument, (PartyKey Party, string ViewId)> _partyRefreshTargets = [];
    private readonly HashSet<Control> _refreshingViews = [];

    private async Task RefreshActiveViewAsync()
    {
        if (GetActiveDocumentView() is not { } view || !_refreshingViews.Add(view)) return;
        try
        {
            switch (view)
            {
                case HistoryPage history: await history.LoadAsync(); break;
                case CallDetailsPage call: await call.RefreshDataAsync(); break;
                case PartySearchPage parties: await parties.RefreshDataAsync(); break;
                case HomeDashboard dashboard: dashboard.RefreshStatus(); break;
                default:
                    if ((tabbedView.ActiveDocument ?? _lastDocument) is { } document)
                        await RefreshPartyDocumentAsync(document);
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!_closing && !IsDisposed) AppendOutput(PageOperation.Describe(error)); }
        finally { _refreshingViews.Remove(view); }
    }

    private async Task RefreshPartyDocumentAsync(BaseDocument document)
    {
        if (_workspace?.CanUseBusinessDirectory != true
            || !_partyRefreshTargets.TryGetValue(document, out var target)
            || !_pluginPages.TryGetValue(document, out var previous)
            || document.Control is not Panel host) return;
        if (previous.HasUnsavedChanges)
        {
            AppendOutput("Bitte Änderungen vor dem Aktualisieren speichern oder verwerfen.");
            return;
        }

        var token = _partyOpening.Token;
        using var waiting = new UiWaitCursor(host);
        var replacement = await _workspace.Views.RefreshAsync(target.ViewId, target.Party, token);
        var published = false;
        try
        {
            if (token.IsCancellationRequested || _closing || host.IsDisposed
                || _pluginPages.GetValueOrDefault(document) != previous || previous.HasUnsavedChanges) return;
            var view = replacement.View;
            view.Dock = DockStyle.Fill;
            if (_state is { } state)
            {
                switch (view)
                {
                    case PartyOrderPage orders: orders.AttachLayout(state.Restore, state.Save); break;
                    case PartyTopArticlesPage articles: articles.AttachLayout(state.Restore, state.Save); break;
                    case PartyBusinessListPage list: list.AttachLayout(state.Restore, state.Save); break;
                    case PartyOpenItemsPage items: items.AttachLayout(state.Restore, state.Save); break;
                    case PartyPaymentBehaviorPage payments: payments.AttachLayout(state.Restore, state.Save); break;
                    case PartyRevenueTrendPage revenue: revenue.AttachLayout(state.Restore, state.Save); break;
                }
            }
            host.SuspendLayout();
            try
            {
                host.Controls.Add(view);
                host.Controls.Remove(previous.View);
                _pluginPages[document] = replacement;
                published = true;
            }
            finally { host.ResumeLayout(); }
        }
        finally { await (published ? previous : replacement).DisposeAsync(); }
    }
}
