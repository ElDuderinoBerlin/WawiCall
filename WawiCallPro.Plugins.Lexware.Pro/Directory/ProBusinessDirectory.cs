using System.Collections.Immutable;
using System.Globalization;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

public sealed partial class ProBusinessDirectory(IProApiSession session, IProPropertyStore propertyStore, ProPartyDirectory parties)
    : IPartyMasterDataDirectory, IPartyRecordDirectory, IPartyDocumentSource, IBusinessDirectoryConnectionState,
        IPartyOrderSource, IPartyPurchaseSource, IPartyProjectSource, IPartyArticleRevenueSource, IPartyOpenItemSource,
        IPartyPaymentBehaviorSource, IPartyRevenueTrendSource
{
    private readonly ProPartyOrders _orders = new(session, parties);
    private readonly ProPartyPurchases _purchases = new(session, parties);
    private readonly ProPartyArticleRevenue _articleRevenue = new(session, parties);
    private readonly ProPartyInvoices _invoices = new(session, parties);

    public Task<PartyBusinessList<PartyOpenItem>> ReadOpenItemsAsync(PartyKey party, DateOnly today, CancellationToken token) =>
        _invoices.ReadOpenItemsAsync(party, today, token);

    public Task<PartyBusinessList<PartyPaymentDocument>> ReadPaymentBehaviorAsync(PartyKey party, DateOnly today, CancellationToken token) =>
        _invoices.ReadPaymentBehaviorAsync(party, today, token);

    public Task<PartyRevenueTrend> ReadRevenueTrendAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token) =>
        new ProPartyRevenueTrend(session, parties, _invoices).ReadRevenueTrendAsync(party, from, before, token);

    public Task<PartyBusinessList<PartyArticleRevenue>> ReadArticleRevenueAsync(PartyKey party, DateOnly from, DateOnly before,
        CancellationToken cancellationToken) => _articleRevenue.ReadArticleRevenueAsync(party, from, before, cancellationToken);

    public Task<PartyBusinessList<PartyPurchase>> ReadPurchasesAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token) =>
        _purchases.ReadPurchasesAsync(party, from, before, token);

    public Task<PartyBusinessList<PartyProject>> ReadProjectsAsync(PartyKey party, DateOnly today, CancellationToken token) =>
        new ProPartyProjects(session, parties, _purchases).ReadProjectsAsync(party, today, token);

    public Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken)
        => _orders.ReadOrdersAsync(party, from, before, cancellationToken);

    public bool IsConnectionConfigured => session.IsConnectionConfigured;
    public async Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsConnectionConfigured) throw new ProAdapterException(ProFailure.ConfigurationRequired);
        var installation = await session.GetInstallationAsync(cancellationToken).ConfigureAwait(false);
        var authorized = await session.GetCompaniesAsync(cancellationToken).ConfigureAwait(false);
        var names = await propertyStore.ReadNamesAsync(installation.PropertyStorePath, cancellationToken).ConfigureAwait(false);
        var companies = ImmutableArray.CreateBuilder<Company>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var company in authorized)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (company is null || company.Id <= 0) throw new ProAdapterException(ProFailure.InvalidResponse);
            var id = company.Id.ToString(CultureInfo.InvariantCulture);
            var name = string.IsNullOrWhiteSpace(company.Name) ? names.GetValueOrDefault(id) : company.Name;
            if (string.IsNullOrWhiteSpace(name) || !ids.Add(id)) throw new ProAdapterException(ProFailure.InvalidResponse);
            companies.Add(new Company(new CompanyKey(LexwareProductLine.Pro, installation.Id, id), name));
        }
        return companies.OrderBy(company => company.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(company => company.Key.ExternalId, StringComparer.Ordinal).ToImmutableArray();
    }

    public async Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(company);
        var installation = await session.GetInstallationAsync(cancellationToken).ConfigureAwait(false);
        if (company.ProductLine != LexwareProductLine.Pro || company.InstallationId != installation.Id)
            throw new ProAdapterException(ProFailure.ForeignCompany);
        var companies = await GetCompaniesAsync(cancellationToken).ConfigureAwait(false);
        if (!companies.Any(candidate => candidate.Key == company))
            throw new ProAdapterException(ProFailure.ForeignCompany);
        await session.ReadCompanyAsync(company, (client, token, ct) => client.GetCompanyAsync(token, ct), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return ProCapabilities.Create(company);
    }

    public Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken cancellationToken = default)
        => parties.GetPartiesAsync(query, cancellationToken);

    public Task<Party?> GetPartyAsync(PartyKey key, CancellationToken cancellationToken = default)
        => parties.GetPartyAsync(key, cancellationToken);

    public Task<ImmutableArray<Party>> GetRelatedPartiesAsync(PartyKey owner, CancellationToken cancellationToken) =>
        parties.GetRelatedPartiesAsync(owner, cancellationToken);

    public Task<PartyBusinessList<PartyDocument>> GetDocumentsAsync(PartyKey owner, string? partyNumber, CancellationToken cancellationToken) =>
        new ProPartyDocuments(session).GetAsync(owner, partyNumber, cancellationToken);
}
