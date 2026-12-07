using DevExpress.Utils;
using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Grid;
using WawiCallPro.Interfaces.Directory;

using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyTopArticlesPage : XtraUserControl, IPartyChartView
{
    void IPartyChartView.ApplyChartPreferences(PartyChartPreferences preferences)
    {
        _chartBinding.ApplyPreferences(preferences);
    }

    private readonly PartyChartBinding _chartBinding;
    private readonly Dictionary<SeriesPoint, PartyArticleRevenue> _points = [];
    private int? _chartCurrency;
    private IPluginViewLease? _quantity;

    public PartyTopArticlesPage()
    {
        InitializeComponent();
        _chartBinding = new(revenueChart, ActivateRevenueArticle, showLegend: false,
            keyOf: point => _points.GetValueOrDefault(point));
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
        if (currency.HasValue && currency != _chartCurrency)
        {
            UpdateChart(currency);
            UpdateMode();
        }
        _chartBinding.Mark(revenuePage.FocusedRevenueArticle);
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
        if (currency is null)
        {
            _chartBinding.RefreshPoints();
            return;
        }
        var rows = revenuePage.FilteredRevenueArticles()
            .Where(article => article.CurrencyNumber == currency && article.NetAmount != 0)
            .OrderByDescending(article => article.NetAmount).ToArray();
        if (rows.Length == 0)
        {
            _chartBinding.RefreshPoints();
            return;
        }
        var ring = rows.All(article => article.NetAmount > 0);
        var currencyName = PartyOrderPage.CurrencyName(currency.Value);
        var series = new Series("Netto", ring ? ViewType.Doughnut : ViewType.Bar)
        {
            ArgumentScaleType = ScaleType.Qualitative,
            ToolTipPointPattern = $"{{A}}: {{V:n2}} {currencyName}"
        };
        if (ring)
        {
            series.Label.TextPattern = "{V:n2}";
            series.LabelsVisibility = rows.Length <= 6 ? DefaultBoolean.True : DefaultBoolean.False;
            if (series.Label is PieSeriesLabel label) label.Position = PieSeriesLabelPosition.Inside;
        }
        var arguments = rows.GroupBy(article => article.ArticleNumber ?? article.Description ?? "Artikel")
            .ToDictionary(group => group.Key, group => group.Count());
        foreach (var article in rows)
        {
            var label = article.ArticleNumber ?? article.Description ?? "Artikel";
            if (arguments[label] > 1)
                label += $" · {_points.Count + 1}";
            var point = new SeriesPoint(label, (double)article.NetAmount);
            series.Points.Add(point);
            _points.Add(point, article);
        }
        revenueChart.Series.Add(series);
        _chartBinding.RefreshPoints();
        _chartBinding.Mark(revenuePage.FocusedRevenueArticle);
        if (revenueChart.Diagram is XYDiagram diagram)
        {
            diagram.Rotated = true;
            diagram.AxisX.Reverse = true;
            diagram.AxisY.Label.TextPattern = "{V:n0}";
            diagram.AxisY.Title.Text = $"Netto ({currencyName})";
            diagram.AxisY.Title.Visibility = DefaultBoolean.True;
        }
    }

    private void RevenueChart_MouseClick(object sender, MouseEventArgs e) => _chartBinding.Click(e);

    private void ActivateRevenueArticle(object? key, bool toggle)
    {
        if (key is PartyArticleRevenue article) revenuePage.SelectRevenueArticle(article);
        else revenuePage.ClearFocusedRevenueArticle();
        _chartBinding.Mark(revenuePage.FocusedRevenueArticle);
    }
}
