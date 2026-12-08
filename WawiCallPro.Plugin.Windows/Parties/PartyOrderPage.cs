using System.Collections.Immutable;
using System.ComponentModel;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraGrid.Views.Base;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyOrderPage : XtraUserControl
{
    private Action<GridView, string>? _saveLayout;
    private string? _layoutKey;
    private bool _topArticles;
    private bool _articleRevenue;
    private Func<DateOnly, DateOnly, CancellationToken, Task<ImmutableArray<PartyOrder>>>? _readOrders;
    private bool _ordersNewestFirst;
    private CancellationTokenSource? _orderLoad;

    internal event Action<int?>? RevenueCurrencyChanged;
    internal event Action? RevenueFilterChanged;

    public PartyOrderPage()
    {
        InitializeComponent();
        layout.SizeChanged += Layout_SizeChanged;
        FontChanged += Layout_SizeChanged;
        DpiChangedAfterParent += Layout_SizeChanged;
        Layout_SizeChanged(layout, EventArgs.Empty);
    }

    private void Layout_SizeChanged(object? sender, EventArgs e)
    {
        var width = layout.ClientSize.Width - layout.Padding.Horizontal;
        if (_readOrders is not null) LayoutOrderFilters(width);
        foreach (var label in new[] { periodLabel, masterCaption, detailCaption })
        {
            var available = new Size(Math.Max(1, width - label.Margin.Horizontal), 0);
            if (label.MaximumSize != available) label.MaximumSize = available;
        }
    }

    private void LayoutOrderFilters(int width)
    {
        var dateWidth = TextRenderer.MeasureText(DateTime.Today.ToString("d"), fromEdit.Font).Width + LogicalToDeviceUnits(42);
        var dates = new Size(dateWidth, 0);
        if (fromEdit.MaximumSize != dates) fromEdit.MaximumSize = toEdit.MaximumSize = dates;
        var requiredWidth = 2 * dateWidth + fromLabel.GetPreferredSize(Size.Empty).Width
            + toLabel.GetPreferredSize(Size.Empty).Width + LogicalToDeviceUnits(30);
        var filters = new Size(requiredWidth, 0);
        if (orderFilters.MaximumSize != filters) orderFilters.MaximumSize = filters;
        var wrap = width - orderFilters.Margin.Horizontal < requiredWidth;
        var toCell = new TableLayoutPanelCellPosition(wrap ? 1 : 3, wrap ? 1 : 0);
        var buttonCell = new TableLayoutPanelCellPosition(0, wrap ? 2 : 1);
        if (orderFilters.GetCellPosition(toEdit) == toCell && orderFilters.GetCellPosition(loadOrdersButton) == buttonCell) return;
        orderFilters.SuspendLayout();
        orderFilters.SetCellPosition(toLabel, new TableLayoutPanelCellPosition(wrap ? 0 : 2, toCell.Row));
        orderFilters.SetCellPosition(toEdit, toCell);
        orderFilters.SetCellPosition(loadOrdersButton, buttonCell);
        orderFilters.ColumnStyles[1].Width = wrap ? 100 : 50;
        orderFilters.ColumnStyles[3].Width = wrap ? 0 : 50;
        orderFilters.ResumeLayout(true);
    }

    internal void BindOrders(IPartyOrderSource source, PartyKey party, ImmutableArray<PartyOrder> orders, DateOnly from, DateOnly before, bool newestFirst)
    {
        _ordersNewestFirst = newestFirst;
        _layoutKey = "PartyOrders-v1";
        _readOrders = (start, end, token) => source.ReadOrdersAsync(party, start, end, token);
        orderFilters.Visible = true;
        LayoutOrderFilters(layout.ClientSize.Width - layout.Padding.Horizontal);
        fromEdit.DateTime = from.ToDateTime(TimeOnly.MinValue);
        toEdit.DateTime = before.AddDays(-1).ToDateTime(TimeOnly.MinValue);
        masterCaption.Text = party.Kind == PartyKind.Customer ? "Auftragsbestätigungen" : "Bestellungen";
        detailCaption.Visible = detailGrid.Visible = false;
        layout.RowStyles[3].Height = 100;
        layout.RowStyles[5].SizeType = SizeType.AutoSize;
        AddColumn(masterView, nameof(PartyOrder.Number), "Belegnummer", 150);
        AddColumn(masterView, nameof(PartyOrder.EntryDate), "Erfasst am", 120);
        AddColumn(masterView, nameof(PartyOrder.Status), "Status", 125);
        AddColumn(masterView, nameof(PartyOrder.GrossTotal), "Betrag brutto", 110);
        AddColumn(masterView, nameof(PartyOrder.CurrencyNumber), "Währung", 80);
        ConfigureEmbeddedPositions();
        ShowOrders(orders, from, before);
        SortOrdersByDate();
    }

    internal void GuardOrderReads(IProductPluginRuntime runtime, IWawiCallPlugin plugin)
    {
        if (_readOrders is not { } read) return;
        _readOrders = (from, before, token) => runtime.UseAsync((current, activeToken) =>
        {
            if (!ReferenceEquals(current, plugin))
                throw new InvalidOperationException("Das Warenwirtschaftsplugin wurde gewechselt.");
            return read(from, before, activeToken);
        }, token);
    }

    private void SortOrdersByDate()
    {
        masterView.SortInfo.ClearAndAddRange(
            [new(masterView.Columns[nameof(PartyOrder.EntryDate)], _ordersNewestFirst
                ? DevExpress.Data.ColumnSortOrder.Descending : DevExpress.Data.ColumnSortOrder.Ascending)]);
    }

    private void ShowOrders(ImmutableArray<PartyOrder> orders, DateOnly from, DateOnly before)
    {
        masterCaption.Visible = masterGrid.Visible = !orders.IsEmpty;
        periodLabel.Text = orders.IsEmpty ? $"Keine Belege im Zeitraum {from:d} bis {before.AddDays(-1):d}."
            : $"{orders.Length} {(orders.Length == 1 ? "Beleg" : "Belege")} · {from:d} bis {before.AddDays(-1):d}";
        masterGrid.DataSource = new BindingList<OrderRow>(orders.Select(order => new OrderRow(order)).ToList());
        masterGrid.ForceInitialize();
    }

    private async void LoadOrders_Click(object? sender, EventArgs e)
    {
        if (_readOrders is not { } read || _orderLoad is not null) return;
        if (fromEdit.EditValue is not DateTime start || toEdit.EditValue is not DateTime end
            || start.Date > end.Date || end.Date == DateTime.MaxValue.Date)
        {
            periodLabel.Text = "Bitte einen gültigen Zeitraum eingeben.";
            return;
        }

        var from = DateOnly.FromDateTime(start);
        var before = DateOnly.FromDateTime(end).AddDays(1);
        using var request = new CancellationTokenSource();
        _orderLoad = request;
        orderFilters.Enabled = false;
        masterCaption.Visible = masterGrid.Visible = false;
        periodLabel.Text = "Belege werden geladen …";
        try
        {
            var orders = await read(from, before, request.Token);
            if (!request.IsCancellationRequested && !IsDisposed) ShowOrders(orders, from, before);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch
        {
            if (!request.IsCancellationRequested && !IsDisposed)
                periodLabel.Text = "Belege konnten nicht geladen werden.";
        }
        finally
        {
            _orderLoad = null;
            if (!IsDisposed) orderFilters.Enabled = true;
        }
    }

    private void CancelOrderLoad() => _orderLoad?.Cancel();

    private void ConfigureEmbeddedPositions()
    {
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.Number), "Pos.", 55);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.ArticleNumber), "Artikel-Nr.", 100);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.Description), "Bezeichnung", 190);
        orderPositionsView.Columns[nameof(PartyOrderPosition.Description)].ColumnEdit = positionDescriptionEdit;
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.Quantity), "Menge", 75);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.Unit), "Einheit", 68);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.UnitPrice), "Einzelpreis", 95);
        AddColumn(orderPositionsView, nameof(PartyOrderPosition.NetLineTotal), "Zeilensumme netto", 110);
        masterView.OptionsDetail.EnableMasterViewMode = true;
    }

    internal void BindSubscriptionTemplates(PartyBusinessList<PartySubscriptionTemplate> result)
    {
        _layoutKey = "PartySubscriptionTemplates-v1";
        masterCaption.Text = "Abo-Vorlagen";
        masterCaption.Visible = masterGrid.Visible = !result.Items.IsEmpty;
        detailCaption.Visible = detailGrid.Visible = false;
        layout.RowStyles[3].Height = 100;
        layout.RowStyles[5].SizeType = SizeType.AutoSize;
        periodLabel.Text = result.Message ?? (result.Items.IsEmpty ? "Keine Abo-Vorlagen vorhanden." : "");
        periodLabel.Visible = periodLabel.Text.Length != 0;
        AddColumn(masterView, nameof(SubscriptionTemplateRow.Number), "Vorlagennummer", 130);
        AddColumn(masterView, nameof(SubscriptionTemplateRow.StartsOn), "Abo-Beginn", 115);
        AddColumn(masterView, nameof(SubscriptionTemplateRow.EndsOn), "Abo-Ende", 115);
        AddColumn(masterView, nameof(SubscriptionTemplateRow.Status), "Status", 105);
        AddColumn(masterView, nameof(SubscriptionTemplateRow.GrossTotal), "Betrag brutto", 110);
        AddColumn(masterView, nameof(SubscriptionTemplateRow.CurrencyNumber), "Währung", 80);
        ConfigureEmbeddedPositions();
        masterGrid.DataSource = new BindingList<SubscriptionTemplateRow>(result.Items.Select(item => new SubscriptionTemplateRow(item)).ToList());
        masterGrid.ForceInitialize();
    }

    internal void BindTopArticles(ImmutableArray<PartyTopArticle> articles, DateOnly from, DateOnly before, bool newestFirst)
    {
        _topArticles = true;
        _layoutKey = "PartyTopArticles-v1";
        masterCaption.Text = "Top-Artikel nach bestellter Menge je Einheit";
        detailCaption.Text = "Aufträge zum Artikel";
        _ordersNewestFirst = newestFirst;
        AddColumn(masterView, nameof(PartyTopArticle.ArticleNumber), "Artikel-Nr.", 105);
        AddColumn(masterView, nameof(PartyTopArticle.Unit), "Einheit", 75);
        AddColumn(masterView, nameof(PartyTopArticle.Quantity), "Menge", 75);
        AddColumn(masterView, nameof(PartyTopArticle.Description), "Bezeichnung", 220);
        AddColumn(detailView, nameof(PartyArticleOrder.Number), "Belegnummer", 130);
        AddColumn(detailView, nameof(PartyArticleOrder.Quantity), "Menge", 75);
        AddColumn(detailView, nameof(PartyArticleOrder.EntryDate), "Erfasst am", 120);
        ApplyArticleDocumentSort();
        ShowTopArticles(articles, from, before);
    }

    internal void ShowTopArticles(ImmutableArray<PartyTopArticle> articles, DateOnly from, DateOnly before)
    {
        periodLabel.Text = articles.IsEmpty ? $"Keine auswertbaren Artikel im Zeitraum {from:d} bis {before.AddDays(-1):d}."
            : $"{from:d} bis {before.AddDays(-1):d}";
        masterGrid.DataSource = articles.ToArray();
        masterGrid.ForceInitialize();
        UpdateDetail();
    }

    public void AttachLayout(Action<GridView, string> restore, Action<GridView, string> save)
    {
        if (_layoutKey is null) return;
        restore(masterView, _layoutKey + "-Master");
        if (_readOrders is not null) SortOrdersByDate();
        restore(_topArticles || _articleRevenue ? detailView : orderPositionsView, _layoutKey + "-Detail");
        ApplyArticleDocumentSort();
        _saveLayout = save;
    }

    private void ApplyArticleDocumentSort()
    {
        var dateField = _topArticles ? nameof(PartyArticleOrder.EntryDate) : nameof(PartyArticleRevenueDocument.Date);
        if ((_topArticles || _articleRevenue) && detailView.Columns[dateField] is { } dateColumn)
            detailView.SortInfo.ClearAndAddRange([new(dateColumn, _ordersNewestFirst
                ? DevExpress.Data.ColumnSortOrder.Descending : DevExpress.Data.ColumnSortOrder.Ascending)]);
    }

    private void SaveLayouts()
    {
        if (_saveLayout is not { } save) return;
        _saveLayout = null;
        save(masterView, _layoutKey + "-Master");
        save(_topArticles || _articleRevenue ? detailView : orderPositionsView, _layoutKey + "-Detail");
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
        if (_articleRevenue)
        {
            var article = masterView.GetFocusedRow() as PartyArticleRevenue;
            detailGrid.DataSource = article?.Documents.ToArray() ?? [];
            RevenueCurrencyChanged?.Invoke(article?.CurrencyNumber);
        }
    }

    internal void BindArticleRevenue(PartyBusinessList<PartyArticleRevenue> revenue, DateOnly from, DateOnly before, bool newestFirst)
    {
        _articleRevenue = true;
        _layoutKey = "PartyArticleRevenue-v1";
        masterCaption.Text = "Artikelumsatz";
        detailCaption.Text = "Umsatzbelege zum Artikel";
        _ordersNewestFirst = newestFirst;
        AddColumn(masterView, nameof(PartyArticleRevenue.ArticleNumber), "Artikel-Nr.", 105);
        AddColumn(masterView, nameof(PartyArticleRevenue.Description), "Bezeichnung", 190);
        masterView.OptionsHint.ShowCellHints = true;
        AddColumn(masterView, nameof(PartyArticleRevenue.CurrencyNumber), "Währung", 80);
        AddColumn(masterView, nameof(PartyArticleRevenue.NetAmount), "Netto", 95);
        AddColumn(masterView, nameof(PartyArticleRevenue.GrossAmount), "Brutto", 95);
        AddColumn(masterView, nameof(PartyArticleRevenue.SharePercent), "Umsatzanteil", 115);
        var share = masterView.Columns[nameof(PartyArticleRevenue.SharePercent)];
        share.ColumnEdit = shareProgressEdit;
        share.DisplayFormat.FormatType = DevExpress.Utils.FormatType.Numeric;
        share.DisplayFormat.FormatString = "0.##' %'";
        masterView.CustomRowCellEdit += MasterView_RevenueShareCellEdit;
        masterView.ColumnFilterChanged += MasterView_RevenueColumnFilterChanged;

        AddColumn(detailView, nameof(PartyArticleRevenueDocument.Number), "Belegnummer", 125);
        AddColumn(detailView, nameof(PartyArticleRevenueDocument.Date), "Belegdatum", 110);
        AddColumn(detailView, nameof(PartyArticleRevenueDocument.Kind), "Belegart", 130);
        AddColumn(detailView, nameof(PartyArticleRevenueDocument.NetAmount), "Netto", 95);
        AddColumn(detailView, nameof(PartyArticleRevenueDocument.GrossAmount), "Brutto", 95);
        detailView.CustomColumnDisplayText += OrderView_CustomColumnDisplayText;
        ApplyArticleDocumentSort();
        ShowArticleRevenue(revenue, from, before);
    }

    internal void ShowArticleRevenue(PartyBusinessList<PartyArticleRevenue> revenue, DateOnly from, DateOnly before)
    {
        var dates = $"{from:d} bis {before.AddDays(-1):d}";
        var availability = revenue.Message ?? (revenue.Items.IsEmpty ? "Keine auswertbaren Umsatzbelege." : null);
        periodLabel.Text = availability is null ? dates : $"{dates} · {availability}";
        masterView.Columns[nameof(PartyArticleRevenue.GrossAmount)].Visible = revenue.Items.Any(row => row.GrossAmount.HasValue);
        detailView.Columns[nameof(PartyArticleRevenueDocument.GrossAmount)].Visible =
            revenue.Items.Any(row => row.GrossAmount.HasValue || row.Documents.Any(document => document.GrossAmount.HasValue));
        masterGrid.DataSource = revenue.Items.ToArray();
        masterGrid.ForceInitialize();
        UpdateDetail();
    }

    private void MasterView_RevenueShareCellEdit(object sender, CustomRowCellEditEventArgs e)
    {
        // Signed values remain visible even where a progress bar cannot represent the percentage.
        if (e.Column.FieldName == nameof(PartyArticleRevenue.SharePercent)
            && masterView.GetRow(e.RowHandle) is PartyArticleRevenue { SharePercent: not (>= 0 and <= 100) })
            e.RepositoryItem = shareTextEdit;
    }

    private void MasterView_RevenueColumnFilterChanged(object? sender, EventArgs e) => RevenueFilterChanged?.Invoke();

    internal IEnumerable<PartyArticleRevenue> FilteredRevenueArticles() =>
        Enumerable.Range(0, masterView.DataRowCount).Select(masterView.GetRow).OfType<PartyArticleRevenue>();

    internal PartyArticleRevenue? FocusedRevenueArticle => masterView.GetFocusedRow() as PartyArticleRevenue;

    internal void ClearFocusedRevenueArticle() => masterView.FocusedRowHandle = DevExpress.XtraGrid.GridControl.InvalidRowHandle;

    internal void SelectRevenueArticle(PartyArticleRevenue article)
    {
        if (masterGrid.DataSource is not PartyArticleRevenue[] rows) return;
        var index = Array.IndexOf(rows, article);
        if (index < 0) return;
        var row = masterView.GetRowHandle(index);
        if (!masterView.IsDataRow(row)) return;
        masterView.FocusedRowHandle = row;
        masterView.MakeRowVisible(row);
    }

    /// <summary>Returns the selected order's positions even when its detail row is collapsed.</summary>
    public IReadOnlyList<PartyOrderPosition> ReadFocusedOrderPositions() =>
        masterView.GetFocusedRow() switch
        {
            OrderRow order => order.Positions,
            SubscriptionTemplateRow template => template.Positions,
            _ => []
        };

    private void MasterView_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyData != Keys.Enter || ReadFocusedOrderPositions().Count == 0) return;
        var row = masterView.FocusedRowHandle;
        if (masterView.GetMasterRowExpanded(row)) masterView.CollapseMasterRow(row);
        else masterView.ExpandMasterRow(row, 0);
        e.Handled = true;
    }

    private static void OrderView_CustomColumnDisplayText(object sender, CustomColumnDisplayTextEventArgs e)
    {
        if (e.Column.FieldName == nameof(PartyOrder.CurrencyNumber) && e.Value is int currency)
            e.DisplayText = CurrencyName(currency);
        else if (e.Column.FieldName is nameof(PartyOrder.GrossTotal) or nameof(PartyOrderPosition.UnitPrice)
            or nameof(PartyOrderPosition.NetLineTotal) or nameof(PartyArticleRevenue.NetAmount) or nameof(PartyArticleRevenue.GrossAmount)
            && e.Value is decimal amount)
            e.DisplayText = amount.ToString("#,0.00##");
        else if (e.Value is null or DBNull) e.DisplayText = "–";
    }

    internal static string CurrencyName(int currency) => currency switch
    {
        978 => "EUR", 840 => "USD", 756 => "CHF", 826 => "GBP", > 0 => currency.ToString("D3"), _ => "–"
    };

    private sealed class OrderRow(PartyOrder order)
    {
        public string Number => order.Number;
        public DateOnly EntryDate => order.EntryDate;
        public string? Status => order.Status;
        public decimal? GrossTotal => order.GrossTotal;
        public int? CurrencyNumber => order.CurrencyNumber;
        public List<PartyOrderPosition> Positions { get; } = order.Positions.ToList();
    }

    private sealed class SubscriptionTemplateRow(PartySubscriptionTemplate template)
    {
        public string? Number => template.Number;
        public DateOnly? StartsOn => template.StartsOn;
        public DateOnly? EndsOn => template.EndsOn;
        public string? Status => template.Closed switch { true => "Abgeschlossen", false => "Offen", _ => null };
        public decimal? GrossTotal => template.GrossTotal;
        public int? CurrencyNumber => template.CurrencyNumber;
        public List<PartyOrderPosition> Positions { get; } = template.Positions.ToList();
    }
}
