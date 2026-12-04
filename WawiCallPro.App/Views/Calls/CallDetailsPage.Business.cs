using DevExpress.XtraEditors;
using DevExpress.XtraBars.Navigation;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Views;

public partial class CallDetailsPage
{
    private static readonly string[] BusinessOrder =
        ["orders", "purchases", "top-items", "open-items", "payment-behavior", "revenue-trend", "projects", "documents"];
    private readonly Dictionary<(PartyKey Owner, string Id), NavigationPage> _businessPages = [];
    private readonly Dictionary<(NavigationPage Page, long Revision), Task> _businessLoads = [];
    private PartyKey? _businessOwner;
    private CallViewContext? _businessContext;

    private void ResetBusinessNavigation()
    {
        _businessOwner = null;
        _businessContext = null;
        _restoringCallTab = true;
        try
        {
            foreach (var page in _businessPages.Values) page.PageVisible = false;
        }
        finally { _restoringCallTab = false; }
        RefreshViewButtons();
    }

    private void ShowBusinessNavigation(PartyKey owner, IEnumerable<PluginViewDescriptor> descriptors)
    {
        if (_businessOwner != owner) ResetBusinessNavigation();
        _businessOwner = owner;
        _businessContext = Context;
        var available = descriptors.Where(view => view.Id != "master-data" && !view.IsPlaceholder
            && (view.Id != "purchases" || owner.Kind == PartyKind.Supplier))
            .OrderBy(view =>
            {
                var index = Array.IndexOf(BusinessOrder, view.Id);
                return index < 0 ? BusinessOrder.Length : index;
            }).ToArray();

        _restoringCallTab = true;
        tabs.SuspendLayout();
        try
        {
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
                    page = new NavigationPage { Name = descriptor.Id, Caption = caption };
                    _businessPages.Add(key, page);
                    tabs.Pages.Add(page);
                }
                page.PageVisible = true;
            }
        }
        finally
        {
            tabs.ResumeLayout();
            _restoringCallTab = false;
        }
        RefreshViewButtons();
        if (_pendingTab is { } saved && _businessPages.TryGetValue((owner, saved), out var restored) && restored.PageVisible)
        {
            _pendingTab = null;
            SelectCallTab(restored);
        }

        if (PreloadsBusinessViews)
            foreach (var descriptor in available)
                QueueBusinessView(_businessPages[(owner, descriptor.Id)], owner, descriptor.Id);
        LoadSelectedBusinessTab();
    }

    private void LoadSelectedBusinessTab()
    {
        if (tabs.SelectedPage is not NavigationPage page || _businessOwner is not { } owner
            || !_businessPages.TryGetValue((owner, page.Name), out var active) || active != page) return;
        QueueBusinessView(page, owner, page.Name);
    }

    private void QueueBusinessView(NavigationPage page, PartyKey owner, string id)
    {
        if (_scope?.Current is not { } context || context != _businessContext
            || _stopping.IsCancellationRequested || _views.ContainsKey(page)) return;
        var key = (page, context.Revision);
        if (_businessLoads.TryGetValue(key, out var pending) && !pending.IsCompleted) return;
        foreach (var finished in _businessLoads.Where(load => load.Value.IsCompleted).Select(load => load.Key).ToArray())
            _businessLoads.Remove(finished);
        var task = OpenBusinessViewAsync(page, owner, id);
        _businessLoads[key] = task;
        TrackLoad(task);
    }

    private async Task OpenBusinessViewAsync(NavigationPage page, PartyKey owner, string id)
    {
        using var operation = _scope!.BeginOperation(_stopping.Token);
        try { await LoadBusinessViewAsync(operation, page, owner, id); }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested) { }
    }

    private static void ShowBusinessMessage(NavigationPage page, string message)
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
}
