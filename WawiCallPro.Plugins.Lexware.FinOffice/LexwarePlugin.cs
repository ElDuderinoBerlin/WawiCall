using Quantarix.Plugin.Abstractions;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.Plugins.Lexware.FinOffice;

[PluginServices(typeof(FinOfficePluginServices))]
public sealed class LexwarePlugin(IWawiCallHostServices services, IBusinessDirectory directory,
    IPluginConnectionConfiguration? configuration = null)
    : IWawiCallPluginMasterData, IWawiCallPluginWorkspaces, IWawiCallPluginSettings, IWawiCallPluginShell, ICachedPartyRecordViews, IAsyncWawiCallPluginViews
{
    private bool _initialized;
    private bool _configured;
    public string Name => "Lexware Financial Office";
    public Version Version { get; } = new(1, 0);
    public LexwareProductLine ProductLine => LexwareProductLine.FinOffice;
    public string ConnectionSettingsTitle => "Lexware";
    public IPluginSettingsView CreateConnectionSettings(IPluginConnectionEditContext context) => _configured
        ? new PluginCompanySettingsView(directory, ProductLine, context) : throw new InvalidOperationException("Plugin is not configured.");
    public IBusinessDirectory Directory => _configured ? directory : throw new InvalidOperationException("Plugin is not configured.");
    public IPartyMasterDataDirectory MasterData => (IPartyMasterDataDirectory)Directory;
    public void Initialize(IPluginHost host) { ArgumentNullException.ThrowIfNull(host); _initialized = true; }
    public void Configure(IWawiCallHostServices hostServices)
    {
        if (!_initialized || !ReferenceEquals(services, hostServices)) throw new InvalidOperationException("Plugin initialization/injection order.");
        _configured = true;
    }
    public void RegisterShell(IPluginShellUi host)
    {
        host.RegisterGroup(new("stammdaten", "Stammdaten"));
        host.RegisterGroup(new("lexware-einrichtung", "Lexware-Einrichtung"));
        host.RegisterNavigation(new("geschaeftspartner", "Kunden und Lieferanten suchen",
            "Kunden und Lieferanten im aktiven Lexware-Plugin suchen.", PluginShellIcon.Parties, PluginNavigationTarget.PartySearch));
        host.RegisterNavigation(new("lexware-einrichtung", "Lexware-Mandanten",
            "Den Lexware-Bereich im Einstellungsdialog öffnen.", PluginShellIcon.Settings, PluginNavigationTarget.PluginSettings));
        host.RegisterButton(new("geschaeftspartner", "stammdaten", "geschaeftspartner"));
        host.RegisterButton(new("lexware-einrichtung", "lexware-einrichtung", "lexware-einrichtung"));
    }
    public IPluginLifetimeResource CreatePartySearch(IPartySearchWorkspaceFactory factory) => _configured
        ? factory.Create() : throw new InvalidOperationException("Plugin is not configured.");
    public IReadOnlyList<PluginViewDescriptor> GetViews() => PartyBusinessViews.RecordViews;
    public IPluginViewLease CreateView(string id, PartyKey party) => _configured && party.Company.ProductLine == ProductLine
        ? PartyBusinessViews.CreatePlaceholder(id, party) : throw new InvalidOperationException("Plugin context is not available.");

    public IPluginViewLease CreateCachedPartyRecord(PartyKey selected, System.Collections.Immutable.ImmutableArray<Party> parties) =>
        _configured && selected.Company.ProductLine == ProductLine
            ? PartyBusinessViews.CreatePartyRecord(selected, parties)
            : throw new InvalidOperationException("Plugin context is not available.");

    public Task<IPluginViewLease> CreateViewAsync(string id, PartyKey party, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (id is "master-data" or "documents")
        {
            if (!_configured || party.Company.ProductLine != ProductLine)
                throw new InvalidOperationException("Plugin context is not available.");
            return id == "master-data"
                ? PartyBusinessViews.CreatePartyRecordAsync((IPartyRecordDirectory)directory, party, cancellationToken)
                : PartyBusinessViews.CreateDocumentsAsync(directory, party, cancellationToken);
        }
        if (id is "purchases" or "projects")
        {
            if (!_configured || party.Company.ProductLine != ProductLine)
                throw new InvalidOperationException("Plugin context is not available.");
            var date = DateOnly.FromDateTime(DateTime.Today);
            return id == "purchases" ? PartyBusinessViews.CreatePurchasesAsync(directory as IPartyPurchaseSource, party, date, cancellationToken)
                : PartyBusinessViews.CreateProjectsAsync(directory as IPartyProjectSource, party, date, cancellationToken);
        }
        if (id is not ("orders" or "top-items")) return Task.FromResult(CreateView(id, party));
        if (!_configured || party.Company.ProductLine != ProductLine || directory is not IPartyOrderSource source)
            throw new InvalidOperationException("Plugin context is not available.");
        var today = DateOnly.FromDateTime(DateTime.Today);
        var months = configuration?.OrderHistoryMonths ?? IPluginConnectionConfiguration.DefaultOrderHistoryMonths;
        var newestFirst = configuration?.OrdersNewestFirst ?? true;
        return id == "orders" ? PartyBusinessViews.CreateOrdersAsync(source, party, today, cancellationToken, months, newestFirst)
            : PartyBusinessViews.CreateTopArticlesAsync(source, null, party, today, cancellationToken, months, newestFirst);
    }
    public void Execute() => throw new NotSupportedException("Fachoperationen werden über den Datenadapter ausgeführt.");
    public void Shutdown() { _configured = false; _initialized = false; }
}
