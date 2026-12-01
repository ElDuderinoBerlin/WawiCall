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
        new("open-items", "Offene Posten"),
        new("payment-behavior", "Zahlungsverhalten"),
        new("revenue-trend", "Umsatzentwicklung")
    ]);

    public static IPluginViewLease CreatePlaceholder(string id, PartyKey party)
    {
        var descriptor = Descriptors.FirstOrDefault(view => view.Id == id)
            ?? throw new NotSupportedException("Die Fachansicht ist nicht verfügbar.");
        return new Lease(new PartyBusinessPage(descriptor, party));
    }

    private sealed class Lease(PartyBusinessPage page) : IPluginViewLease
    {
        public Control View => page;
        public void Dispose() => page.Dispose();
    }
}
