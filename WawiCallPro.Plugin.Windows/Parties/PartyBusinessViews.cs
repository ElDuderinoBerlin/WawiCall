using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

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

    public static IPluginViewLease CreatePlaceholder(string id, PartyKey party)
    {
        var descriptor = Descriptors.FirstOrDefault(view => view.Id == id)
            ?? throw new NotSupportedException("Die Fachansicht ist nicht verfügbar.");
        return new Lease(new PartyBusinessPage(descriptor, party));
    }

    /// <summary>Loads the closed date range shown in the view before handing the read-only tab to the host.</summary>
    public static async Task<IPluginViewLease> CreateOrdersAsync(IPartyOrderSource source, PartyKey party, DateOnly today, CancellationToken token)
    {
        var from = today.AddMonths(-12);
        var before = today.AddDays(1);
        var orders = await source.ReadOrdersAsync(party, from, before, token);
        token.ThrowIfCancellationRequested();
        var page = new PartyOrderPage();
        try { page.BindOrders(orders, party.Kind, from, before); return new Lease(page); }
        catch { page.Dispose(); throw; }
    }

    /// <summary>Ranks articles by ordered quantity within each unit and retains their corresponding orders.</summary>
    public static async Task<IPluginViewLease> CreateTopArticlesAsync(IPartyOrderSource source, PartyKey party, DateOnly today, CancellationToken token)
    {
        var from = today.AddMonths(-12);
        var before = today.AddDays(1);
        var orders = await source.ReadOrdersAsync(party, from, before, token);
        var articles = await Task.Run(() => PartyTopArticles.RankForSnapshot(orders, token), token);
        token.ThrowIfCancellationRequested();
        var page = new PartyOrderPage();
        try { page.BindTopArticles(articles, from, before); return new Lease(page); }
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

    private sealed class Lease(Control page) : IPluginViewLease
    {
        public Control View => page;
        public void Dispose() => page.Dispose();
    }
}
