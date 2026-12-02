using System.Collections.Immutable;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Grid;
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
        detailCaption.Text = "Artikel zum Auftrag";
        periodLabel.Text = orders.IsEmpty ? $"Keine Belege im Zeitraum {from:d} bis {before.AddDays(-1):d}."
            : $"{from:d} bis {before.AddDays(-1):d}";
        AddColumn(masterView, nameof(PartyOrder.Number), "Belegnummer", 150);
        AddColumn(masterView, nameof(PartyOrder.EntryDate), "Erfasst am", 120);
        AddColumn(detailView, nameof(PartyOrderPosition.Number), "Pos.", 55);
        AddColumn(detailView, nameof(PartyOrderPosition.ArticleNumber), "Artikel-Nr.", 125);
        AddColumn(detailView, nameof(PartyOrderPosition.Description), "Bezeichnung", 220);
        AddColumn(detailView, nameof(PartyOrderPosition.Quantity), "Menge", 85);
        AddColumn(detailView, nameof(PartyOrderPosition.Unit), "Einheit", 70);
        masterGrid.DataSource = orders.ToArray();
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
        restore(detailView, _layoutKey + "-Detail");
        _saveLayout = save;
    }

    private void SaveLayouts()
    {
        if (_saveLayout is not { } save) return;
        _saveLayout = null;
        save(masterView, _layoutKey + "-Master");
        save(detailView, _layoutKey + "-Detail");
    }

    private static void AddColumn(GridView view, string field, string caption, int width)
    {
        var column = view.Columns.AddVisible(field, caption);
        column.Width = width;
        column.AppearanceHeader.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
    }

    private void MasterView_FocusedRowObjectChanged(object sender, DevExpress.XtraGrid.Views.Base.FocusedRowObjectChangedEventArgs e) => UpdateDetail();

    private void UpdateDetail()
    {
        var selected = masterView.GetFocusedRow();
        detailGrid.DataSource = _topArticles
            ? (selected as PartyTopArticle)?.Orders.ToArray() ?? Array.Empty<PartyArticleOrder>()
            : (selected as PartyOrder)?.Positions.ToArray() ?? Array.Empty<PartyOrderPosition>();
    }
}
