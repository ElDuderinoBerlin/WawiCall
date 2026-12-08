#nullable disable
using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;

namespace WawiCallPro.Plugin.Windows;

partial class PartyTopArticlesPage
{
    protected override void Dispose(bool disposing)
    {
        if (disposing) _reload?.Cancel();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        layout = new TableLayoutPanel();
        modeLayout = new TableLayoutPanel();
        modeLabel = new LabelControl();
        modeEdit = new ComboBoxEdit();
        fromLabel = new LabelControl();
        toLabel = new LabelControl();
        fromEdit = new DateEdit();
        toEdit = new DateEdit();
        loadArticlesButton = new SimpleButton();
        loadStatus = new LabelControl();
        quantityPage = new PartyOrderPage();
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
        modeLayout.RowCount = 5;
        modeLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        modeLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        modeLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        modeLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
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
        fromLabel.Text = "Von";
        fromLabel.Anchor = AnchorStyles.Left;
        toLabel.Text = "Bis";
        toLabel.Anchor = AnchorStyles.Left;
        fromEdit.Name = "fromEdit";
        fromEdit.AccessibleName = "Auswertungszeitraum von";
        fromEdit.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        fromEdit.Properties.DisplayFormat.FormatType = DevExpress.Utils.FormatType.DateTime;
        fromEdit.Properties.DisplayFormat.FormatString = "d";
        toEdit.Name = "toEdit";
        toEdit.AccessibleName = "Auswertungszeitraum bis einschlieﬂlich";
        toEdit.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        toEdit.Properties.DisplayFormat.FormatType = DevExpress.Utils.FormatType.DateTime;
        toEdit.Properties.DisplayFormat.FormatString = "d";
        loadArticlesButton.Name = "loadArticlesButton";
        loadArticlesButton.Text = "Artikel laden";
        loadArticlesButton.Anchor = AnchorStyles.Left;
        loadArticlesButton.AutoSize = true;
        loadArticlesButton.Click += LoadArticles_Click;
        loadStatus.Name = "loadStatus";
        loadStatus.AutoSizeMode = LabelAutoSizeMode.Vertical;
        loadStatus.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        loadStatus.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        loadStatus.Visible = false;
        modeHost.Dock = DockStyle.Fill;
        modeHost.Margin = new Padding(0);
        quantityPage.Name = "quantityPage";
        quantityPage.Dock = DockStyle.Fill;
        revenuePage.Name = "revenuePage";
        revenuePage.Dock = DockStyle.Fill;
        revenuePage.Visible = false;
        revenueChart.Name = "revenueChart";
        revenueChart.AccessibleName = "Artikelumsatz netto";
        revenueChart.Dock = DockStyle.Fill;
        revenueChart.Visible = false;
        revenueChart.MouseClick += RevenueChart_MouseClick;
        modeLayout.Controls.Add(modeLabel, 0, 0);
        modeLayout.Controls.Add(modeEdit, 1, 0);
        modeLayout.Controls.Add(fromLabel, 0, 1);
        modeLayout.Controls.Add(fromEdit, 1, 1);
        modeLayout.Controls.Add(toLabel, 0, 2);
        modeLayout.Controls.Add(toEdit, 1, 2);
        modeLayout.Controls.Add(loadArticlesButton, 1, 3);
        modeLayout.Controls.Add(loadStatus, 0, 4);
        modeLayout.SetColumnSpan(loadStatus, 2);
        modeHost.Controls.Add(revenuePage);
        modeHost.Controls.Add(quantityPage);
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
    private LabelControl fromLabel;
    private LabelControl toLabel;
    private DateEdit fromEdit;
    private DateEdit toEdit;
    private SimpleButton loadArticlesButton;
    private LabelControl loadStatus;
    private PartyOrderPage quantityPage;
    private Panel modeHost;
    private PartyOrderPage revenuePage;
    private ChartControl revenueChart;
}
