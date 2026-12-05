using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Grid;
using WawiCallPro.Interfaces.Directory;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyTopArticlesPage : XtraUserControl
{
    private readonly Dictionary<SeriesPoint, PartyArticleRevenue> _points = [];
    private int? _chartCurrency;
    private IPluginViewLease? _quantity;

    public PartyTopArticlesPage()
    {
        InitializeComponent();
        SizeModeEditor();
    }

    internal void Bind(IPluginViewLease quantity, PartyBusinessList<PartyArticleRevenue> revenue, DateOnly from, DateOnly before)
    {
        _quantity = quantity;
        quantity.View.Name = "quantityPage";
        quantity.View.Dock = DockStyle.Fill;
        modeHost.Controls.Add(quantity.View);
        revenuePage.BindArticleRevenue(revenue, from, before);
        revenuePage.RevenueCurrencyChanged += RevenuePage_RevenueCurrencyChanged;
        revenuePage.RevenueFilterChanged += RevenuePage_RevenueFilterChanged;
        UpdateChart(revenue.Items.FirstOrDefault()?.CurrencyNumber);
        modeEdit.SelectedIndex = 0;
        UpdateMode();
    }

    public void AttachLayout(Action<GridView, string> restore, Action<GridView, string> save)
    {
        if (_quantity?.View is PartyOrderPage quantity) quantity.AttachLayout(restore, save);
        revenuePage.AttachLayout(restore, save);
    }

    private void ModeEdit_SelectedIndexChanged(object sender, EventArgs e) => UpdateMode();

    private void ModeEdit_MetricsChanged(object sender, EventArgs e) => SizeModeEditor();

    private void SizeModeEditor()
    {
        var textWidth = modeEdit.Properties.Items.Cast<string>()
            .Max(text => TextRenderer.MeasureText(text, modeEdit.Font).Width);
        modeEdit.MaximumSize = new Size(textWidth + modeEdit.Font.Height * 3, 0);
    }

    private void UpdateMode()
    {
        var showRevenue = modeEdit.SelectedIndex == 1;
        if (_quantity is { } quantity) quantity.View.Visible = !showRevenue;
        revenuePage.Visible = showRevenue;
        if (showRevenue) revenuePage.BringToFront();
        var showChart = showRevenue && _points.Count > 0;
        revenueChart.Visible = showChart;
        layout.RowStyles[1].SizeType = showChart ? SizeType.Percent : SizeType.AutoSize;
        layout.RowStyles[1].Height = showChart ? 35 : 0;
    }

    private void RevenuePage_RevenueCurrencyChanged(int? currency)
    {
        if (currency == _chartCurrency) return;
        UpdateChart(currency);
        UpdateMode();
    }

    private void RevenuePage_RevenueFilterChanged()
    {
        var articles = revenuePage.FilteredRevenueArticles().ToArray();
        var currency = articles.Any(article => article.CurrencyNumber == _chartCurrency)
            ? _chartCurrency : articles.FirstOrDefault()?.CurrencyNumber;
        UpdateChart(currency);
        UpdateMode();
    }

    private void UpdateChart(int? currency)
    {
        _chartCurrency = currency;
        _points.Clear();
        revenueChart.Series.Clear();
        if (currency is null) return;
        var rows = revenuePage.FilteredRevenueArticles().Where(article => article.CurrencyNumber == currency)
            .OrderByDescending(article => article.NetAmount).ToArray();
        var series = new Series("Netto", ViewType.Bar) { ArgumentScaleType = ScaleType.Qualitative };
        var candidates = rows.Where(article => article.NetAmount > 0).Take(6)
            .Concat(rows.Where(article => article.NetAmount < 0).Reverse().Take(2));
        foreach (var article in candidates)
        {
            var label = article.ArticleNumber ?? article.Description ?? "Artikel";
            if (rows.Count(row => (row.ArticleNumber ?? row.Description ?? "Artikel") == label) > 1)
                label += $" · {_points.Count + 1}";
            var point = new SeriesPoint(label, (double)article.NetAmount);
            series.Points.Add(point);
            _points.Add(point, article);
        }
        revenueChart.Series.Add(series);
        if (revenueChart.Diagram is XYDiagram diagram)
        {
            diagram.Rotated = true;
            diagram.AxisX.Reverse = true;
            diagram.AxisY.Label.TextPattern = "{V:n0}";
            diagram.AxisY.Title.Text = $"Netto ({PartyOrderPage.CurrencyName(currency.Value)})";
            diagram.AxisY.Title.Visibility = DevExpress.Utils.DefaultBoolean.True;
        }
    }

    private void RevenueChart_MouseClick(object sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && revenueChart.CalcHitInfo(e.Location, true).SeriesPoint is { } point
            && _points.TryGetValue(point, out var article))
            revenuePage.SelectRevenueArticle(article);
    }
}
