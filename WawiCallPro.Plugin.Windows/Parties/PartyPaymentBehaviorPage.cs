using DevExpress.Utils;
using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Base;
using DevExpress.XtraGrid.Views.Grid;
using WawiCallPro.Interfaces.Directory;

using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyPaymentBehaviorPage : XtraUserControl, IPartyChartView
{
    void IPartyChartView.ApplyChartPreferences(PartyChartPreferences preferences)
    {
        _deviationBinding.ApplyPreferences(preferences);
        _punctualityBinding.ApplyPreferences(preferences);
    }

    private const string GridLayoutKey = "PartyPaymentBehavior-v1";
    private readonly PartyChartBinding _deviationBinding;
    private readonly PartyChartBinding _punctualityBinding;
    private PaymentRow[] _rows = [];
    private int? _paymentYear;
    private Action<GridView, string>? _saveLayout;

    public PartyPaymentBehaviorPage()
    {
        InitializeComponent();
        _deviationBinding = new(deviationChart, ActivatePaymentYear, showLegend: false);
        _punctualityBinding = new(punctualityChart, ActivatePaymentYear, showLegend: false);
        view.FocusedRowObjectChanged += View_FocusedRowObjectChanged;
    }

    internal void Bind(PartyBusinessList<PartyPaymentDocument> result)
    {
        var message = result.Message ?? (result.Items.IsEmpty ? "Keine Rechnungen vorhanden." : "");
        sourceLabel.Text = string.IsNullOrEmpty(message) ? "Zahlungen laut Lexware-Verkaufsbelegen" : message;
        AddColumn(nameof(PaymentRow.Number), "Belegnummer", 115);
        AddColumn(nameof(PaymentRow.Status), "Status", 125);
        AddColumn(nameof(PaymentRow.DeviationDays), "Abweichung", 105);
        AddColumn(nameof(PaymentRow.DueDate), "Fällig am", 155);
        AddColumn(nameof(PaymentRow.PaidOn), "Bezahlt am", 112);
        AddColumn(nameof(PaymentRow.DocumentDate), "Belegdatum", 112);
        AddColumn(nameof(PaymentRow.DocumentType), "Belegart", 145);
        AddColumn(nameof(PaymentRow.GrossAmount), "Bruttobetrag", 115);
        AddColumn(nameof(PaymentRow.Currency), "Währung", 80);
        view.Columns[nameof(PaymentRow.GrossAmount)].DisplayFormat.FormatType = FormatType.Numeric;
        view.Columns[nameof(PaymentRow.GrossAmount)].DisplayFormat.FormatString = "n2";
        _rows = result.Items.Select(item => new PaymentRow(item.Number, item.DocumentType, item.DocumentDate, item.DueDate,
            item.IsDueDateCalculated, item.PaidOn, item.DeviationDays, item.GrossAmount,
            item.CurrencyNumber is int currency ? PartyOrderPage.CurrencyName(currency) : null,
            PaymentStatus(item))).ToArray();
        grid.DataSource = _rows;
        grid.ForceInitialize();
        var years = _rows.Where(row => row.PaidOn.HasValue).Select(row => row.PaidOn!.Value.Year).Distinct().Order().ToArray();
        yearEdit.Properties.Items.Add("Gesamter Zeitraum");
        foreach (var year in years.Reverse()) yearEdit.Properties.Items.Add(year.ToString());
        yearFilter.Visible = years.Length > 0;
        yearEdit.SelectedIndex = 0;
        SizeYearEditor();
        BindCharts();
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

    private void BindCharts()
    {
        var periods = _rows.Where(row => row.DeviationDays.HasValue && row.PaidOn.HasValue)
            .GroupBy(row => row.PaidOn!.Value.Year).OrderBy(group => group.Key).ToArray();
        if (periods.Length == 0) return;
        var deviation = new Series("Ø Abweichung", ViewType.Bar) { ArgumentScaleType = ScaleType.Qualitative };
        var punctuality = new Series("Pünktlichkeitsquote", ViewType.Bar) { ArgumentScaleType = ScaleType.Qualitative };
        deviation.ToolTipPointPattern = "{A}: {V:n1} Tage";
        punctuality.ToolTipPointPattern = "{A}: {V:p1}";
        foreach (var period in periods)
        {
            var sample = period.Select(row => row.DeviationDays!.Value).ToArray();
            deviation.Points.Add(new SeriesPoint(period.Key.ToString(), sample.Average()));
            punctuality.Points.Add(new SeriesPoint(period.Key.ToString(), (double)sample.Count(days => days <= 0) / sample.Length));
        }
        deviationChart.Series.Add(deviation);
        punctualityChart.Series.Add(punctuality);
        _deviationBinding.RefreshPoints();
        _punctualityBinding.RefreshPoints();
        if (punctualityChart.Diagram is XYDiagram diagram)
        {
            diagram.AxisY.Label.TextPattern = "{V:p0}";
            diagram.AxisY.WholeRange.SetMinMaxValues(0d, 1d);
            diagram.AxisY.NumericScaleOptions.AutoGrid = false;
            diagram.AxisY.NumericScaleOptions.GridSpacing = 0.25;
        }
        charts.Visible = true;
        layout.RowStyles[3].SizeType = SizeType.Percent;
        layout.RowStyles[3].Height = 48;
    }

    private void YearEdit_SelectedIndexChanged(object sender, EventArgs e)
    {
        _paymentYear = int.TryParse(yearEdit.Text, out var year) ? year : null;
        var sample = _rows.Where(MatchesYear).Select(row => row.DeviationDays).OfType<int>().Order().ToArray();
        if (sample.Length == 0)
        {
            sampleLabel.Text = "Keine auswertbaren Zahlungen";
            punctualityLabel.Text = "Pünktlichkeitsquote –";
            meanLabel.Text = "Ø Abweichung –";
            medianLabel.Text = "Median –";
        }
        else
        {
            var middle = sample.Length / 2;
            var median = ((decimal)sample[(sample.Length - 1) / 2] + sample[middle]) / 2;
            var average = sample.Average(days => (decimal)days);
            sampleLabel.Text = $"Ausgewertete Zahlungen {sample.Length:N0}";
            punctualityLabel.Text = $"Pünktlichkeitsquote {(decimal)sample.Count(days => days <= 0) / sample.Length:P1}";
            meanLabel.Text = $"Ø Abweichung {FormatDays(average)}";
            medianLabel.Text = $"Median {FormatDays(median)}";
        }
        view.RefreshData();
        MarkChartYear(_paymentYear);
    }

    private bool MatchesYear(PaymentRow row) => _paymentYear is null || row.PaidOn?.Year == _paymentYear;

    private void Chart_MouseClick(object sender, MouseEventArgs e)
    {
        (ReferenceEquals(sender, deviationChart) ? _deviationBinding : _punctualityBinding).Click(e);
    }

    private void ActivatePaymentYear(object? key, bool toggle)
    {
        var index = key is string argument ? yearEdit.Properties.Items.IndexOf(argument) : 0;
        if (index >= 0) yearEdit.SelectedIndex = toggle && yearEdit.SelectedIndex == index ? 0 : index;
    }

    private void View_FocusedRowObjectChanged(object sender, FocusedRowObjectChangedEventArgs e) =>
        MarkChartYear(e.Row is PaymentRow { DeviationDays: not null, PaidOn: { } date } ? date.Year : null);

    private void MarkChartYear(int? year)
    {
        _deviationBinding.Mark(year?.ToString());
        _punctualityBinding.Mark(year?.ToString());
    }

    private void View_CustomRowFilter(object sender, RowFilterEventArgs e)
    {
        if (MatchesYear(_rows[e.ListSourceRow])) return;
        e.Visible = false;
        e.Handled = true;
    }

    private void View_CustomColumnDisplayText(object sender, CustomColumnDisplayTextEventArgs e)
    {
        if (e.Value is null or DBNull) e.DisplayText = "–";
        else if (e.Column.FieldName == nameof(PaymentRow.DeviationDays) && e.Value is int days)
            e.DisplayText = FormatDays(days);
        else if (e.Column.FieldName == nameof(PaymentRow.DueDate) && e.Value is DateOnly date)
        {
            var suffix = e.ListSourceRowIndex >= 0 && e.ListSourceRowIndex < _rows.Length
                && _rows[e.ListSourceRowIndex].IsDueDateCalculated ? " (berechnet)" : "";
            e.DisplayText = $"{date:d}{suffix}";
        }
    }

    private static string FormatDays(decimal days) => $"{days:+0.##;-0.##;0} {(Math.Abs(days) == 1m ? "Tag" : "Tage")}";

    private static string PaymentStatus(PartyPaymentDocument item) => item.State switch
    {
        PartyPaymentState.Paid when item.DeviationDays is <= 0 => "Pünktlich",
        PartyPaymentState.Paid when item.DeviationDays is > 0 => "Verspätet",
        PartyPaymentState.Paid => "Bezahlt",
        PartyPaymentState.PartiallyPaid => "Teilbezahlt",
        _ => "Offen"
    };

    private void AddColumn(string field, string caption, int width) => view.Columns.AddVisible(field, caption).Width = width;

    private void YearEdit_MetricsChanged(object sender, EventArgs e) => SizeYearEditor();

    private void SizeYearEditor()
    {
        if (yearEdit.Properties.Items.Count == 0) return;
        var width = yearEdit.Properties.Items.Cast<string>().Max(item => TextRenderer.MeasureText(item, yearEdit.Font).Width);
        yearEdit.MaximumSize = new Size(width + yearEdit.Font.Height * 3, 0);
    }

    private sealed record PaymentRow(string Number, string DocumentType, DateOnly DocumentDate, DateOnly? DueDate,
        bool IsDueDateCalculated, DateOnly? PaidOn, int? DeviationDays, decimal? GrossAmount, string? Currency, string Status);
}
