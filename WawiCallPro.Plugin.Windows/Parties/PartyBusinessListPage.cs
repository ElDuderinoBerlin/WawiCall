using DevExpress.XtraEditors;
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
        AddColumn(nameof(ProjectRow.Type), "Status", 110);
        AddColumn(nameof(ProjectRow.Name), "Bezeichnung", 200);
        AddColumn(nameof(ProjectRow.StartedOn), "Beginn", 110);
        AddColumn(nameof(ProjectRow.EndedOn), "Ende", 110);
        var rows = result.Items.Select(row => new ProjectRow(row.Number, row.Completed switch
        {
            true => "Abgeschlossen",
            false => "Offen",
            _ => "Unbekannt"
        }, row.Name, row.StartedOn, row.EndedOn)).ToArray();
        Bind(rows, "PartyProjects-v1", result.Message ?? (rows.Length == 0 ? "Keine Projekte vorhanden." : ""));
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
    private sealed record ProjectRow(string? Number, string Type, string? Name, DateOnly? StartedOn, DateOnly? EndedOn);
}
