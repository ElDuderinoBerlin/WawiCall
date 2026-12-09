namespace WawiCallPro.App.Views;

public partial class SettingsPage
{
    private bool _sizingSipColumns;

    internal void FitSipViewport(bool limitedByMonitor)
    {
        if (tabs.SelectedTabPage != sipTab) return;
        sipTab.PerformLayout();
        sipContainer.PerformLayout();
        if (sipScroll.ClientSize.Height <= 0) return;
        // The dialog first requests its full content height. Only a monitor-limited large-font layout needs scrolling.
        var overflow = sipLayout.GetPreferredSize(new(Math.Max(1, sipScroll.ClientSize.Width), 0)).Height > sipScroll.ClientSize.Height;
        var scrolling = limitedByMonitor && overflow;
        if (sipScroll.AutoScroll != scrolling) sipScroll.AutoScroll = scrolling;
        if (!scrolling && sipScroll.AutoScrollPosition != Point.Empty) sipScroll.AutoScrollPosition = Point.Empty;
    }

    private void SipLayout_Layout(object? sender, LayoutEventArgs e)
    {
        if (_sizingSipColumns || IsDisposed || sipLayout.ColumnStyles.Count != 3 || sipContainer.ClientSize.Width <= 0) return;
        _sizingSipColumns = true;
        try
        {
            var labelWidth = new[] { serverLabel, portLabel, transportLabel, usernameLabel, authUserLabel, passwordLabel, sipProfileLabel, sipProfileNameLabel }
                .Max(label => label.GetPreferredSize(Size.Empty).Width + label.Margin.Horizontal);
            if (sipLayout.ColumnStyles[0].SizeType != SizeType.Absolute) sipLayout.ColumnStyles[0].SizeType = SizeType.Absolute;
            if (Math.Abs(sipLayout.ColumnStyles[0].Width - labelWidth) >= 1) sipLayout.ColumnStyles[0].Width = labelWidth;
            if (sipProfilesLayout.ColumnStyles[0].SizeType != SizeType.Absolute) sipProfilesLayout.ColumnStyles[0].SizeType = SizeType.Absolute;
            if (Math.Abs(sipProfilesLayout.ColumnStyles[0].Width - labelWidth) >= 1) sipProfilesLayout.ColumnStyles[0].Width = labelWidth;
            // The hidden Standard page may still have its design-time size when Erweitert opens first.
            var padding = Math.Max(sipLayout.Padding.Horizontal, sipProfilesLayout.Padding.Horizontal);
            var available = Math.Max(1, sipContainer.ClientSize.Width - padding - labelWidth);
            // The final percentage column absorbs extra space; editors stay readable at each font/DPI.
            var preferred = (int)Math.Ceiling(Font.GetHeight(DeviceDpi) * 24) + LogicalToDeviceUnits(24);
            var width = Math.Min(available, preferred);
            if (Math.Abs(sipLayout.ColumnStyles[1].Width - width) >= 1) sipLayout.ColumnStyles[1].Width = width;
            if (Math.Abs(sipProfilesLayout.ColumnStyles[1].Width - width) >= 1) sipProfilesLayout.ColumnStyles[1].Width = width;
            var actionWidth = addSipProfileButton.GetPreferredSize(Size.Empty).Width + addSipProfileButton.Margin.Horizontal
                + removeSipProfileButton.GetPreferredSize(Size.Empty).Width + removeSipProfileButton.Margin.Horizontal + sipProfileActions.Padding.Horizontal;
            var columns = actionWidth <= width ? 2 : 1;
            if (sipProfileActions.ColumnCount != columns)
            {
                sipProfileActions.SuspendLayout();
                try
                {
                    sipProfileActions.ColumnCount = columns; sipProfileActions.RowCount = columns == 2 ? 1 : 2;
                    sipProfileActions.ColumnStyles.Clear(); sipProfileActions.RowStyles.Clear();
                    for (var i = 0; i < columns; i++) sipProfileActions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                    for (var i = 0; i < sipProfileActions.RowCount; i++) sipProfileActions.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    sipProfileActions.SetCellPosition(removeSipProfileButton, new TableLayoutPanelCellPosition(columns == 2 ? 1 : 0, columns == 2 ? 0 : 1));
                }
                finally { sipProfileActions.ResumeLayout(true); }
            }
            var portWidth = Math.Min(width, (int)Math.Ceiling(Font.GetHeight(DeviceDpi) * 7) + LogicalToDeviceUnits(24));
            if (portEdit.Width != portWidth) portEdit.Width = portWidth;
        }
        finally { _sizingSipColumns = false; }
    }
}
