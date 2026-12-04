using DevExpress.XtraBars.Docking2010;
using DevExpress.XtraBars.Navigation;
using DevExpress.XtraEditors;

namespace WawiCallPro.App.Views;

public partial class CallDetailsPage
{
    private void SetBusinessOverview(bool enabled)
    {
        overviewLayout.SuspendLayout();
        try
        {
            if (enabled)
            {
                overviewLayout.Controls.Add(masterLayout, 0, 0);
                foreach (var button in businessButtons.Buttons.OfType<WindowsUIButton>().Skip(1))
                {
                    if (_businessOwner is not { } owner || button.Tag is not string id
                        || !_businessPages.TryGetValue((owner, id), out var page)) continue;
                    var section = new GroupControl { Text = button.Caption, Dock = DockStyle.Fill };
                    var row = overviewLayout.RowCount++;
                    overviewLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    overviewLayout.Controls.Add(section, 0, row);
                    _overviewSections.Add(page, section);
                }
                MoveBusinessContent(masterPage);
                overviewScroll.Visible = true;
                overviewScroll.BringToFront();
                UpdateOverviewSizes();
            }
            else if (_overviewSections.Count > 0)
            {
                MoveBusinessContent(null);
                foreach (var section in _overviewSections.Values) section.Dispose();
                _overviewSections.Clear();
                overviewLayout.RowCount = 1;
                while (overviewLayout.RowStyles.Count > 1)
                    overviewLayout.RowStyles.RemoveAt(overviewLayout.RowStyles.Count - 1);
                masterPage.Controls.Add(masterLayout);
                masterLayout.MinimumSize = Size.Empty;
                overviewScroll.Visible = false;
            }
        }
        finally { overviewLayout.ResumeLayout(); }
    }

    private void MoveBusinessContent(NavigationPage? selectedPage)
    {
        foreach (var (page, section) in _overviewSections)
        {
            Control source = selectedPage == masterPage ? page : section;
            Control target = selectedPage == masterPage ? section : page;
            foreach (var content in source.Controls.Cast<Control>().ToArray())
                target.Controls.Add(content);
        }
    }

    private Control BusinessContent(NavigationPage page) =>
        businessFrame.SelectedPage == masterPage && _overviewSections.TryGetValue(page, out var section) ? section : page;

    private void UpdateOverviewSizes()
    {
        if (_overviewSections.Count == 0) return;
        var width = Math.Max(1, overviewLayout.ClientSize.Width - masterLayout.Margin.Horizontal);
        var contentHeight = _editingMasterData ? masterEditor.GetContentHeight(width)
            : detailsLabel.GetPreferredSize(new Size(width, 0)).Height + Font.Height;
        var actionHeight = editMasterButton.Visible ? editMasterButton.Height + editMasterButton.Margin.Vertical : 0;
        var masterSize = new Size(0, contentHeight + actionHeight);
        if (masterLayout.MinimumSize != masterSize) masterLayout.MinimumSize = masterSize;
        foreach (var (page, section) in _overviewSections)
        {
            var size = new Size(0, Font.Height * (page.Name is "orders" or "top-items" ? 22 : 14));
            if (section.MinimumSize != size) section.MinimumSize = size;
        }
    }
}
