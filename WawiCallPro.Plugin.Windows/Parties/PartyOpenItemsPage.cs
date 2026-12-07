using DevExpress.Utils;
using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Base;
using DevExpress.XtraGrid.Views.Grid;
using WawiCallPro.Interfaces.Directory;

using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyOpenItemsPage : XtraUserControl, IPartyChartView
{
    void IPartyChartView.ApplyChartPreferences(PartyChartPreferences preferences)
    {
        _chartBinding.ApplyPreferences(preferences);
    }

    private const string GridLayoutKey = "PartyOpenItems-v1";
    private readonly PartyChartBinding _chartBinding;
    private readonly List<int?> _currencies = [];
    private readonly List<int> _visibleBuckets = [];
    private OpenItemRow[] _rows = [];
    private DateOnly _today;
    private bool _changingCurrency;
    private Action<GridView, string>? _saveLayout;

    public PartyOpenItemsPage()
    {
        InitializeComponent();
        _chartBinding = new(chart, ActivateDueBucket, showLegend: true);
        view.FocusedRowObjectChanged += View_FocusedRowObjectChanged;
    }

    internal void Bind(PartyBusinessList<PartyOpenItem> result, DateOnly today)
    {
        _today = today;
        var message = result.Message ?? (result.Items.IsEmpty ? "Keine offenen Verkaufsbelege vorhanden." : "");
        sourceLabel.Text = string.IsNullOrEmpty(message)
            ? "Quelle: Lexware-Verkaufsbelege"
            : $"Quelle: Lexware-Verkaufsbelege · {message}";
        summaryLabel.Text = $"Stand {_today:d}";
        AddColumn(nameof(OpenItemRow.Number), "Belegnummer", 115);
        AddColumn(nameof(OpenItemRow.DocumentType), "Belegart", 145);
        AddColumn(nameof(OpenItemRow.DocumentDate), "Belegdatum", 110);
        AddColumn(nameof(OpenItemRow.DueDate), "Fällig am", 165);
        AddColumn(nameof(OpenItemRow.State), "Status", 135);
        AddColumn(nameof(OpenItemRow.Amount), "Belegrest", 108);
        AddColumn(nameof(OpenItemRow.CurrencyText), "Währung", 82);
        view.Columns[nameof(OpenItemRow.Amount)].VisibleIndex = 1;
        view.Columns[nameof(OpenItemRow.Amount)].DisplayFormat.FormatType = FormatType.Numeric;
        view.Columns[nameof(OpenItemRow.Amount)].DisplayFormat.FormatString = "n2";
        _rows = result.Items.Select(item => new OpenItemRow(item.Number, item.DocumentType, item.DocumentDate, item.DueDate,
            item.IsDueDateCalculated, item.RemainingAmount, item.CurrencyNumber,
            item.CurrencyNumber is { } currency ? PartyOrderPage.CurrencyName(currency) : "–",
            item.State == PartyReceivableState.PartiallyPaid ? "Teilbezahlt" : "Offen",
            AgingBucket(item.DueDate, today))).ToArray();
        _currencies.AddRange(_rows.Select(row => row.Currency).Distinct()
            .OrderBy(currency => currency == 978 ? 0 : currency.HasValue ? 1 : 2).ThenBy(currency => currency));
        grid.DataSource = _rows;
        grid.ForceInitialize();
        if (_currencies.Count == 0) return;
        filters.Visible = true;
        foreach (var currency in _currencies)
            currencyEdit.Properties.Items.Add(currency is int number ? PartyOrderPage.CurrencyName(number) : "Währung unbekannt");
        currencyLabel.Visible = currencyEdit.Visible = _currencies.Count > 1;
        currencyEdit.SelectedIndex = 0;
        SizeFilterEditors();
    }

    public void AttachLayout(Action<GridView, string> restore, Action<GridView, string> save)
    {
        restore(view, GridLayoutKey);
        _saveLayout = save;
    }

    private void SaveLayout()
    {
        var save = _saveLayout;
        _saveLayout = null;
        save?.Invoke(view, GridLayoutKey);
    }

    private void CurrencyEdit_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (currencyEdit.SelectedIndex < 0) return;
        var currency = _currencies[currencyEdit.SelectedIndex];
        var rows = _rows.Where(row => row.Currency == currency).ToArray();
        var buckets = rows.GroupBy(row => row.Bucket).OrderBy(group => group.Key).ToArray();
        _changingCurrency = true;
        try
        {
            _visibleBuckets.Clear();
            _visibleBuckets.AddRange(buckets.Select(bucket => bucket.Key));
            dueEdit.Properties.Items.Clear();
            dueEdit.Properties.Items.Add("Alle Fälligkeiten");
            foreach (var bucket in buckets) dueEdit.Properties.Items.Add(BucketCaption(bucket.Key));
            dueEdit.SelectedIndex = 0;
        }
        finally { _changingCurrency = false; }

        var currencyName = currencyEdit.Text;
        var known = rows.Where(row => row.Amount.HasValue).ToArray();
        var total = known.Sum(row => row.Amount!.Value);
        summaryLabel.Text = currency is null || known.Length == 0
            ? $"Belegrest nicht verfügbar · Stand {_today:d}"
            : $"{(known.Length == rows.Length ? "Belegrest" : "Bekannter Belegrest")} {total:N2} {currencyName} · Stand {_today:d}";
        chart.Series.Clear();
        if (currency.HasValue && total > 0)
        {
            var ring = new Series("Fälligkeit", ViewType.Doughnut) { ArgumentScaleType = ScaleType.Qualitative };
            ring.LegendTextPattern = "{A}";
            ring.ToolTipPointPattern = $"{{A}}: {{V:n2}} {currencyName} ({{VP:p0}})";
            ring.Label.TextPattern = "{VP:p0}";
            if (ring.Label is PieSeriesLabel label) label.Position = PieSeriesLabelPosition.Inside;
            foreach (var bucket in buckets)
            {
                var amount = bucket.Sum(row => row.Amount ?? 0m);
                if (amount > 0) ring.Points.Add(new SeriesPoint(BucketCaption(bucket.Key), (double)amount));
            }
            chart.Series.Add(ring);
        }
        var showChart = chart.Series.Count > 0;
        chart.Visible = showChart;
        layout.RowStyles[2].SizeType = showChart ? SizeType.Percent : SizeType.AutoSize;
        layout.RowStyles[2].Height = showChart ? 42 : 0;
        UpdateChartLabels();
        _chartBinding.RefreshPoints();
        dueEdit.Visible = dueLabel.Visible = true;
        SizeFilterEditors();
        view.RefreshData();
        _chartBinding.Mark(null);
    }

    private void Chart_MouseClick(object sender, MouseEventArgs e) => _chartBinding.Click(e);

    private void ActivateDueBucket(object? key, bool toggle)
    {
        var index = key is string argument ? dueEdit.Properties.Items.IndexOf(argument) : 0;
        if (index >= 0) dueEdit.SelectedIndex = toggle && dueEdit.SelectedIndex == index ? 0 : index;
    }

    private void Chart_MetricsChanged(object sender, EventArgs e) => UpdateChartLabels();

    private void UpdateChartLabels()
    {
        if (chart.IsDisposed || chart.Disposing || chart.Series.Count == 0) return;
        var ring = chart.Series[0];
        ring.LabelsVisibility = chart.Height >= ring.Points.Count * Font.Height * 2
            ? DefaultBoolean.True : DefaultBoolean.False;
    }

    private void View_CustomRowFilter(object sender, RowFilterEventArgs e)
    {
        if (_changingCurrency || currencyEdit.SelectedIndex < 0) return;
        var row = _rows[e.ListSourceRow];
        if (row.Currency == _currencies[currencyEdit.SelectedIndex]
            && (dueEdit.SelectedIndex <= 0 || row.Bucket == _visibleBuckets[dueEdit.SelectedIndex - 1])) return;
        e.Visible = false;
        e.Handled = true;
    }

    private void DueEdit_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_changingCurrency) return;
        view.RefreshData();
        _chartBinding.Mark(dueEdit.SelectedIndex > 0 ? dueEdit.EditValue : null);
    }

    private void View_FocusedRowObjectChanged(object sender, FocusedRowObjectChangedEventArgs e) =>
        _chartBinding.Mark(e.Row is OpenItemRow row ? BucketCaption(row.Bucket) : null);

    private void View_CustomColumnDisplayText(object sender, CustomColumnDisplayTextEventArgs e)
    {
        if (e.Value is null or DBNull) e.DisplayText = "–";
        else if (e.Column.FieldName == nameof(OpenItemRow.DueDate) && e.Value is DateOnly date)
        {
            var suffix = e.ListSourceRowIndex >= 0 && e.ListSourceRowIndex < _rows.Length
                && _rows[e.ListSourceRowIndex].IsDueDateCalculated ? " (berechnet)" : "";
            e.DisplayText = $"{date:d}{suffix}";
        }
    }

    private void AddColumn(string field, string caption, int width) => view.Columns.AddVisible(field, caption).Width = width;

    private void FilterEditor_MetricsChanged(object sender, EventArgs e) => SizeFilterEditors();

    private void SizeFilterEditors()
    {
        foreach (var edit in new[] { currencyEdit, dueEdit })
        {
            if (edit.Properties.Items.Count == 0) continue;
            var width = edit.Properties.Items.Cast<string>().Max(item => TextRenderer.MeasureText(item, edit.Font).Width);
            edit.MaximumSize = new Size(width + edit.Font.Height * 3, 0);
        }
    }

    private static int AgingBucket(DateOnly? due, DateOnly today)
    {
        return (today.DayNumber - due?.DayNumber) switch
        {
            < 0 => 0, 0 => 1, <= 30 => 2, <= 60 => 3, <= 90 => 4, > 90 => 5, _ => 6
        };
    }

    private static string BucketCaption(int bucket) => bucket switch
    {
        0 => "Noch nicht fällig", 1 => "Heute fällig", 2 => "1–30 Tage überfällig", 3 => "31–60 Tage überfällig",
        4 => "61–90 Tage überfällig", 5 => "Über 90 Tage überfällig", _ => "Fälligkeit unbekannt"
    };

    private sealed record OpenItemRow(string Number, string DocumentType, DateOnly DocumentDate, DateOnly? DueDate,
        bool IsDueDateCalculated, decimal? Amount, int? Currency, string CurrencyText, string State, int Bucket);
}
