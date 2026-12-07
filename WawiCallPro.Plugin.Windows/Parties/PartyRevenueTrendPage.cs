using System.Globalization;
using DevExpress.Utils;
using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Base;
using DevExpress.XtraGrid.Views.Grid;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyRevenueTrendPage : XtraUserControl, IPartyChartView
{
    private const string GridLayoutKey = "PartyRevenueTrend-v1";
    private readonly PartyChartBinding _chartBinding;
    private readonly Dictionary<(string Series, string Period), TrendRow[]> _pointRows = [];
    private readonly List<int?> _currencies = [];
    private IPartyRevenueTrendSource? _source;
    private PartyKey? _party;
    private PartyRevenueTrend? _snapshot;
    private (DateOnly From, DateOnly Before) _loadedRange;
    private (string Series, string Period)? _selectedPoint;
    private TrendRow[] _displayRows = [];
    private CancellationTokenSource? _reload;
    private Action<GridView, string>? _saveLayout;
    private bool _updatingFilters;
    private bool _rangeChanged;

    public PartyRevenueTrendPage()
    {
        InitializeComponent();
        _chartBinding = new(chart, ActivateChartKey, showLegend: true, keyOf: point =>
            point.Tag is ValueTuple<string, string> key && _pointRows.TryGetValue(key, out var rows) && rows.Length > 0 ? key : null);
        view.FocusedRowObjectChanged += View_FocusedRowObjectChanged;
        FontChanged += FilterMetricsChanged;
        DpiChangedAfterParent += FilterMetricsChanged;
        FilterMetricsChanged(this, EventArgs.Empty);
    }

    private void FilterMetricsChanged(object? sender, EventArgs e)
    {
        var maximumWidth = Font.Height * 34;
        filters.MaximumSize = new Size(maximumWidth, 0);
    }

    internal void Bind(IPartyRevenueTrendSource source, PartyKey party, DateOnly from, DateOnly before, PartyRevenueTrend snapshot)
    {
        fromEdit.DateTime = from.ToDateTime(TimeOnly.MinValue);
        toEdit.DateTime = before.AddDays(-1).ToDateTime(TimeOnly.MinValue);
        periodEdit.SelectedIndex = 0;
        valueEdit.SelectedIndex = 0;
        chartTypeEdit.SelectedIndex = 0;
        AddColumn(nameof(TrendRow.DocumentDate), "Belegdatum", 110);
        AddColumn(nameof(TrendRow.Number), "Belegnummer", 116);
        AddColumn(nameof(TrendRow.Amount), "Betrag", 110);
        AddColumn(nameof(TrendRow.DocumentType), "Belegart", 160);
        AddColumn(nameof(TrendRow.Series), "Kennzahl", 145);
        AddColumn(nameof(TrendRow.Period), "Zeitraum", 95);
        AddColumn(nameof(TrendRow.Currency), "Währung", 82);
        view.Columns[nameof(TrendRow.Amount)].DisplayFormat.FormatType = FormatType.Numeric;
        view.Columns[nameof(TrendRow.Amount)].DisplayFormat.FormatString = "n2";
        _source = source;
        _party = party;
        ShowSnapshot(from, before, snapshot);
    }

    public void AttachLayout(Action<GridView, string> restore, Action<GridView, string> save)
    {
        restore(view, GridLayoutKey);
        _saveLayout = save;
    }

    void IPartyChartView.ApplyChartPreferences(PartyChartPreferences preferences)
    {
        _chartBinding.ApplyPreferences(preferences);
        var period = (int)preferences.Period;
        var value = preferences.GrossRevenue ? 1 : 0;
        var style = (int)preferences.RevenueChartType;
        if (periodEdit.SelectedIndex == period && valueEdit.SelectedIndex == value && chartTypeEdit.SelectedIndex == style) return;

        _updatingFilters = true;
        try
        {
            periodEdit.SelectedIndex = period;
            valueEdit.SelectedIndex = value;
            chartTypeEdit.SelectedIndex = style;
        }
        finally { _updatingFilters = false; }
        RenderSnapshot();
    }

    private void SaveLayout()
    {
        var save = _saveLayout;
        _saveLayout = null;
        save?.Invoke(view, GridLayoutKey);
    }

    private void ShowSnapshot(DateOnly from, DateOnly before, PartyRevenueTrend snapshot)
    {
        _loadedRange = (from, before);
        _rangeChanged = false;
        _snapshot = snapshot;
        _updatingFilters = true;
        try
        {
            var oldCurrency = currencyEdit.SelectedIndex >= 0 ? _currencies[currencyEdit.SelectedIndex] : null;
            _currencies.Clear();
            _currencies.AddRange(snapshot.Documents.Select(document => document.CurrencyNumber).Distinct()
                .OrderBy(currency => currency == 978 ? 0 : currency.HasValue ? 1 : 2).ThenBy(currency => currency));
            currencyEdit.Properties.Items.Clear();
            foreach (var currency in _currencies)
                currencyEdit.Properties.Items.Add(currency is int number ? PartyOrderPage.CurrencyName(number) : "Währung unbekannt");
            var index = oldCurrency.HasValue ? _currencies.IndexOf(oldCurrency) : -1;
            currencyEdit.SelectedIndex = _currencies.Count == 0 ? -1 : Math.Max(index, 0);
            currencyLabel.Visible = currencyEdit.Visible = _currencies.Count > 1;
        }
        finally { _updatingFilters = false; }
        RenderSnapshot();
    }

    private void RenderSnapshot()
    {
        if (_snapshot is not { } snapshot || _updatingFilters) return;
        var useGross = valueEdit.SelectedIndex == 1;
        var quarter = periodEdit.SelectedIndex == 1;
        var currency = currencyEdit.SelectedIndex < 0 ? null : _currencies[currencyEdit.SelectedIndex];
        var selected = snapshot.Documents.Where(item => item.CurrencyNumber == currency
                && (useGross || item.Series != PartyRevenueSeries.OpenBalances))
            .OrderByDescending(item => item.DocumentDate).ThenBy(item => item.Number, StringComparer.Ordinal).ToArray();
        _displayRows = selected.Select(item => new TrendRow(item.DocumentDate, item.Number, item.DocumentType,
            SeriesCaption(item.Series), PeriodCaption(item.DocumentDate, quarter),
            currency is int number ? PartyOrderPage.CurrencyName(number) : null,
            useGross ? item.GrossAmount : item.NetAmount)).ToArray();
        chart.Series.Clear();
        _pointRows.Clear();
        _selectedPoint = null;
        var notes = new List<string>();
        if (snapshot.Message is { Length: > 0 } message) notes.Add(message);
        if (snapshot.HasSalesAndOrders && selected.Length == 0) notes.Add("Keine Belege im gewählten Zeitraum.");
        if (!useGross && snapshot.HasOpenBalances) notes.Add("Aktuelle Belegreste sind in Brutto verfügbar.");
        else if (useGross && snapshot.HasOpenBalances) notes.Add($"Aktuelle Belegreste zum {snapshot.BalanceDate:d}, gruppiert nach Belegdatum.");

        var allPeriods = new List<string>();
        for (var period = PeriodStart(_loadedRange.From, quarter); period < _loadedRange.Before;)
        {
            allPeriods.Add(PeriodCaption(period, quarter));
            var months = quarter ? 3 : 1;
            if (period > DateOnly.MaxValue.AddMonths(-months)) break;
            period = period.AddMonths(months);
        }

        foreach (var kind in Enum.GetValues<PartyRevenueSeries>())
        {
            if (kind == PartyRevenueSeries.OpenBalances ? !useGross || !snapshot.HasOpenBalances : !snapshot.HasSalesAndOrders)
                continue;
            var caption = SeriesCaption(kind);
            var entries = selected.Where(item => item.Series == kind).ToArray();
            if (snapshot.Documents.Any(item => item.Series == kind && item.CurrencyNumber is null)
                || entries.Any(item => (useGross ? item.GrossAmount : item.NetAmount) is null))
            {
                notes.Add($"{caption} unvollständig. Einzelbelege stehen in der Liste.");
                continue;
            }
            if (currency is null || entries.Length == 0) continue;

            var byPeriod = _displayRows.Where(row => row.Series == caption).GroupBy(row => row.Period)
                .ToDictionary(group => group.Key, group => group.ToArray());
            var series = new Series(caption, ViewType.Line)
            {
                View = CreateTrendView(),
                ArgumentScaleType = ScaleType.Qualitative,
                ToolTipPointPattern = $"{{A}} · {caption}: {{V:n2}} {PartyOrderPage.CurrencyName(currency.Value)}"
            };
            foreach (var key in allPeriods)
            {
                var rows = byPeriod.GetValueOrDefault(key) ?? [];
                series.Points.Add(new SeriesPoint(key, (double)rows.Sum(row => row.Amount!.Value)) { Tag = (caption, key) });
                _pointRows.Add((caption, key), rows);
            }
            chart.Series.Add(series);
        }

        var showChart = chart.Series.Count > 0;
        chartTypeLabel.Visible = chartTypeEdit.Visible = showChart;
        chart.Visible = showChart;
        layout.RowStyles[2].SizeType = showChart ? SizeType.Percent : SizeType.AutoSize;
        layout.RowStyles[2].Height = showChart ? 58 : 0;
        statusLabel.Text = string.Join(" ", notes);
        view.Columns[nameof(TrendRow.Amount)].Caption = useGross ? "Brutto" : "Netto";
        _chartBinding.RefreshPoints();
        ShowDetails();
    }

    private SeriesViewBase CreateTrendView() => chartTypeEdit.SelectedIndex switch
    {
        1 => new AreaSeriesView { Transparency = 180, MarkerVisibility = DefaultBoolean.True },
        2 => new SideBySideBarSeriesView(),
        _ => new LineSeriesView { MarkerVisibility = DefaultBoolean.True }
    };

    private void ChartTypeEdit_SelectedIndexChanged(object sender, EventArgs e)
    {
        foreach (Series series in chart.Series)
            series.View = CreateTrendView();
        _chartBinding?.RefreshPoints();
    }

    private static DateOnly PeriodStart(DateOnly date, bool quarter) =>
        new(date.Year, quarter ? 1 + (date.Month - 1) / 3 * 3 : date.Month, 1);

    private static string PeriodCaption(DateOnly date, bool quarter) => quarter
        ? $"{date.Year:D4} Q{1 + (date.Month - 1) / 3}" : date.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static string SeriesCaption(PartyRevenueSeries kind) => kind switch
    {
        PartyRevenueSeries.Sales => "Umsatz",
        PartyRevenueSeries.Orders => "Auftragswert",
        _ => "Aktuelle Belegreste"
    };

    private void Chart_MouseClick(object sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) _chartBinding.ClickKey(FindChartKey(e));
    }

    private void ActivateChartKey(object? target, bool toggle)
    {
        _selectedPoint = target is ValueTuple<string, string> key && (!toggle || _selectedPoint != key) ? key : null;
        ShowDetails();
    }

    private (string Series, string Period)? FindChartKey(MouseEventArgs e)
    {
        var target = chartTypeEdit.SelectedIndex == 2
            ? chart.CalcHitInfo(e.Location, true).SeriesPoint?.Tag as (string Series, string Period)?
            : FindTrendMarker(e.Location);
        return target;
    }

    private (string Series, string Period)? FindTrendMarker(Point click)
    {
        if (chart.Diagram is not XYDiagram diagram || diagram.PointToDiagram(click).QualitativeArgument is not { } period)
            return null;

        // A foreground area can hit-test over another series' visible marker.
        var radius = chart.LogicalToDeviceUnits(8);
        var bestDistance = radius * radius + 1;
        (string Series, string Period)? nearest = null;
        foreach (Series series in chart.Series)
        {
            var key = (series.Name, period);
            if (!_pointRows.TryGetValue(key, out var rows) || rows.Length == 0) continue;
            var marker = diagram.DiagramToPoint(period, (double)rows.Sum(row => row.Amount!.Value));
            if (marker.Visibility != ControlCoordinatesVisibility.Visible) continue;
            var dx = marker.Point.X - click.X;
            var dy = marker.Point.Y - click.Y;
            var distance = dx * dx + dy * dy;
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            nearest = key;
        }
        return nearest;
    }

    private void ShowDetails()
    {
        var range = $"{_loadedRange.From:d} bis {_loadedRange.Before.AddDays(-1):d}";
        detailsLabel.Text = _selectedPoint is { } key ? $"{key.Period} · {key.Series} · {range}" : $"Alle Belege · {range}";
        grid.DataSource = _selectedPoint is { } point ? _pointRows[point] : _displayRows;
        _chartBinding.Mark(_selectedPoint);
    }

    private void View_FocusedRowObjectChanged(object sender, FocusedRowObjectChangedEventArgs e) =>
        _chartBinding.Mark(e.Row is TrendRow row ? (row.Series, row.Period) : _selectedPoint);

    private void DisplayFilter_SelectedIndexChanged(object sender, EventArgs e) => RenderSnapshot();

    private void DateFilter_EditValueChanged(object sender, EventArgs e)
    {
        if (_source is null) return;
        _rangeChanged = true;
        reloadTimer.Stop();
        _reload?.Cancel();
        if (Visible) reloadTimer.Start();
    }

    private void RevenueTrend_VisibleChanged(object sender, EventArgs e)
    {
        if (_source is null || Disposing || IsDisposed) return;
        if (Visible) { if (_rangeChanged) reloadTimer.Start(); }
        else StopReload();
    }

    private async void ReloadTimer_Tick(object sender, EventArgs e)
    {
        reloadTimer.Stop();
        if (_source is not { } source || _party is not { } party) return;
        if (fromEdit.EditValue is not DateTime start || toEdit.EditValue is not DateTime end
            || start.Date > end.Date || end.Date == DateTime.MaxValue.Date)
        {
            statusLabel.Text = "Bitte einen gültigen Zeitraum eingeben.";
            return;
        }
        var from = DateOnly.FromDateTime(start);
        var before = DateOnly.FromDateTime(end).AddDays(1);
        if ((from, before) == _loadedRange && _snapshot is { HasSalesAndOrders: true })
        {
            _rangeChanged = false;
            RenderSnapshot();
            return;
        }
        using var request = new CancellationTokenSource();
        _reload = request;
        statusLabel.Text = "Belege werden geladen …";
        try
        {
            var result = await source.ReadRevenueTrendAsync(party, from, before, request.Token);
            if (!request.IsCancellationRequested && !IsDisposed && ReferenceEquals(request, _reload))
                ShowSnapshot(from, before, result);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch
        {
            if (!request.IsCancellationRequested && !IsDisposed && ReferenceEquals(request, _reload))
                statusLabel.Text = "Belege konnten nicht geladen werden.";
        }
        finally
        {
            if (ReferenceEquals(request, _reload)) _reload = null;
        }
    }

    private void StopReload()
    {
        reloadTimer.Stop();
        _reload?.Cancel();
    }

    private void View_CustomColumnDisplayText(object sender, CustomColumnDisplayTextEventArgs e)
    {
        if (e.Value is null or DBNull) e.DisplayText = "–";
    }

    private void AddColumn(string field, string caption, int width) => view.Columns.AddVisible(field, caption).Width = width;

    private sealed record TrendRow(DateOnly DocumentDate, string Number, string DocumentType, string Series, string Period,
        string? Currency, decimal? Amount);
}
