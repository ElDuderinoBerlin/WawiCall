using DevExpress.LookAndFeel;
using DevExpress.Utils.Colors;
using DevExpress.XtraBars.Navigation;
using DevExpress.XtraEditors;
using WawiCallPro.App.Hosting;
using WawiCallPro.Interfaces.PhoneNumbers;

namespace WawiCallPro.App.Views;

public partial class CallDetailsPage
{
    private readonly Dictionary<NavigationPage, CheckButton> _viewButtons = [];
    private readonly List<TableLayoutPanel> _viewButtonRows = [];
    private NavigationPage[] _visibleViews = [];
    private bool _placingViewButtons;
    private bool _viewButtonLayoutQueued;

    private void RefreshViewButtons()
    {
        // A view first offered after a reload may be appended to the frame after the other pages.
        _visibleViews = tabs.Pages.OfType<NavigationPage>().Where(page => page.PageVisible)
            .OrderBy(page => page == masterTab ? -1 : page == notesTab ? BusinessOrder.Length + 1
                : page.Tag is CallViewContext ? BusinessOrder.Length + 2 : BusinessViewOrder(page.Name)).ToArray();
        foreach (var page in _visibleViews)
        {
            if (_viewButtons.ContainsKey(page)) continue;
            var button = new CheckButton
            {
                Text = page.Tag is CallViewContext ? "E-Mails" : page.Caption,
                AccessibleName = page.Caption,
                Tag = page,
                ButtonStyle = DevExpress.XtraEditors.Controls.BorderStyles.NoBorder
            };
            button.Appearance.FontStyleDelta = FontStyle.Bold;
            button.AppearancePressed.FontStyleDelta = FontStyle.Bold;
            button.Click += ViewButton_Click;
            button.PreviewKeyDown += ViewButton_PreviewKeyDown;
            button.KeyDown += ViewButton_KeyDown;
            UiButtonSizing.UseNativeHeight(button);
            UiButtonSizing.Apply(button);
            _viewButtons.Add(page, button);
            button.SizeChanged += ViewButton_SizeChanged;
        }
        foreach (var (page, button) in _viewButtons)
            button.Visible = _visibleViews.Contains(page);
        UpdateViewSelection();
        LayoutViewButtons();
    }

    private void UpdateViewSelection()
    {
        // Let the skin choose the caption color for the accent background, including the checked state.
        var accent = DXSkinColorHelper.GetDXSkinColor(DXSkinColors.FillColors.Primary,
            LookAndFeel.ActiveSkinName, LookAndFeel.ActiveSvgPaletteName);
        if (accent.IsEmpty)
            accent = WindowsFormsSettings.GetAccentColor();
        foreach (var (page, button) in _viewButtons)
        {
            var selected = page == tabs.SelectedPage;
            button.Checked = selected;
            button.Appearance.BackColor = selected ? accent : Color.Empty;
        }
    }

    private void ViewAppearance_Changed(object? sender, EventArgs e) => UpdateViewSelection();

    private void QueueViewButtonLayout()
    {
        if (_viewButtonLayoutQueued || !IsHandleCreated || Disposing || IsDisposed) return;
        // DPI, font and skin changes resize several children in the same UI pass.
        _viewButtonLayoutQueued = true;
        BeginInvoke(ApplyQueuedViewButtonLayout);
    }

    private void ApplyQueuedViewButtonLayout()
    {
        _viewButtonLayoutQueued = false;
        if (IsHandleCreated && !Disposing && !IsDisposed) LayoutViewButtons();
    }

    private void LayoutViewButtons()
    {
        if (_placingViewButtons || IsDisposed || viewButtons is null) return;
        var focused = ContainsFocus ? _viewButtons.Values.FirstOrDefault(button => button.Focused) : null;
        var host = focused?.FindForm();
        _placingViewButtons = true;
        try
        {
            var width = Math.Max(1, layout.ClientSize.Width - layout.Padding.Horizontal
                - viewNavigation.Margin.Horizontal);
            var inset = viewNavigation.ClientSize.Width - viewNavigation.DisplayRectangle.Width;
            width = Math.Max(1, width - inset);
            PlaceViewButtons(viewButtons, _viewButtonRows, _visibleViews, width);
        }
        finally { _placingViewButtons = false; }
        if (focused is { Focused: false, CanFocus: true } && host is not null
            && (host.ContainsFocus || ReferenceEquals(Form.ActiveForm, host))) focused.Focus();
    }

    private void ViewButton_SizeChanged(object? sender, EventArgs e) => QueueViewButtonLayout();

    private void PlaceViewButtons(TableLayoutPanel panel, List<TableLayoutPanel> rows, NavigationPage[] pages, int width)
    {
        panel.SuspendLayout();
        try
        {
            var rowIndex = 0;
            var column = 0;
            var usedWidth = 0;
            foreach (var page in pages)
            {
                var button = _viewButtons[page];
                ToolbarButtonLayoutHelper.Refresh(button);
                var gap = panel.LogicalToDeviceUnits(4);
                var margin = new Padding(0, 0, gap, gap);
                if (button.Margin != margin) button.Margin = margin;
                var buttonWidth = button.Width + button.Margin.Horizontal;
                if (column > 0 && usedWidth + buttonWidth > width)
                {
                    rowIndex++;
                    column = 0;
                    usedWidth = 0;
                }
                if (rowIndex == rows.Count)
                {
                    var newRow = new TableLayoutPanel
                    {
                        AutoSize = true,
                        AutoSizeMode = AutoSizeMode.GrowAndShrink,
                        Anchor = AnchorStyles.Left,
                        Margin = Padding.Empty,
                        RowCount = 1,
                        TabIndex = rowIndex
                    };
                    ToolbarButtonLayoutHelper.UseIndependentWidths(newRow);
                    rows.Add(newRow);
                    panel.Controls.Add(newRow, 0, rowIndex);
                }
                var row = rows[rowIndex];
                row.Visible = true;
                button.TabIndex = column;
                if (button.Parent != row) row.Controls.Add(button, column, 0);
                else if (row.GetColumn(button) != column) row.SetCellPosition(button, new TableLayoutPanelCellPosition(column, 0));
                column++;
                usedWidth += buttonWidth;
            }
            var usedRows = pages.Length == 0 ? 0 : rowIndex + 1;
            for (var index = usedRows; index < rows.Count; index++) rows[index].Visible = false;
        }
        finally { panel.ResumeLayout(); }
    }

    private void ViewButton_Click(object? sender, EventArgs e)
    {
        if (sender is CheckButton { Tag: NavigationPage { PageVisible: true } page })
            ChooseCallView(page);
    }

    internal void ChooseCallView(NavigationPage page)
    {
        _pendingTab = null;
        _tabState?.SaveTab("CallDetails.View", page.Name);
        SelectCallTab(page);
        UpdateViewSelection();
    }

    private bool UseViewArrowNavigation => _workspace?.Configuration.UserSettings.UseCustomerViewArrowNavigation ?? true;

    private void ViewButton_PreviewKeyDown(object? sender, PreviewKeyDownEventArgs e)
    {
        if (UseViewArrowNavigation && e.KeyCode is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End)
            e.IsInputKey = true;
    }

    private void ViewButton_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!UseViewArrowNavigation || sender is not CheckButton { Tag: NavigationPage page } || e.Modifiers != Keys.None) return;
        var current = Array.IndexOf(_visibleViews, page);
        if (current < 0) return;
        var next = e.KeyCode switch
        {
            Keys.Home => 0,
            Keys.End => _visibleViews.Length - 1,
            Keys.Left or Keys.Up => (current + _visibleViews.Length - 1) % _visibleViews.Length,
            Keys.Right or Keys.Down => (current + 1) % _visibleViews.Length,
            _ => -1
        };
        if (next < 0) return;
        e.Handled = true;
        ChooseCallView(_visibleViews[next]);
        _viewButtons[_visibleViews[next]].Focus();
    }
}
