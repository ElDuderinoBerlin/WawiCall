using System.Collections.Immutable;
using System.ComponentModel;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraGrid.Views.Base;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyOrderPage : XtraUserControl
{
    private Action<GridView, string>? _saveLayout;
    private string? _layoutKey;
    private bool _topArticles;

    public PartyOrderPage() => InitializeComponent();

    internal void BindOrders(ImmutableArray<PartyOrder> orders, PartyKind role, DateOnly from, DateOnly before)
    {
        _layoutKey = "PartyOrders-v1";
        masterCaption.Text = role == PartyKind.Customer ? "Auftragsbestätigungen" : "Bestellungen";
        detailCaption.Visible = detailGrid.Visible = false;
        layout.RowStyles[2].Height = 100;
        layout.RowStyles[4].SizeType = SizeType.AutoSize;
        periodLabel.Text = orders.IsEmpty ? $"Keine Belege im Zeitraum {from:d} bis {before.AddDays(-1):d}."
            : $"{orders.Length} {(orders.Length == 1 ? "Beleg" : "Belege")} · {from:d} bis {before.AddDays(-1):d}";
        AddColumn(masterView, nameof(PartyOrder.Number), "Belegnummer", 150);
        AddColumn(masterView, nameof(PartyOrder.EntryDate), "Erfasst am", 120);
        AddColumn(masterView, nameof(PartyOrder.Status), "Status", 125);
        AddColumn(masterView, nameof(PartyOrder.GrossTotal), "Betrag brutto", 110);
        AddColumn(masterView, nameof(PartyOrder.CurrencyNumber), "Währung", 80);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.Number), "Pos.", 55);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.ArticleNumber), "Artikel-Nr.", 100);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.Description), "Bezeichnung", 190);
        orderPositionsView.Columns[nameof(PartyOrderPosition.Description)].ColumnEdit = positionDescriptionEdit;
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.Quantity), "Menge", 75);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.Unit), "Einheit", 68);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.UnitPrice), "Einzelpreis", 95);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.NetLineTotal), "Zeilensumme netto", 110);
        masterView.OptionsDetail.EnableMasterViewMode = true;
        masterGrid.DataSource = new BindingList<OrderRow>(orders.Select(order => new OrderRow(order)).ToList());
        masterGrid.ForceInitialize();
        UpdateDetail();
    }

    internal void BindTopArticles(ImmutableArray<PartyTopArticle> articles, DateOnly from, DateOnly before)
    {
        _topArticles = true;
        _layoutKey = "PartyTopArticles-v1";
        masterCaption.Text = "Top-Artikel nach bestellter Menge je Einheit";
        detailCaption.Text = "Aufträge zum Artikel";
        periodLabel.Text = articles.IsEmpty ? $"Keine auswertbaren Artikel im Zeitraum {from:d} bis {before.AddDays(-1):d}."
            : $"{from:d} bis {before.AddDays(-1):d}";
        AddColumn(masterView, nameof(PartyTopArticle.ArticleNumber), "Artikel-Nr.", 105);
        AddColumn(masterView, nameof(PartyTopArticle.Unit), "Einheit", 75);
        AddColumn(masterView, nameof(PartyTopArticle.Quantity), "Menge", 75);
        AddColumn(masterView, nameof(PartyTopArticle.Description), "Bezeichnung", 220);
        AddColumn(detailView, nameof(PartyArticleOrder.Number), "Belegnummer", 130);
        AddColumn(detailView, nameof(PartyArticleOrder.Quantity), "Menge", 75);
        AddColumn(detailView, nameof(PartyArticleOrder.EntryDate), "Erfasst am", 120);
        masterGrid.DataSource = articles.ToArray();
        masterGrid.ForceInitialize();
        UpdateDetail();
    }

    public void AttachLayout(Action<GridView, string> restore, Action<GridView, string> save)
    {
        if (_layoutKey is null) return;
        restore(masterView, _layoutKey + "-Master");
        restore(_topArticles ? detailView : orderPositionsView, _layoutKey + "-Detail");
        _saveLayout = save;
    }

    private void SaveLayouts()
    {
        if (_saveLayout is not { } save) return;
        _saveLayout = null;
        save(masterView, _layoutKey + "-Master");
        save(_topArticles ? detailView : orderPositionsView, _layoutKey + "-Detail");
    }

    private static void AddColumn(GridView view, string field, string caption, int width)
    {
        var column = view.Columns.AddVisible(field, caption);
        column.Width = width;
        column.AppearanceHeader.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
    }

    private void MasterView_FocusedRowObjectChanged(object sender, FocusedRowObjectChangedEventArgs e) => UpdateDetail();

    private void UpdateDetail()
    {
        if (_topArticles)
            detailGrid.DataSource = (masterView.GetFocusedRow() as PartyTopArticle)?.Orders.ToArray() ?? Array.Empty<PartyArticleOrder>();
    }

    /// <summary>Returns the selected order's positions even when its detail row is collapsed.</summary>
    public IReadOnlyList<PartyOrderPosition> ReadFocusedOrderPositions() =>
        masterView.GetFocusedRow() is OrderRow row ? row.Positions : [];

    private void MasterView_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyData != Keys.Enter || masterView.GetFocusedRow() is not OrderRow { Positions.Count: > 0 }) return;
        var row = masterView.FocusedRowHandle;
        if (masterView.GetMasterRowExpanded(row)) masterView.CollapseMasterRow(row);
        else masterView.ExpandMasterRow(row, 0);
        e.Handled = true;
    }

    private static void OrderView_CustomColumnDisplayText(object sender, CustomColumnDisplayTextEventArgs e)
    {
        if (e.Column.FieldName == nameof(PartyOrder.CurrencyNumber) && e.Value is int currency)
            e.DisplayText = currency switch
            {
                978 => "EUR", 840 => "USD", 756 => "CHF", 826 => "GBP", > 0 => currency.ToString("D3"), _ => "–"
            };
        else if (e.Column.FieldName is nameof(PartyOrder.GrossTotal) or nameof(PartyOrderPosition.UnitPrice)
            or nameof(PartyOrderPosition.NetLineTotal) && e.Value is decimal amount)
            e.DisplayText = amount.ToString("#,0.00##");
        else if (e.Value is null or DBNull) e.DisplayText = "–";
    }

    private sealed class OrderRow(PartyOrder order)
    {
        public string Number => order.Number;
        public DateOnly EntryDate => order.EntryDate;
        public string? Status => order.Status;
        public decimal? GrossTotal => order.GrossTotal;
        public int? CurrencyNumber => order.CurrencyNumber;
        public List<PartyOrderPosition> Positions { get; } = order.Positions.ToList();
    }
}
