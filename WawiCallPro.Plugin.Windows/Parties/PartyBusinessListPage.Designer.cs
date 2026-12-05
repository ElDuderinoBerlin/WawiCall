#nullable disable
using DevExpress.XtraEditors;
using DevExpress.XtraCharts;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraEditors.Repository;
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
        projectChart = new ChartControl();
        projectFilter = new ComboBoxEdit();
        projectDescriptionEdit = new RepositoryItemMemoEdit();
        grid = new GridControl();
        view = new GridView();
        layout.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)grid).BeginInit();
        ((System.ComponentModel.ISupportInitialize)view).BeginInit();
        ((System.ComponentModel.ISupportInitialize)projectChart).BeginInit();
        ((System.ComponentModel.ISupportInitialize)projectFilter.Properties).BeginInit();
        ((System.ComponentModel.ISupportInitialize)projectDescriptionEdit).BeginInit();
        SuspendLayout();
        layout.Dock = DockStyle.Fill;
        layout.ColumnCount = 1;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowCount = 4;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.Padding = new Padding(8);
        status.Name = "businessListStatus";
        status.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        status.AutoSizeMode = LabelAutoSizeMode.Vertical;
        status.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        projectChart.Name = "projectStatusChart";
        projectChart.AccessibleName = "Projektstatus nach Anzahl";
        projectChart.Dock = DockStyle.Fill;
        projectChart.Visible = false;
        projectChart.AutoLayout = false;
        projectChart.Padding.All = 4;
        projectChart.RuntimeHitTesting = true;
        projectChart.Legend.AlignmentHorizontal = LegendAlignmentHorizontal.RightOutside;
        projectChart.Legend.AlignmentVertical = LegendAlignmentVertical.Center;
        projectChart.Legend.Direction = LegendDirection.TopToBottom;
        projectChart.Legend.MaxHorizontalPercentage = 60;
        projectChart.Legend.MaxVerticalPercentage = 100;
        projectChart.Legend.Padding.All = 4;
        projectChart.Legend.VerticalIndent = 2;
        projectChart.ToolTipEnabled = DevExpress.Utils.DefaultBoolean.True;
        projectChart.MouseClick += ProjectChart_MouseClick;
        projectFilter.Name = "projectStatusFilter";
        projectFilter.AccessibleName = "Projektliste nach Status filtern";
        projectFilter.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        projectFilter.Visible = false;
        projectFilter.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
        projectFilter.Properties.Buttons.AddRange(new EditorButton[] { new EditorButton(ButtonPredefines.Combo) });
        projectFilter.SelectedIndexChanged += ProjectFilter_SelectedIndexChanged;
        projectFilter.FontChanged += ProjectFilter_MetricsChanged;
        projectFilter.DpiChangedAfterParent += ProjectFilter_MetricsChanged;
        grid.Name = "businessListGrid";
        grid.Dock = DockStyle.Fill;
        grid.MainView = view;
        grid.ViewCollection.Add(view);
        grid.RepositoryItems.Add(projectDescriptionEdit);
        view.GridControl = grid;
        view.OptionsBehavior.Editable = false;
        view.OptionsBehavior.AutoPopulateColumns = false;
        view.OptionsDetail.EnableMasterViewMode = false;
        view.OptionsView.ShowGroupPanel = false;
        view.OptionsView.ColumnAutoWidth = false;
        view.OptionsFind.Behavior = FindPanelBehavior.Search;
        layout.Controls.Add(status, 0, 0);
        layout.Controls.Add(projectChart, 0, 1);
        layout.Controls.Add(projectFilter, 0, 2);
        layout.Controls.Add(grid, 0, 3);
        Controls.Add(layout);
        AutoScaleDimensions = new SizeF(7F, 14F);
        AutoScaleMode = AutoScaleMode.Font;
        Name = "PartyBusinessListPage";
        Size = new Size(640, 380);
        layout.ResumeLayout(false);
        layout.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)view).EndInit();
        ((System.ComponentModel.ISupportInitialize)grid).EndInit();
        ((System.ComponentModel.ISupportInitialize)projectChart).EndInit();
        ((System.ComponentModel.ISupportInitialize)projectFilter.Properties).EndInit();
        ((System.ComponentModel.ISupportInitialize)projectDescriptionEdit).EndInit();
        ResumeLayout(false);
    }

    private TableLayoutPanel layout;
    private LabelControl status;
    private GridControl grid;
    private GridView view;
    private ChartControl projectChart;
    private ComboBoxEdit projectFilter;
    private RepositoryItemMemoEdit projectDescriptionEdit;
}
