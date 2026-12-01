#nullable disable
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;

namespace WawiCallPro.Plugin.Windows;

partial class PartyBusinessListPage
{
    protected override void Dispose(bool disposing)
    {
        if (disposing) SaveLayout();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        layout = new TableLayoutPanel();
        status = new LabelControl();
        grid = new GridControl();
        view = new GridView();
        layout.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)grid).BeginInit();
        ((System.ComponentModel.ISupportInitialize)view).BeginInit();
        SuspendLayout();
        layout.Dock = DockStyle.Fill;
        layout.ColumnCount = 1;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowCount = 2;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.Padding = new Padding(8);
        status.Name = "businessListStatus";
        status.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        status.AutoSizeMode = LabelAutoSizeMode.Vertical;
        status.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        grid.Name = "businessListGrid";
        grid.Dock = DockStyle.Fill;
        grid.MainView = view;
        grid.ViewCollection.Add(view);
        view.GridControl = grid;
        view.OptionsBehavior.Editable = false;
        view.OptionsBehavior.AutoPopulateColumns = false;
        view.OptionsDetail.EnableMasterViewMode = false;
        view.OptionsView.ShowGroupPanel = false;
        view.OptionsView.ColumnAutoWidth = false;
        view.OptionsFind.Behavior = FindPanelBehavior.Search;
        layout.Controls.Add(status, 0, 0);
        layout.Controls.Add(grid, 0, 1);
        Controls.Add(layout);
        AutoScaleDimensions = new SizeF(7F, 14F);
        AutoScaleMode = AutoScaleMode.Font;
        Name = "PartyBusinessListPage";
        Size = new Size(640, 380);
        layout.ResumeLayout(false);
        layout.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)view).EndInit();
        ((System.ComponentModel.ISupportInitialize)grid).EndInit();
        ResumeLayout(false);
    }

    private TableLayoutPanel layout;
    private LabelControl status;
    private GridControl grid;
    private GridView view;
}
