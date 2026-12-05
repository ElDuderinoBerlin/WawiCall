using DevExpress.XtraEditors;
using DevExpress.XtraCharts;
using DevExpress.XtraGrid.Views.Base;
using DevExpress.XtraGrid.Views.Grid;
using WawiCallPro.Interfaces.Directory;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyBusinessListPage : XtraUserControl
{
    private Action<GridView, string>? _saveLayout;
    private string? _layoutKey;

    public PartyBusinessListPage() => InitializeComponent();

    internal void BindPurchases(PartyBusinessList<PartyPurchase> result, DateOnly from, DateOnly today)
    {
        AddColumn(nameof(PurchaseRow.Number), "Belegnummer", 150);
        AddColumn(nameof(PurchaseRow.Type), "Belegart", 160);
        AddColumn(nameof(PurchaseRow.Date), "Erfasst am", 120);
        var rows = result.Items.Select(row => new PurchaseRow(row.Number, row.Kind switch
        {
            PartyPurchaseKind.Order => "Bestellung",
            PartyPurchaseKind.GoodsReceipt => "Wareneingang",
            _ => "Eingangsrechnung"
        }, row.Date)).ToArray();
        var period = $"{from:d} bis {today:d}";
        Bind(rows, "PartyPurchases-v1", result.Message ?? (rows.Length == 0 ? $"Keine Einkaufsbelege im Zeitraum {period}." : period));
    }

    private void Bind<T>(T[] rows, string layoutKey, string message)
    {
        _layoutKey = layoutKey;
        status.Text = message;
        status.Visible = message.Length != 0;
        grid.DataSource = rows;
        grid.ForceInitialize();
    }

    internal void BindDocuments(PartyBusinessList<PartyDocument> result)
    {
        AddColumn(nameof(PartyDocument.Name), "Dokument", 240);
        AddColumn(nameof(PartyDocument.Description), "Beschreibung", 220);
        AddColumn(nameof(PartyDocument.Reference), "Vorgang", 125);
        AddColumn(nameof(PartyDocument.Date), "Datum", 125);
        var message = result.IsComplete && result.Items.IsEmpty
            ? string.Join(" · ", new[] { "Keine Dokumente gefunden.", result.Message }.OfType<string>())
            : result.Message ?? "";
        Bind(result.Items.ToArray(), "PartyDocuments-v1", message);
    }

    internal void BindProjects(PartyBusinessList<PartyProject> result)
    {
        AddColumn(nameof(ProjectRow.Number), "Projekt-Nr.", 115);
        AddColumn(nameof(ProjectRow.Type), "Status", 140);
        AddColumn(nameof(ProjectRow.Name), "Bezeichnung", 200);
        AddColumn(nameof(ProjectRow.Description), "Beschreibung", 220);
        view.Columns[nameof(ProjectRow.Description)].ColumnEdit = projectDescriptionEdit;
        AddColumn(nameof(ProjectRow.StartedOn), "Beginn", 110);
        AddColumn(nameof(ProjectRow.EndedOn), "Ende", 110);
        view.OptionsView.RowAutoHeight = true;
        view.OptionsView.ColumnHeaderAutoHeight = DevExpress.Utils.DefaultBoolean.True;
        var rows = result.Items.Select(row => new ProjectRow(row.Number, row.Completed switch
        {
            true => "Abgeschlossen",
            false => "Offen",
            _ => "Status unbekannt"
        }, row.Name, row.Description, row.StartedOn, row.EndedOn)).ToArray();
        Bind(rows, "PartyProjects-v1", result.Message ?? (rows.Length == 0 ? "Keine Projekte vorhanden." : ""));
        if (rows.Length == 0) return;

        var counts = rows.GroupBy(row => row.Type).ToDictionary(group => group.Key, group => group.Count());
        var series = new Series("Projektstatus", ViewType.Doughnut) { ArgumentScaleType = ScaleType.Qualitative };
        series.LegendTextPattern = "{A} ({V})";
        series.ToolTipPointPattern = "{A}: {V} ({VP:p0})";
        series.Label.TextPattern = "{VP:p0}";
        series.LabelsVisibility = DevExpress.Utils.DefaultBoolean.True;
        if (series.Label is PieSeriesLabel label) label.Position = PieSeriesLabelPosition.Inside;
        projectFilter.Properties.Items.Add("Alle Projekte");
        foreach (var category in new[] { "Abgeschlossen", "Offen", "Status unbekannt" })
        {
            if (!counts.TryGetValue(category, out var count)) continue;
            series.Points.Add(new SeriesPoint(category, count));
            projectFilter.Properties.Items.Add(category);
        }
        projectChart.Series.Add(series);
        layout.RowStyles[1].SizeType = SizeType.Percent;
        layout.RowStyles[1].Height = 42;
        layout.RowStyles[3].Height = 58;
        projectChart.Visible = projectFilter.Visible = true;
        SizeProjectFilter();
        view.CustomRowFilter += ProjectView_CustomRowFilter;
        projectFilter.SelectedIndex = 0;
    }

    private void ProjectChart_MouseClick(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || projectChart.CalcHitInfo(e.Location, true).SeriesPoint is not { } point)
            return;
        var index = projectFilter.Properties.Items.IndexOf(point.Argument);
        if (index > 0) projectFilter.SelectedIndex = projectFilter.SelectedIndex == index ? 0 : index;
    }

    private void ProjectFilter_SelectedIndexChanged(object sender, EventArgs e) => view.RefreshData();

    private void ProjectView_CustomRowFilter(object sender, RowFilterEventArgs e)
    {
        if (projectFilter.SelectedIndex <= 0 ||
            Equals(projectFilter.EditValue, view.GetListSourceRowCellValue(e.ListSourceRow, nameof(ProjectRow.Type)))) return;
        e.Visible = false;
        e.Handled = true;
    }

    private void ProjectFilter_MetricsChanged(object sender, EventArgs e) => SizeProjectFilter();

    private void SizeProjectFilter()
    {
        if (projectFilter.Properties.Items.Count == 0) return;
        var width = projectFilter.Properties.Items.Cast<string>()
            .Max(text => TextRenderer.MeasureText(text, projectFilter.Font).Width);
        projectFilter.MaximumSize = new Size(width + projectFilter.Font.Height * 3, 0);
    }

    public void AttachLayout(Action<GridView, string> restore, Action<GridView, string> save)
    {
        if (_layoutKey is not { } key) return;
        restore(view, key);
        _saveLayout = save;
    }

    private void SaveLayout()
    {
        if (_saveLayout is { } save && _layoutKey is { } key)
        {
            _saveLayout = null;
            save(view, key);
        }
    }

    private void AddColumn(string field, string caption, int width) => view.Columns.AddVisible(field, caption).Width = width;

    private sealed record PurchaseRow(string Number, string Type, DateOnly Date);
    private sealed record ProjectRow(string? Number, string Type, string? Name, string? Description, DateOnly? StartedOn, DateOnly? EndedOn);
}
