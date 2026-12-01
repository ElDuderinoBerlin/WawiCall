#if WAWI_APP_TEST_HOOKS
using System.Collections.Immutable;
using Quantarix.Plugin.Abstractions;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;
using WawiCallPro.Plugin.Windows;
using WawiCallPro.Utilities.Plugins;

namespace WawiCallPro.App.Diagnostics;

internal sealed class ComPartyViewsFixture :
    IProductPluginRuntime, IProductPluginSelection, IWawiCallPlugin, IWawiCallPluginWorkspaces,
    IWawiCallPluginViews, IAsyncWawiCallPluginViews, IBusinessDirectory, IPartyOrderSource, IPartyPurchaseSource, IPartyProjectSource
{
    public LexwareProductLine ProductLine { get; }
    private readonly ImmutableArray<Company> _companies;
    private readonly ImmutableArray<Party> _parties;

    public ComPartyViewsFixture(LexwareProductLine productLine)
    {
        ProductLine = productLine;
        _companies = [new(new(productLine, "native-party-views", "a"), "COM-Testmandant A"),
            new(new(productLine, "native-party-views", "b"), "COM-Testmandant B")];
        _parties = _companies.SelectMany(company => new[]
        {
            new Party { Key = new(company.Key, PartyKind.Customer, "sample-customer"), Number = "0007", DisplayName = "Testkunde" },
            new Party { Key = new(company.Key, PartyKind.Supplier, "sample-supplier"), Number = "0007", DisplayName = "Testlieferant" }
        }).ToImmutableArray();
    }

    public bool IsLoaded => true;
    public string ActivePluginId => ProductPluginIds.JtlWawi;
    public IReadOnlyList<ProductPluginChoice> GetAvailablePlugins() => [new(ActivePluginId, Name, "1.0")];
    public Task SwitchAsync(string id, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The COM fixture uses a single isolated source.");
    public Task<T> UseAsync<T>(Func<IWawiCallPlugin, CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return operation(this, cancellationToken);
    }

    public string Name => "COM-Testquelle";
    public Version Version { get; } = new(1, 0);
    public IBusinessDirectory Directory => this;
    public void Initialize(IPluginHost host) { }
    public void Configure(IWawiCallHostServices services) { }
    public void Shutdown() { }
    public void Execute() => throw new NotSupportedException();
    public IPluginLifetimeResource CreatePartySearch(IPartySearchWorkspaceFactory factory) => factory.Create();
    public IReadOnlyList<PluginViewDescriptor> GetViews() => PartyBusinessViews.Descriptors;
    public IPluginViewLease CreateView(string id, PartyKey party) => PartyBusinessViews.CreatePlaceholder(id, party);
    public Task<IPluginViewLease> CreateViewAsync(string id, PartyKey party, CancellationToken cancellationToken) =>
        id switch
        {
            "orders" => PartyBusinessViews.CreateOrdersAsync(this, party, new(2026, 12, 1), cancellationToken),
            "top-items" => PartyBusinessViews.CreateTopArticlesAsync(this, party, new(2026, 12, 1), cancellationToken),
            "purchases" => PartyBusinessViews.CreatePurchasesAsync(this, party, new(2026, 12, 1), cancellationToken),
            "projects" => PartyBusinessViews.CreateProjectsAsync(this, party, new(2026, 12, 1), cancellationToken),
            _ => Task.FromResult(CreateView(id, party))
        };

    public Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_parties.Any(record => record.Key == party)) throw new InvalidOperationException("Unknown test party.");
        var prefix = party.Company.ExternalId + "-" + party.Kind;
        var date = new DateOnly(2026, 11, 12);
        ImmutableArray<PartyOrder> orders =
        [
            new(1, prefix + "-01", date, [new("1", 1, prefix + "-Artikel", "Testartikel", "Stück", 2m)]),
            new(2, prefix + "-02", date.AddDays(-1),
                [new("1", 2, prefix + "-Zweitartikel", "Zweiter Testartikel", "Stück", 1m),
                 new("2", 1, prefix + "-Artikel", "Testartikel", "Stück", 3m)])
        ];
        return Task.FromResult(orders.Where(order => order.EntryDate >= from && order.EntryDate < before).ToImmutableArray());
    }

    public Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken cancellationToken = default) => Task.FromResult(_companies);
    public Task<PartyBusinessList<PartyPurchase>> ReadPurchasesAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = party.Kind == PartyKind.Customer ? new PartyBusinessList<PartyPurchase>([], "Für Kunden fehlt die Zuordnung zu Einkaufsbelegen.")
            : new([new("EK-01", from.AddDays(1), PartyPurchaseKind.Order, null),
                new("WE-01", from.AddDays(1), PartyPurchaseKind.GoodsReceipt, null),
                new("RE-01", from.AddDays(1), PartyPurchaseKind.Invoice, null)]);
        return Task.FromResult(result);
    }
    public Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken cancellationToken = default) =>
        Task.FromResult(new CapabilitySet(ImmutableDictionary<BusinessFeature, CapabilitySupport>.Empty
            .Add(BusinessFeature.Customers, new(FeatureAvailability.Supported))
            .Add(BusinessFeature.Suppliers, new(FeatureAvailability.Supported))
            .Add(BusinessFeature.MasterData, new(FeatureAvailability.Supported))));
    public Task<PartyBusinessList<PartyProject>> ReadProjectsAsync(PartyKey party, DateOnly today, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(party.Kind == PartyKind.Customer
            ? new PartyBusinessList<PartyProject>([new("P-01", "Testprojekt", today, null, false)])
            : new([], "Für diesen Lieferanten fehlt eine Projektzuordnung."));
    }
    public Task<Party?> GetPartyAsync(PartyKey key, CancellationToken cancellationToken = default) =>
        Task.FromResult(_parties.FirstOrDefault(party => party.Key == key));
    public Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken cancellationToken = default)
    {
        var matches = _parties.Where(party => party.Key.Company == query.Company
            && (query.Kind is null || query.Kind == party.Key.Kind)
            && (string.IsNullOrEmpty(query.SearchText) || party.Number == query.SearchText))
            .Skip(query.Page.Offset).Take(query.Page.Limit + 1).ToImmutableArray();
        return Task.FromResult(new PartyPage(query.Company, new(matches.Take(query.Page.Limit).ToImmutableArray(), matches.Length > query.Page.Limit)));
    }
}
#endif
