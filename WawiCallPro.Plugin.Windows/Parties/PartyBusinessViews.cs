using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugin.Windows;

/// <summary>Shared placeholder views that a goods-management plugin can explicitly offer.</summary>
public static class PartyBusinessViews
{
    internal const string Orders = "orders";
    internal const string TopItems = "top-items";

    public static IReadOnlyList<PluginViewDescriptor> Descriptors { get; } = Array.AsReadOnly<PluginViewDescriptor>(
    [
        new(Orders, "Aufträge zu Artikeln"),
        new("purchases", "Einkäufe"),
        new("master-data", "Stammdaten") { OpensPartyRecord = true },
        new(TopItems, "Top-Artikel"),
        new("projects", "Projekte"),
        new("open-items", "Offene Posten") { IsPlaceholder = true },
        new("payment-behavior", "Zahlungsverhalten") { IsPlaceholder = true },
        new("revenue-trend", "Umsatzentwicklung") { IsPlaceholder = true }
    ]);

    public static IReadOnlyList<PluginViewDescriptor> RecordViews { get; } = Array.AsReadOnly(
        Descriptors.Select(view => view.Id == "master-data" ? view with { ProvidesPartyRecordView = true } : view)
            .Append(new PluginViewDescriptor("documents", "Dokumente")).ToArray());

    public static async Task<IPluginViewLease> CreatePartyRecordAsync(IPartyRecordDirectory source, PartyKey selected, CancellationToken token)
    {
        var ownerKey = selected.OwnerExternalId is not { } ownerId ? selected
            : new PartyKey(selected.Company, selected.Kind == PartyKind.CustomerContact ? PartyKind.Customer : PartyKind.Supplier, ownerId);
        var parties = await source.GetRelatedPartiesAsync(ownerKey, token);
        token.ThrowIfCancellationRequested();
        return CreatePartyRecord(selected, parties);
    }

    public static IPluginViewLease CreatePartyRecord(PartyKey selected, System.Collections.Immutable.ImmutableArray<Party> parties,
        IReadOnlyList<PartyRecordSection>? sections = null)
    {
        var ownerKey = selected.OwnerExternalId is not { } ownerId ? selected
            : new PartyKey(selected.Company, selected.Kind == PartyKind.CustomerContact ? PartyKind.Customer : PartyKind.Supplier, ownerId);
        var owner = parties.SingleOrDefault(party => party.Key == ownerKey);
        var party = parties.SingleOrDefault(party => party.Key == selected);
        if (owner is null || party is null) throw new InvalidOperationException("Der Geschäftspartner ist nicht mehr verfügbar.");
        var contactKind = ownerKey.Kind == PartyKind.Customer ? PartyKind.CustomerContact : PartyKind.SupplierContact;
        var contacts = parties.Where(contact => contact.Key.Company == ownerKey.Company
            && contact.Key.Kind == contactKind && contact.Key.OwnerExternalId == ownerKey.ExternalId);
        var page = new PartyRecordPage();
        try
        {
            page.Bind(owner, party, contacts, sections ?? []);
            return new Lease(page);
        }
        catch { page.Dispose(); throw; }
    }

    public static async Task<IPluginViewLease> CreateDocumentsAsync(IBusinessDirectory directory, PartyKey owner, CancellationToken token)
    {
        if (directory is not IPartyDocumentSource documents) throw new NotSupportedException("Diese Warenwirtschaft stellt keine Dokumente bereit.");
        var party = await directory.GetPartyAsync(owner, token);
        if (party?.Key != owner) throw new InvalidOperationException("Der Geschäftspartner ist nicht mehr verfügbar.");
        var result = await documents.GetDocumentsAsync(owner, party.Number, token);
        token.ThrowIfCancellationRequested();
        var page = new PartyBusinessListPage();
        try { page.BindDocuments(result); return new Lease(page); }
        catch { page.Dispose(); throw; }
    }

    public static IPluginViewLease CreatePlaceholder(string id, PartyKey party)
    {
        var descriptor = Descriptors.FirstOrDefault(view => view.Id == id)
            ?? throw new NotSupportedException("Die Fachansicht ist nicht verfügbar.");
        return new Lease(new PartyBusinessPage(descriptor, party));
    }

    /// <summary>Opens the order view with the standard period and newest orders first.</summary>
    public static Task<IPluginViewLease> CreateOrdersAsync(IPartyOrderSource source, PartyKey party, DateOnly today,
        CancellationToken token) =>
        CreateOrdersAsync(source, party, today, token, IPluginConnectionConfiguration.DefaultOrderHistoryMonths);

    /// <summary>Loads the initial date range before handing the order view to the host.</summary>
    public static async Task<IPluginViewLease> CreateOrdersAsync(IPartyOrderSource source, PartyKey party, DateOnly today,
        CancellationToken token, int historyMonths, bool newestFirst = true)
    {
        var from = today.AddMonths(-historyMonths);
        var before = today.AddDays(1);
        var orders = await source.ReadOrdersAsync(party, from, before, token);
        token.ThrowIfCancellationRequested();
        var page = new PartyOrderPage();
        try { page.BindOrders(source, party, orders, from, before, newestFirst); return new Lease(page); }
        catch { page.Dispose(); throw; }
    }

    /// <summary>Ranks articles by ordered quantity and retains the corresponding orders.</summary>
    public static Task<IPluginViewLease> CreateTopArticlesAsync(IPartyOrderSource source, PartyKey party, DateOnly today, CancellationToken token) =>
        CreateTopArticlesAsync(source, null, party, today, token, IPluginConnectionConfiguration.DefaultOrderHistoryMonths, true);

    /// <summary>Offers article revenue alongside ordered quantities when the plugin supplies both.</summary>
    public static Task<IPluginViewLease> CreateTopArticlesAsync(IPartyOrderSource orders, IPartyArticleRevenueSource revenue,
        PartyKey party, DateOnly today, CancellationToken token) =>
        CreateTopArticlesAsync(orders, revenue, party, today, token, IPluginConnectionConfiguration.DefaultOrderHistoryMonths, true);

    public static async Task<IPluginViewLease> CreateTopArticlesAsync(IPartyOrderSource orders, IPartyArticleRevenueSource? revenue,
        PartyKey party, DateOnly today, CancellationToken token, int historyMonths, bool newestFirst)
    {
        var from = today.AddMonths(-historyMonths);
        var before = today.AddDays(1);

        async Task<PartyTopArticlesPeriod> ReadPeriodAsync(DateOnly start, DateOnly end, CancellationToken cancellation)
        {
            var orderRows = await orders.ReadOrdersAsync(party, start, end, cancellation).ConfigureAwait(false);
            var articles = await Task.Run(() => PartyTopArticles.RankForSnapshot(orderRows, cancellation), cancellation).ConfigureAwait(false);
            var revenueRows = revenue is null ? null : await revenue.ReadArticleRevenueAsync(party, start, end, cancellation).ConfigureAwait(false);
            return new(articles, revenueRows);
        }

        var period = await ReadPeriodAsync(from, before, token);
        token.ThrowIfCancellationRequested();
        var page = new PartyTopArticlesPage();
        try { page.Bind(period, from, before, newestFirst, ReadPeriodAsync); return new Lease(page); }
        catch { page.Dispose(); throw; }
    }

    /// <summary>Shows supplier purchases or the reason the source cannot associate them.</summary>
    public static async Task<IPluginViewLease> CreatePurchasesAsync(IPartyPurchaseSource? source, PartyKey party, DateOnly today, CancellationToken token)
    {
        var from = today.AddMonths(-12);
        var result = source is null ? new PartyBusinessList<PartyPurchase>([], "Diese Warenwirtschaft stellt keine Einkaufsbelege bereit.")
            : await source.ReadPurchasesAsync(party, from, today.AddDays(1), token);
        token.ThrowIfCancellationRequested();
        var page = new PartyBusinessListPage();
        try { page.BindPurchases(result, from, today); return new Lease(page); }
        catch { page.Dispose(); throw; }
    }

    public static async Task<IPluginViewLease> CreateSubscriptionTemplatesAsync(IPartySubscriptionTemplateSource source, PartyKey party,
        CancellationToken token)
    {
        var result = await source.ReadSubscriptionTemplatesAsync(party, token);
        token.ThrowIfCancellationRequested();
        var page = new PartyOrderPage();
        try { page.BindSubscriptionTemplates(result); return new Lease(page); }
        catch { page.Dispose(); throw; }
    }

    /// <summary>Shows projects resolved by the source or a reason why no association could be made.</summary>
    public static async Task<IPluginViewLease> CreateProjectsAsync(IPartyProjectSource? source, PartyKey party, DateOnly today, CancellationToken token)
    {
        var result = source is null ? new PartyBusinessList<PartyProject>([], "Diese Warenwirtschaft stellt keine Projektdaten bereit.")
            : await source.ReadProjectsAsync(party, today, token);
        token.ThrowIfCancellationRequested();
        var page = new PartyBusinessListPage();
        try { page.BindProjects(result); return new Lease(page); }
        catch { page.Dispose(); throw; }
    }

    public static async Task<IPluginViewLease> CreateOpenItemsAsync(IPartyOpenItemSource source, PartyKey party, DateOnly today,
        CancellationToken token)
    {
        var result = await source.ReadOpenItemsAsync(party, today, token);
        token.ThrowIfCancellationRequested();
        var page = new PartyOpenItemsPage();
        try { page.Bind(result, today); return new Lease(page); }
        catch { page.Dispose(); throw; }
    }

    public static async Task<IPluginViewLease> CreatePaymentBehaviorAsync(IPartyPaymentBehaviorSource source, PartyKey party,
        DateOnly today, CancellationToken token)
    {
        var result = await source.ReadPaymentBehaviorAsync(party, today, token);
        token.ThrowIfCancellationRequested();
        var page = new PartyPaymentBehaviorPage();
        try { page.Bind(result); return new Lease(page); }
        catch { page.Dispose(); throw; }
    }

    public static async Task<IPluginViewLease> CreateRevenueTrendAsync(IPartyRevenueTrendSource source, PartyKey party,
        DateOnly today, CancellationToken token)
    {
        var from = today.AddMonths(-12);
        var before = today.AddDays(1);
        var result = await source.ReadRevenueTrendAsync(party, from, before, token);
        token.ThrowIfCancellationRequested();
        var page = new PartyRevenueTrendPage();
        try { page.Bind(source, party, from, before, result); return new Lease(page); }
        catch { page.Dispose(); throw; }
    }

    private sealed class Lease(Control page) : IPluginViewLease, IPluginViewEditState
    {
        public Control View => page;
        public bool HasUnsavedChanges => page is PartyRecordPage { HasUnsavedChanges: true };
        public void Dispose() => page.Dispose();
    }
}
