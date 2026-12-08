using DevExpress.XtraEditors;
using DevExpress.XtraBars.Navigation;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Views;

public partial class CallDetailsPage
{
    private static readonly string[] BusinessOrder =
        ["orders", "purchases", "subscriptions", "top-items", "open-items", "payment-behavior", "revenue-trend", "projects"];

    private static int BusinessViewOrder(string id)
    {
        var index = Array.IndexOf(BusinessOrder, id);
        return index < 0 ? BusinessOrder.Length : index;
    }
    private readonly Dictionary<(PartyKey Owner, string Id), NavigationPage> _businessPages = [];
    private readonly Dictionary<(Control Page, long Revision), Task> _businessLoads = [];
    private readonly HashSet<(Control Page, long Revision)> _activeBusinessLoads = [];
    private readonly Dictionary<PartyKey, Panel> _documentHosts = [];
    private readonly HashSet<PartyKey> _openDocuments = [];
    private PartyKey? _businessOwner;
    private CallViewContext? _businessContext;
    private NavigationPage? _topArticlesPage;
    private bool ShowTopArticles => _workspace?.Configuration.UserSettings.ShowTopArticles ?? true;

    internal void RefreshTopArticlesVisibility()
    {
        if (_topArticlesPage is not { } page || page.PageVisible == ShowTopArticles) return;
        if (!ShowTopArticles && tabs.SelectedPage == page) SelectCallTab(masterTab);
        page.PageVisible = ShowTopArticles;
        RefreshViewButtons();
        RefreshViewLoadProgress();
    }

    private void ResetBusinessNavigation()
    {
        _businessOwner = null;
        _businessContext = null;
        _topArticlesPage = null;
        documentsLayout.Visible = false;
        _restoringCallTab = true;
        try
        {
            foreach (var page in _businessPages.Values) page.PageVisible = false;
        }
        finally { _restoringCallTab = false; }
        RefreshViewButtons();
        RefreshViewLoadProgress();
    }

    private Task ShowBusinessNavigation(PartyKey owner, IEnumerable<PluginViewDescriptor> descriptors)
    {
        if (_businessOwner != owner) ResetBusinessNavigation();
        _businessOwner = owner;
        _businessContext = Context;
        var supported = descriptors.Where(view => !view.IsPlaceholder
            && (view.OwnerKind is null || view.OwnerKind == owner.Kind)
            && (view.Id != "subscriptions" || _workspace?.Configuration.UserSettings.ShowSubscriptionTemplates == true)).ToArray();
        var available = supported.Where(view => view.Id is not ("master-data" or "documents")
            && (view.Id != "purchases" || owner.Kind == PartyKind.Supplier))
            .OrderBy(view => BusinessViewOrder(view.Id)).ToArray();

        _restoringCallTab = true;
        tabs.SuspendLayout();
        try
        {
            _topArticlesPage = null;
            foreach (var (key, page) in _businessPages)
                if (key.Owner == owner && !available.Any(view => view.Id == key.Id)) page.PageVisible = false;
            foreach (var descriptor in available)
            {
                var key = (owner, descriptor.Id);
                if (!_businessPages.TryGetValue(key, out var page))
                {
                    var caption = descriptor.Id == "orders"
                        ? owner.Kind == PartyKind.Supplier ? "Bestellungen" : "Aufträge"
                        : descriptor.DisplayName;
                    page = new NavigationPage
                    {
                        Name = descriptor.Id, Caption = caption,
                        PageVisible = descriptor.Id != "top-items" || ShowTopArticles
                    };
                    _businessPages.Add(key, page);
                    tabs.Pages.Add(page);
                }
                if (descriptor.Id == "top-items") _topArticlesPage = page;
                page.PageVisible = descriptor.Id != "top-items" || ShowTopArticles;
            }
        }
        finally
        {
            tabs.ResumeLayout();
            _restoringCallTab = false;
        }
        RefreshViewButtons();
        var hasDocuments = supported.Any(view => view.Id == "documents");
        if (_pendingTab is { } pending && (pending != "documents" || !hasDocuments))
        {
            _pendingTab = null;
            if (!TryOpenInitialView(owner, pending) && !TryOpenInitialView(owner, PreferredCallView))
                SelectCallTab(masterTab);
        }
        LoadSelectedBusinessTab();
        return BindDocuments(owner, hasDocuments);
    }

    private bool TryOpenInitialView(PartyKey owner, string id)
    {
        var page = id switch
        {
            "masterTab" => masterTab,
            "notesTab" => notesTab,
            "partyMail" => tabs.Pages.OfType<NavigationPage>()
                .FirstOrDefault(mail => mail.Name == id && mail.Tag is CallViewContext context && context.Party == Context?.Party),
            _ => _businessPages.GetValueOrDefault((owner, id))
        };
        if (page is { PageVisible: true })
        {
            SelectCallTab(page);
            return true;
        }
        if (id != "partyMail" || _workspace?.Mail is null) return false;
        _pendingTab = id;
        return true;
    }

    private Task PreloadBusinessViews(PartyKey owner, long revision)
    {
        foreach (var (key, page) in _businessPages)
            if (key.Owner == owner && page.PageVisible && key.Id != "subscriptions")
                QueueBusinessView(page, owner, key.Id);

        return Task.WhenAll(_businessLoads.Where(load => load.Key.Revision == revision).Select(load => load.Value));
    }

    private Task BindDocuments(PartyKey owner, bool available)
    {
        documentsLayout.Visible = available;
        if (!available) return Task.CompletedTask;
        if (!_documentHosts.TryGetValue(owner, out var host))
        {
            host = new Panel { Dock = DockStyle.Fill };
            documentsPanel.Controls.Add(host);
            _documentHosts.Add(owner, host);
            _openDocuments.Add(owner);
        }
        foreach (var (key, previous) in _documentHosts) previous.Visible = key == owner;
        host.BringToFront();
        if (_pendingTab == "documents")
        {
            _pendingTab = null;
            _openDocuments.Add(owner);
        }
        var expanded = _openDocuments.Contains(owner);
        ShowDocuments(expanded);
        UpdateContentExtent();
        return QueueBusinessView(host, owner, "documents");
    }

    private void Documents_ExpansionChanged(object? sender, EventArgs e)
    {
        if (_businessOwner is not { } owner || !_documentHosts.TryGetValue(owner, out var host)) return;
        if (documentsItem.Expanded)
        {
            _openDocuments.Add(owner);
            QueueBusinessView(host, owner, "documents");
        }
        else _openDocuments.Remove(owner);
        UpdateDocumentsHeight();
        RefreshViewLoadProgress();
    }

    private void ShowDocuments(bool expanded)
    {
        documentsItem.Expanded = expanded;
        UpdateDocumentsHeight();
        RefreshViewLoadProgress();
    }

    private void Documents_LayoutChanged(object? sender, EventArgs e) => UpdateDocumentsHeight();

    private bool _sizingDocuments;

    private void UpdateDocumentsHeight()
    {
        if (_sizingDocuments || documentsSection is null || !documentsSection.IsHandleCreated
            || documentsSection.IsDisposed) return;
        _sizingDocuments = true;
        try
        {
            var contentHeight = WawiCallPro.App.Hosting.DpiLayoutMetrics.FontThreshold(180, Font.SizeInPoints, DeviceDpi);
            if (documentsContainer.Height != contentHeight) documentsContainer.Height = contentHeight;
            if (documentsSection.GetViewInfo() is not AccordionControlViewInfo { ElementsInfo.Count: > 0 } view) return;
            var height = view.ElementsInfo[0].HeaderBounds.Bottom
                + (documentsItem.Expanded ? contentHeight : 0) + LogicalToDeviceUnits(2);
            if (documentsSection.Height != height) documentsSection.Height = height;
        }
        finally { _sizingDocuments = false; }
    }

    private void LoadSelectedBusinessTab()
    {
        if (tabs.SelectedPage is not NavigationPage page || _businessOwner is not { } owner
            || !_businessPages.TryGetValue((owner, page.Name), out var active) || active != page) return;
        QueueBusinessView(page, owner, page.Name);
    }

    private Task QueueBusinessView(Control page, PartyKey owner, string id)
    {
        if (_scope?.Current is not { } context || context != _businessContext
            || _stopping.IsCancellationRequested || _views.ContainsKey(page)) return Task.CompletedTask;
        var key = (page, context.Revision);
        if (_businessLoads.TryGetValue(key, out var pending) && !pending.IsCompleted) return pending;
        foreach (var finished in _businessLoads.Where(load => load.Value.IsCompleted).Select(load => load.Key).ToArray())
            _businessLoads.Remove(finished);
        var task = OpenBusinessViewAsync(page, owner, id);
        _businessLoads[key] = task;
        TrackLoad(task);
        return task;
    }

    private async Task OpenBusinessViewAsync(Control page, PartyKey owner, string id)
    {
        using var operation = _scope!.BeginOperation(_stopping.Token);
        try { await LoadBusinessViewAsync(operation, page, owner, id); }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested) { }
    }

    private static void ShowBusinessMessage(Control page, string message)
    {
        if (page.Controls.Count == 0)
            page.Controls.Add(new LabelControl
            {
                Dock = DockStyle.Top,
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                AccessibleRole = AccessibleRole.StaticText
            });
        if (page.Controls[0] is LabelControl label) label.Text = message;
    }

    private static void ShowBusinessListSearch(Control control)
    {
        if (control is GridControl { MainView: GridView view })
        {
            view.OptionsFind.AlwaysVisible = true;
            return;
        }
        foreach (Control child in control.Controls) ShowBusinessListSearch(child);
    }
}
