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
    IWawiCallPluginViews, IBusinessDirectory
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

    public Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken cancellationToken = default) => Task.FromResult(_companies);
    public Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken cancellationToken = default) =>
        Task.FromResult(new CapabilitySet(ImmutableDictionary<BusinessFeature, CapabilitySupport>.Empty
            .Add(BusinessFeature.Customers, new(FeatureAvailability.Supported))
            .Add(BusinessFeature.Suppliers, new(FeatureAvailability.Supported))
            .Add(BusinessFeature.MasterData, new(FeatureAvailability.Supported))));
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
