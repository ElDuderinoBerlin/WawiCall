#nullable disable
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;

namespace WawiCallPro.Plugin.Windows;

partial class PartyOrderPage
{
    protected override void Dispose(bool disposing)
    {
        if (disposing) SaveLayouts();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        layout = new TableLayoutPanel();
        periodLabel = new LabelControl();
        masterCaption = new LabelControl();
        detailCaption = new LabelControl();
        masterGrid = new GridControl();
        detailGrid = new GridControl();
        masterView = new GridView();
        detailView = new GridView();
        layout.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)masterGrid).BeginInit();
        ((System.ComponentModel.ISupportInitialize)detailGrid).BeginInit();
        ((System.ComponentModel.ISupportInitialize)masterView).BeginInit();
        ((System.ComponentModel.ISupportInitialize)detailView).BeginInit();
        SuspendLayout();
        layout.Dock = DockStyle.Fill;
        layout.Padding = new Padding(8);
        layout.ColumnCount = 1;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowCount = 5;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        periodLabel.Name = "periodLabel";
        periodLabel.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        periodLabel.AutoSizeMode = LabelAutoSizeMode.Vertical;
        periodLabel.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        masterCaption.Name = "masterCaption";
        masterCaption.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        masterCaption.AutoSizeMode = LabelAutoSizeMode.Vertical;
        masterCaption.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        masterCaption.Appearance.FontStyleDelta = FontStyle.Bold;
        detailCaption.Name = "detailCaption";
        detailCaption.Anchor = AnchorStyles.Left;
        detailCaption.Appearance.FontStyleDelta = FontStyle.Bold;
        masterGrid.Name = "masterGrid";
        masterGrid.Dock = DockStyle.Fill;
        masterGrid.MainView = masterView;
        masterGrid.ViewCollection.Add(masterView);
        masterView.GridControl = masterGrid;
        masterView.OptionsBehavior.Editable = false;
        masterView.OptionsBehavior.AutoPopulateColumns = false;
        masterView.OptionsView.ShowGroupPanel = false;
        masterView.OptionsView.ColumnAutoWidth = false;
        masterView.OptionsDetail.EnableMasterViewMode = false;
        masterView.OptionsView.ColumnHeaderAutoHeight = DevExpress.Utils.DefaultBoolean.True;
        masterView.OptionsFind.Behavior = FindPanelBehavior.Search;
        masterView.FocusedRowObjectChanged += MasterView_FocusedRowObjectChanged;
        detailGrid.Name = "detailGrid";
        detailGrid.Dock = DockStyle.Fill;
        detailGrid.MainView = detailView;
        detailGrid.ViewCollection.Add(detailView);
        detailView.GridControl = detailGrid;
        detailView.OptionsBehavior.Editable = false;
        detailView.OptionsBehavior.AutoPopulateColumns = false;
        detailView.OptionsView.ShowGroupPanel = false;
        detailView.OptionsView.ColumnAutoWidth = false;
        detailView.OptionsDetail.EnableMasterViewMode = false;
        detailView.OptionsView.ColumnHeaderAutoHeight = DevExpress.Utils.DefaultBoolean.True;
        detailView.OptionsFind.Behavior = FindPanelBehavior.Search;
        layout.Controls.Add(periodLabel, 0, 0);
        layout.Controls.Add(masterCaption, 0, 1);
        layout.Controls.Add(masterGrid, 0, 2);
        layout.Controls.Add(detailCaption, 0, 3);
        layout.Controls.Add(detailGrid, 0, 4);
        Controls.Add(layout);
        AutoScaleDimensions = new SizeF(7F, 14F);
        AutoScaleMode = AutoScaleMode.Font;
        Name = "PartyOrderPage";
        Size = new Size(640, 450);
        layout.ResumeLayout(false);
        layout.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)masterView).EndInit();
        ((System.ComponentModel.ISupportInitialize)detailView).EndInit();
        ((System.ComponentModel.ISupportInitialize)masterGrid).EndInit();
        ((System.ComponentModel.ISupportInitialize)detailGrid).EndInit();
        ResumeLayout(false);
    }

    private TableLayoutPanel layout;
    private LabelControl periodLabel;
    private LabelControl masterCaption;
    private LabelControl detailCaption;
    private GridControl masterGrid;
    private GridControl detailGrid;
    private GridView masterView;
    private GridView detailView;
}
