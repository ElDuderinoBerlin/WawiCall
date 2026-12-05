#nullable disable
using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;

namespace WawiCallPro.Plugin.Windows;

partial class PartyTopArticlesPage
{
    protected override void Dispose(bool disposing)
    {
        if (disposing) _quantity?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        layout = new TableLayoutPanel();
        modeLayout = new TableLayoutPanel();
        modeLabel = new LabelControl();
        modeEdit = new ComboBoxEdit();
        modeHost = new Panel();
        revenuePage = new PartyOrderPage();
        revenueChart = new ChartControl();
        layout.SuspendLayout();
        modeLayout.SuspendLayout();
        modeHost.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)modeEdit.Properties).BeginInit();
        ((System.ComponentModel.ISupportInitialize)revenueChart).BeginInit();
        SuspendLayout();
        layout.Dock = DockStyle.Fill;
        layout.ColumnCount = 1;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowCount = 3;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 65F));
        modeLayout.AutoSize = true;
        modeLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        modeLayout.Dock = DockStyle.Top;
        modeLayout.Padding = new Padding(8, 4, 8, 0);
        modeLayout.ColumnCount = 2;
        modeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        modeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        modeLayout.RowCount = 1;
        modeLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        modeLabel.Text = "Auswertung";
        modeLabel.Anchor = AnchorStyles.Left;
        modeEdit.Name = "modeEdit";
        modeEdit.AccessibleName = "Top-Artikel auswerten nach";
        modeEdit.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        modeEdit.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
        modeEdit.Properties.Buttons.AddRange(new EditorButton[] { new EditorButton(ButtonPredefines.Combo) });
        modeEdit.Properties.Items.AddRange(new object[] { "Bestellte Menge", "Umsatz" });
        modeEdit.SelectedIndexChanged += ModeEdit_SelectedIndexChanged;
        modeEdit.FontChanged += ModeEdit_MetricsChanged;
        modeEdit.DpiChangedAfterParent += ModeEdit_MetricsChanged;
        modeHost.Dock = DockStyle.Fill;
        modeHost.Margin = new Padding(0);
        revenuePage.Name = "revenuePage";
        revenuePage.Dock = DockStyle.Fill;
        revenuePage.Visible = false;
        revenueChart.Name = "revenueChart";
        revenueChart.AccessibleName = "Artikelumsatz netto";
        revenueChart.Dock = DockStyle.Fill;
        revenueChart.Legend.Visibility = DevExpress.Utils.DefaultBoolean.False;
        revenueChart.ToolTipEnabled = DevExpress.Utils.DefaultBoolean.True;
        revenueChart.RuntimeHitTesting = true;
        revenueChart.Visible = false;
        revenueChart.MouseClick += RevenueChart_MouseClick;
        modeLayout.Controls.Add(modeLabel, 0, 0);
        modeLayout.Controls.Add(modeEdit, 1, 0);
        modeHost.Controls.Add(revenuePage);
        layout.Controls.Add(modeLayout, 0, 0);
        layout.Controls.Add(revenueChart, 0, 1);
        layout.Controls.Add(modeHost, 0, 2);
        Controls.Add(layout);
        AutoScaleDimensions = new SizeF(7F, 14F);
        AutoScaleMode = AutoScaleMode.Font;
        Name = "PartyTopArticlesPage";
        Size = new Size(800, 540);
        ((System.ComponentModel.ISupportInitialize)modeEdit.Properties).EndInit();
        ((System.ComponentModel.ISupportInitialize)revenueChart).EndInit();
        modeHost.ResumeLayout(false);
        modeLayout.ResumeLayout(false);
        modeLayout.PerformLayout();
        layout.ResumeLayout(false);
        layout.PerformLayout();
        ResumeLayout(false);
    }

    private TableLayoutPanel layout;
    private TableLayoutPanel modeLayout;
    private LabelControl modeLabel;
    private ComboBoxEdit modeEdit;
    private Panel modeHost;
    private PartyOrderPage revenuePage;
    private ChartControl revenueChart;
}
