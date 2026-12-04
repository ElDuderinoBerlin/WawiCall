namespace WawiCallPro.App.Views;

public partial class CallDetailsPage
{
    private void CallTab_Changed(object? sender, EventArgs e)
    {
        var showAssociation = tabs.SelectedTabPage != notesTab;
        layout.SuspendLayout();
        try
        {
            statusLabel.Visible = actions.Visible = showAssociation;
        }
        finally { layout.ResumeLayout(); }
        LoadSelectedBusinessTab();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        UpdateContentExtent();
        base.OnLayout(e);
    }

    private void DetailsContent_SizeChanged(object? sender, EventArgs e)
    {
        UpdateContentExtent();
    }

    private void UpdateContentExtent()
    {
        if (layout is null || tabs is null || IsDisposed) return;

        var width = Math.Max(1, layout.ClientSize.Width - layout.Padding.Horizontal);
        var choiceWidth = Math.Min(31 * Font.Height, Math.Max(1, actions.GetColumnWidths().FirstOrDefault() - choiceEdit.Margin.Horizontal));
        if (actions.ClientSize.Width > 0 && choiceEdit.Width != choiceWidth) choiceEdit.Width = choiceWidth;
        var height = layout.Padding.Vertical + tabs.Margin.Vertical + tabs.Font.Height * 6;
        if (tabs.SelectedTabPage == masterTab)
        {
            var businessWidth = Math.Max(1, width - businessLayout.Padding.Horizontal);
            height += businessLayout.Padding.Vertical + selectionLabel.GetPreferredSize(new Size(businessWidth, 0)).Height
                + selectionLabel.Margin.Vertical;
            if (editMasterButton.Visible || _editingMasterData)
            {
                if (editMasterButton.Visible) height += editMasterButton.Height + editMasterButton.Margin.Vertical;
                if (_editingMasterData)
                {
                    var widthForEditor = masterContent.ClientSize.Width > 0 ? masterContent.ClientSize.Width : businessWidth;
                    var outerHeight = layout.Padding.Vertical + tabs.Margin.Vertical;
                    var tabChrome = Math.Max(tabs.Font.Height, tabs.Height - masterContent.ClientSize.Height);
                    height = Math.Max(height, outerHeight + tabChrome + masterEditor.GetContentHeight(widthForEditor));
                }
            }
        }
        foreach (Control control in layout.Controls)
        {
            if (ReferenceEquals(control, tabs) || !control.Visible) continue;
            height += control.GetPreferredSize(new Size(Math.Max(1, width - control.Margin.Horizontal), 0)).Height
                + control.Margin.Vertical;
        }

        var extent = new Size(0, height);
        if (layout.MinimumSize != extent) layout.MinimumSize = extent;
        if (AutoScrollMinSize != extent) AutoScrollMinSize = extent;
    }
}
