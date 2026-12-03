using DevExpress.XtraBars.Docking2010;
using DevExpress.XtraBars.Navigation;
using DevExpress.XtraEditors;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Views;

public partial class CallDetailsPage
{
    private static readonly string[] BusinessOrder =
        ["orders", "purchases", "top-items", "open-items", "payment-behavior", "revenue-trend", "projects"];
    private readonly Dictionary<(PartyKey Owner, string Id), NavigationPage> _businessPages = [];
    private readonly Dictionary<(NavigationPage Page, long Revision), Task> _businessLoads = [];
    private PartyKey? _businessOwner;
    private CallViewContext? _businessContext;
    private WindowsUIButton? _activeBusinessButton;

    private void ResetBusinessNavigation()
    {
        SelectBusinessButton(masterButton, masterPage);
        businessButtons.Visible = false;
        _businessOwner = null;
        _businessContext = null;
        _supportsMasterDataEditing = false;
        UpdateMasterEditAction();
        while (businessButtons.Buttons.Count > 1)
            businessButtons.Buttons.RemoveAt(businessButtons.Buttons.Count - 1);
        UpdateBusinessButtonHeight();
    }

    private void ShowBusinessNavigation(PartyKey owner, IEnumerable<PluginViewDescriptor> descriptors)
    {
        var wasSameOwner = _businessOwner == owner;
        var available = descriptors.Where(view => view.Id != "master-data" && !view.IsPlaceholder
            && (view.Id != "purchases" || owner.Kind == PartyKind.Supplier))
            .OrderBy(view =>
            {
                var index = Array.IndexOf(BusinessOrder, view.Id);
                return index < 0 ? BusinessOrder.Length : index;
            }).ToArray();

        if (!wasSameOwner) ResetBusinessNavigation();
        _businessOwner = owner;
        _businessContext = Context;
        businessButtons.Visible = true;
        var existingIds = businessButtons.Buttons.OfType<WindowsUIButton>().Skip(1).Select(button => button.Tag);
        if (existingIds.SequenceEqual(available.Select(view => (object)view.Id))) return;

        ResetBusinessNavigation();
        _businessOwner = owner;
        _businessContext = Context;
        businessButtons.Visible = true;
        foreach (var descriptor in available)
        {
            var key = (owner, descriptor.Id);
            if (!_businessPages.ContainsKey(key))
            {
                var page = new NavigationPage { Name = descriptor.Id };
                businessFrame.Pages.Add(page);
                _businessPages.Add(key, page);
            }

            var caption = descriptor.Id == "orders"
                ? owner.Kind == PartyKind.Supplier ? "Bestellungen" : "Aufträge"
                : descriptor.DisplayName;
            businessButtons.Buttons.Add(new WindowsUIButton
            {
                Caption = caption,
                UseImage = false,
                Style = ButtonStyle.CheckButton,
                GroupIndex = masterButton.GroupIndex,
                Tag = descriptor.Id
            });
        }
        UpdateBusinessButtonHeight();
    }

    private void BusinessButton_Checked(object? sender, ButtonEventArgs e)
    {
        if (e.Button is not WindowsUIButton button || button.Tag is not string id) return;
        if (button == masterButton)
            SelectBusinessButton(button, masterPage);
        else if (_businessOwner is { } owner && _businessPages.TryGetValue((owner, id), out var page))
        {
            SelectBusinessButton(button, page);
            if (_scope?.Current is not { } context || context != _businessContext || _scope.IsEnded
                || _stopping.IsCancellationRequested || _views.ContainsKey(page)) return;
            var key = (page, context.Revision);
            if (_businessLoads.TryGetValue(key, out var pending) && !pending.IsCompleted) return;
            foreach (var finished in _businessLoads.Where(load => load.Value.IsCompleted).Select(load => load.Key).ToArray())
                _businessLoads.Remove(finished);
            var task = OpenBusinessViewAsync(page, owner, id);
            _businessLoads[key] = task;
            TrackLoad(task);
        }
    }

    private async Task OpenBusinessViewAsync(NavigationPage page, PartyKey owner, string id)
    {
        using var operation = _scope!.BeginOperation(_stopping.Token);
        try { await LoadBusinessViewAsync(operation, page, owner, id); }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested) { }
    }

    private void SelectBusinessButton(WindowsUIButton button, NavigationPage page)
    {
        if (_activeBusinessButton is { } previous && previous != button)
            previous.Appearance.FontStyleDelta = FontStyle.Regular;
        _activeBusinessButton = button;
        button.Appearance.FontStyleDelta = FontStyle.Bold;
        businessFrame.SelectedPage = page;
        if (!button.Checked) button.Checked = true;
        UpdateBusinessButtonHeight();
        UpdateContentExtent();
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
