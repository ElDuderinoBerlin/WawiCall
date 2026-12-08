using System.Collections.Immutable;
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
    private Func<DateOnly, DateOnly, CancellationToken, Task<PartyTopArticlesPeriod>>? _readPeriod;
    private CancellationTokenSource? _reload;
    private bool _hasRevenue;

    public PartyTopArticlesPage()
    {
        InitializeComponent();
        _chartBinding = new(revenueChart, ActivateRevenueArticle, showLegend: false,
            keyOf: point => _points.GetValueOrDefault(point));
        SizeFilterEditors();
    }

    internal void Bind(PartyTopArticlesPeriod period, DateOnly from, DateOnly before, bool newestFirst,
        Func<DateOnly, DateOnly, CancellationToken, Task<PartyTopArticlesPeriod>> readPeriod)
    {
        _readPeriod = readPeriod;
        fromEdit.DateTime = from.ToDateTime(TimeOnly.MinValue);
        toEdit.DateTime = before.AddDays(-1).ToDateTime(TimeOnly.MinValue);
        quantityPage.BindTopArticles(period.Quantities, from, before, newestFirst);
        _hasRevenue = period.Revenue is not null;
        modeLabel.Visible = modeEdit.Visible = _hasRevenue;
        if (period.Revenue is { } revenue)
        {
            revenuePage.BindArticleRevenue(revenue, from, before, newestFirst);
            revenuePage.RevenueCurrencyChanged += RevenuePage_RevenueCurrencyChanged;
            revenuePage.RevenueFilterChanged += RevenuePage_RevenueFilterChanged;
            UpdateChart(revenuePage.FocusedRevenueArticle?.CurrencyNumber);
        }
        modeEdit.SelectedIndex = 0;
        UpdateMode();
    }

    internal void GuardPeriodReads(IProductPluginRuntime runtime, IWawiCallPlugin plugin)
    {
        if (_readPeriod is not { } read) return;
        _readPeriod = (from, before, token) => runtime.UseAsync((current, activeToken) =>
        {
            if (!ReferenceEquals(current, plugin))
                throw new InvalidOperationException("Das Warenwirtschaftsplugin wurde gewechselt.");
            return read(from, before, activeToken);
        }, token);
    }

    private async void LoadArticles_Click(object? sender, EventArgs e)
    {
        if (_readPeriod is not { } read || _reload is not null) return;
        if (fromEdit.EditValue is not DateTime start || toEdit.EditValue is not DateTime end
            || start.Date > end.Date || end.Date == DateTime.MaxValue.Date)
        {
            ShowLoadStatus("Bitte einen gültigen Zeitraum eingeben.");
            return;
        }

        using var request = new CancellationTokenSource();
        _reload = request;
        fromEdit.Enabled = toEdit.Enabled = loadArticlesButton.Enabled = false;
        ShowLoadStatus("Artikel werden geladen …");
        try
        {
            var from = DateOnly.FromDateTime(start);
            var before = DateOnly.FromDateTime(end).AddDays(1);
            var period = await read(from, before, request.Token);
            if (request.IsCancellationRequested || IsDisposed) return;
            quantityPage.ShowTopArticles(period.Quantities, from, before);
            if (period.Revenue is { } revenue)
            {
                revenuePage.ShowArticleRevenue(revenue, from, before);
                RevenuePage_RevenueFilterChanged();
            }
            ShowLoadStatus("");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch
        {
            if (!request.IsCancellationRequested && !IsDisposed)
                ShowLoadStatus("Artikel konnten nicht geladen werden. Die bisherige Auswertung bleibt angezeigt.");
        }
        finally
        {
            _reload = null;
            if (!IsDisposed) fromEdit.Enabled = toEdit.Enabled = loadArticlesButton.Enabled = true;
        }
    }

    private void ShowLoadStatus(string text)
    {
        loadStatus.Text = text;
        loadStatus.Visible = text.Length > 0;
    }

    public void AttachLayout(Action<GridView, string> restore, Action<GridView, string> save)
    {
        quantityPage.AttachLayout(restore, save);
        if (_hasRevenue) revenuePage.AttachLayout(restore, save);
    }

    private void ModeEdit_SelectedIndexChanged(object sender, EventArgs e) => UpdateMode();

    private void ModeEdit_MetricsChanged(object sender, EventArgs e) => SizeFilterEditors();

    private void SizeFilterEditors()
    {
        var textWidth = modeEdit.Properties.Items.Cast<string>()
            .Max(text => TextRenderer.MeasureText(text, modeEdit.Font).Width);
        modeEdit.MaximumSize = new Size(textWidth + modeEdit.Font.Height * 3, 0);
        var dateWidth = TextRenderer.MeasureText(DateTime.Today.ToString("d"), fromEdit.Font).Width + LogicalToDeviceUnits(42);
        fromEdit.MaximumSize = toEdit.MaximumSize = new Size(dateWidth, 0);
    }

    private void UpdateMode()
    {
        var showRevenue = _hasRevenue && modeEdit.SelectedIndex == 1;
        quantityPage.Visible = !showRevenue;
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
                label += $" Â· {_points.Count + 1}";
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

internal sealed record PartyTopArticlesPeriod(ImmutableArray<PartyTopArticle> Quantities, PartyBusinessList<PartyArticleRevenue>? Revenue);
