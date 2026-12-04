namespace WawiCallPro.App.Views;

public partial class CallDetailsPage
{
    private void CallTab_Changed(object? sender, EventArgs e)
    {
        var showAssociation = tabs.SelectedPage != notesTab;
        layout.SuspendLayout();
        try
        {
            statusLabel.Visible = actions.Visible = showAssociation;
        }
        finally { layout.ResumeLayout(); }
        UpdateViewSelection();
        if (!_restoringCallTab) LoadSelectedBusinessTab();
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
        var height = layout.Padding.Vertical + tabs.Margin.Vertical
            + WawiCallPro.App.Hosting.DpiLayoutMetrics.FontThreshold(88, tabs.Font.SizeInPoints, DeviceDpi);
        if (tabs.SelectedPage == masterTab)
        {
            var documentHeight = WawiCallPro.App.Hosting.DpiLayoutMetrics.FontThreshold(180, Font.SizeInPoints, DeviceDpi);
            if (documentsPanel.Height != documentHeight) documentsPanel.Height = documentHeight;
            var businessWidth = Math.Max(1, width - businessLayout.Padding.Horizontal);
            height += businessLayout.Padding.Vertical + selectionLabel.GetPreferredSize(new Size(businessWidth, 0)).Height
                + selectionLabel.Margin.Vertical;
            if (_editingMasterData)
            {
                var editorWidth = Math.Max(1, businessWidth - masterEditor.Margin.Horizontal);
                var editorSize = new Size(0, masterEditor.GetContentHeight(editorWidth));
                if (masterEditor.MinimumSize != editorSize) masterEditor.MinimumSize = editorSize;
                height += editorSize.Height + masterEditor.Margin.Vertical + Font.Height * 6;
            }
            if (documentsLayout.Visible)
                height += documentsLayout.GetPreferredSize(new Size(businessWidth, 0)).Height + documentsLayout.Margin.Vertical;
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
