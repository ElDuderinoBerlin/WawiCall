using System.Collections.Immutable;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugins.Lexware.Pro;

/// <summary>Serializes credential replacement, drains old requests and discards results from an obsolete account.</summary>
public sealed class ReloadingProBusinessDirectory(IPluginConnectionConfiguration? configuration, IProDirectoryFactory factory,
    ProBusinessDirectory fallback) : IPartyMasterDataDirectory, IPartyRecordDirectory, IPartyDocumentSource,
        IBusinessDirectoryConnectionState, IPartyOrderSource, IPartyPurchaseSource, IPartyProjectSource, IPartyArticleRevenueSource,
        IPartyOpenItemSource, IPartyPaymentBehaviorSource, IPartyRevenueTrendSource, IPartySubscriptionTemplateSource,
        IPartyBusinessCacheInvalidation, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private readonly ProPartyBusinessCache _businessCache = new(TimeProvider.System);
    private IProDirectoryLease? _session;
    private long _revision = -1;
    private bool _disposed;
    public ReloadingProBusinessDirectory(IPluginConnectionConfiguration? configuration, IProDirectoryFactory factory,
        ProBusinessDirectory fallback, TimeProvider clock) : this(configuration, factory, fallback)
        => _businessCache = new(clock);
    public long ConnectionRevision => configuration?.Revision ?? 0;
    public bool IsConnectionConfigured => configuration is null ? fallback.IsConnectionConfigured : configuration.ReadPro() is not null;
    public async Task InvalidateBusinessCacheAsync(PartyKey party, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { ObjectDisposedException.ThrowIf(_disposed, this); _businessCache.Invalidate(party); }
        finally { _gate.Release(); }
    }
    public Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken cancellationToken = default) => Read(directory => directory.GetCompaniesAsync(cancellationToken), cancellationToken);
    public Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken cancellationToken = default) => Read(directory => directory.GetCapabilitiesAsync(company, cancellationToken), cancellationToken);
    public Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken cancellationToken = default) => Read(directory => directory.GetPartiesAsync(query, cancellationToken), cancellationToken);
    public Task<Party?> GetPartyAsync(PartyKey key, CancellationToken cancellationToken = default) => Read(directory => directory.GetPartyAsync(key, cancellationToken), cancellationToken);
    public Task<ImmutableArray<Party>> GetRelatedPartiesAsync(PartyKey owner, CancellationToken cancellationToken) =>
        Read(directory => ((IPartyRecordDirectory)directory).GetRelatedPartiesAsync(owner, cancellationToken), cancellationToken);

    public Task<PartyBusinessList<PartyDocument>> GetDocumentsAsync(PartyKey owner, string? partyNumber, CancellationToken cancellationToken) =>
        Read(directory => ((IPartyDocumentSource)directory).GetDocumentsAsync(owner, partyNumber, cancellationToken), cancellationToken);
    public Task<PartyMasterData?> GetMasterDataAsync(PartyKey key, CancellationToken cancellationToken) =>
        Read(directory => ((IPartyMasterDataDirectory)directory).GetMasterDataAsync(key, cancellationToken), cancellationToken);

    internal Task<Dictionary<int, string[]>> ReadContactFieldsAsync(PartyKey owner, CancellationToken token) =>
        Read(directory => ((ProBusinessDirectory)directory).ReadContactFieldsAsync(owner, token), token);

    internal Task<T> ReadRecordSectionAsync<T>(Func<ProBusinessDirectory, CancellationToken, Task<T>> read, CancellationToken token) =>
        Read(directory => read((ProBusinessDirectory)directory, token), token);

    internal Task<T> WriteRecordSectionAsync<T>(PartyKey owner, long revision,
        Func<ProBusinessDirectory, CancellationToken, Task<T>> write, CancellationToken token) =>
        Read(directory =>
        {
            if (ConnectionRevision != revision) throw new PartyMasterDataConflictException();
            _businessCache.Invalidate(owner);
            return write((ProBusinessDirectory)directory, token);
        }, token);

    internal Task<ProBusinessDirectory.CustomField[]> ReadRecordCustomFieldsAsync(PartyKey owner, CancellationToken token) =>
        Read(directory => ((ProBusinessDirectory)directory).ReadRecordCustomFieldsAsync(owner, token), token);

    internal Task<ProBusinessDirectory.CustomField[]> SaveRecordCustomFieldsAsync(PartyKey owner,
        ProBusinessDirectory.CustomField[] original, string[] changes, long revision, CancellationToken token) =>
        Read(directory =>
        {
            if (ConnectionRevision != revision) throw new PartyMasterDataConflictException();
            _businessCache.Invalidate(owner);
            return ((ProBusinessDirectory)directory).SaveRecordCustomFieldsAsync(owner, original, changes, token);
        }, token);

    internal Task<(Quantarix.Lexware.APIService.Models.Tag[] Catalog, HashSet<int> Assigned)> ReadRecordTagsAsync(PartyKey owner, CancellationToken token) =>
        Read(directory => ((ProBusinessDirectory)directory).ReadRecordTagsAsync(owner, token), token);

    internal Task<List<Quantarix.Lexware.APIService.Models.TagColor>> ReadRecordTagColorsAsync(PartyKey owner, CancellationToken token) =>
        Read(directory => ((ProBusinessDirectory)directory).ReadRecordTagColorsAsync(owner, token), token);

    internal Task<bool> SaveRecordTagsAsync(PartyKey owner, HashSet<int> original, HashSet<int> changes, long revision, CancellationToken token) =>
        Read(async directory =>
        {
            if (ConnectionRevision != revision) throw new PartyMasterDataConflictException();
            _businessCache.Invalidate(owner);
            await ((ProBusinessDirectory)directory).SaveRecordTagsAsync(owner, original, changes, token).ConfigureAwait(false);
            return true;
        }, token);

    internal Task<bool> SaveContactFieldsAsync(PartyKey owner, int contactId, string[] original, string[] changes, long revision, CancellationToken token) =>
        Read(async directory =>
        {
            if (ConnectionRevision != revision) throw new PartyMasterDataConflictException();
            _businessCache.Invalidate(owner);
            await ((ProBusinessDirectory)directory).SaveContactFieldsAsync(owner, contactId, original, changes, token).ConfigureAwait(false);
            return true;
        }, token);

    public Task<PartyMasterData> SaveMasterDataAsync(PartyMasterData original, PartyMasterFields changes, CancellationToken cancellationToken) =>
        Read(directory =>
        {
            // The source may commit a write even when reading back the confirmation fails.
            if (original.Fields != changes) _businessCache.Invalidate(original.Party.Key);
            return ((IPartyMasterDataDirectory)directory).SaveMasterDataAsync(original, changes, cancellationToken);
        }, cancellationToken);
    public async Task<PartyBusinessList<PartyPurchase>> ReadPurchasesAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token)
    {
        try
        {
            return await ReadBusiness(party, from, before, directory => directory is IPartyPurchaseSource purchases ? purchases.ReadPurchasesAsync(party, from, before, token)
                : Task.FromResult(new PartyBusinessList<PartyPurchase>([], "Diese Lexware-Pro-Datenquelle stellt keine Einkaufsbelege bereit.") { IsComplete = false }), token, result => result.IsComplete)
                .ConfigureAwait(false);
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            return new([], "Lexware Pro konnte die Einkaufsbelege nicht bereitstellen. API-Verbindung und Freigabe prüfen.") { IsComplete = false };
        }
    }
    public Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken) =>
        ReadBusiness(party, from, before, directory => directory is IPartyOrderSource orders ? orders.ReadOrdersAsync(party, from, before, cancellationToken)
            : throw new NotSupportedException("Die Datenquelle bietet keine Aufträge."), cancellationToken);
    public async Task<PartyBusinessList<PartyArticleRevenue>> ReadArticleRevenueAsync(PartyKey party, DateOnly from, DateOnly before,
        CancellationToken token)
    {
        try
        {
            return await ReadBusiness(party, from, before, directory => directory is IPartyArticleRevenueSource revenue
                ? revenue.ReadArticleRevenueAsync(party, from, before, token)
                : Task.FromResult(new PartyBusinessList<PartyArticleRevenue>([], "Diese Lexware-Datenquelle stellt keinen Artikelumsatz bereit.")
                    { IsComplete = false }), token, result => result.IsComplete).ConfigureAwait(false);
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            return new([], "Lexware Pro konnte den Artikelumsatz nicht bereitstellen.") { IsComplete = false };
        }
    }
    public async Task<PartyBusinessList<PartyProject>> ReadProjectsAsync(PartyKey party, DateOnly today, CancellationToken token)
    {
        try
        {
            return await ReadBusiness(party, today, today, directory => directory is IPartyProjectSource projects ? projects.ReadProjectsAsync(party, today, token)
                : Task.FromResult(new PartyBusinessList<PartyProject>([], "Diese Lexware-Pro-Datenquelle stellt keine Projekte bereit.") { IsComplete = false }), token, result => result.IsComplete)
                .ConfigureAwait(false);
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            return new([], "Lexware Pro konnte die Projektdaten nicht bereitstellen. API-Verbindung und Freigabe prüfen.") { IsComplete = false };
        }
    }

    public async Task<PartyBusinessList<PartySubscriptionTemplate>> ReadSubscriptionTemplatesAsync(PartyKey party, CancellationToken token)
    {
        try
        {
            return await Read(directory => ((IPartySubscriptionTemplateSource)directory).ReadSubscriptionTemplatesAsync(party, token), token)
                .ConfigureAwait(false);
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            return new([], "Abo-Vorlagen konnten nicht gelesen werden. Lexware-Pro-API ab 5.00, Verbindung und Freigabe prüfen.") { IsComplete = false };
        }
    }

    public async Task<PartyBusinessList<PartyOpenItem>> ReadOpenItemsAsync(PartyKey party, DateOnly today, CancellationToken token)
    {
        try
        {
            return await ReadBusiness(party, today, today, directory => directory is IPartyOpenItemSource source
                ? source.ReadOpenItemsAsync(party, today, token)
                : Task.FromResult(new PartyBusinessList<PartyOpenItem>([], "Diese Lexware-Datenquelle stellt keine Belegreste bereit.")
                    { IsComplete = false }), token, result => result.IsComplete).ConfigureAwait(false);
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            return new([], "Lexware Pro konnte die offenen Belege nicht bereitstellen.") { IsComplete = false };
        }
    }

    public async Task<PartyBusinessList<PartyPaymentDocument>> ReadPaymentBehaviorAsync(PartyKey party, DateOnly today, CancellationToken token)
    {
        try
        {
            return await ReadBusiness(party, today, today, directory => directory is IPartyPaymentBehaviorSource source
                ? source.ReadPaymentBehaviorAsync(party, today, token)
                : Task.FromResult(new PartyBusinessList<PartyPaymentDocument>([], "Diese Lexware-Datenquelle stellt keine Zahlungsdaten bereit.")
                    { IsComplete = false }), token, result => result.IsComplete).ConfigureAwait(false);
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            return new([], "Lexware Pro konnte die Zahlungsdaten nicht bereitstellen.") { IsComplete = false };
        }
    }
    public async Task<PartyRevenueTrend> ReadRevenueTrendAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token)
    {
        var unavailable = new PartyRevenueTrend([], DateOnly.FromDateTime(DateTime.Today))
        {
            HasSalesAndOrders = false,
            HasOpenBalances = false,
            Message = "Lexware Pro konnte die Belege zur Umsatzentwicklung nicht bereitstellen."
        };
        try
        {
            return await ReadBusiness(party, from, before, directory => directory is IPartyRevenueTrendSource source
                ? source.ReadRevenueTrendAsync(party, from, before, token) : Task.FromResult(unavailable), token,
                result => result.HasSalesAndOrders && result.HasOpenBalances).ConfigureAwait(false);
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            return unavailable;
        }
    }

    private Task<T> ReadBusiness<T>(PartyKey party, DateOnly from, DateOnly before, Func<IBusinessDirectory, Task<T>> read,
        CancellationToken token, Func<T, bool>? canCache = null) =>
        Read(directory =>
        {
            var policy = configuration?.BusinessCache ?? PartyBusinessCachePolicy.Disabled;
            var revision = _revision;
            return _businessCache.ReadAsync(party, from, before, revision, policy, () => read(directory),
                () => configuration?.Revision == revision && ReferenceEquals(configuration.BusinessCache, policy), token, canCache);
        }, token);

    private async Task<T> Read<T>(Func<IBusinessDirectory, Task<T>> read, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (configuration is null) return await read(fallback).ConfigureAwait(false);
            var revision = configuration.Revision;
            if (_session is null || _revision != revision)
            {
                _businessCache.Clear();
                if (_session is not null) { await _session.DisposeAsync().ConfigureAwait(false); _session = null; }
                var settings = configuration.ReadPro() ?? throw new ProAdapterException(ProFailure.ConfigurationRequired);
                _session = factory.Create(settings);
                _revision = revision;
            }
            var result = await read(_session.Directory).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (configuration.Revision != revision) throw new ProAdapterException(ProFailure.ForeignCompany);
            return result;
        }
        finally { _gate.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { if (_disposed) return; _disposed = true; _businessCache.Clear(); if (_session is not null) await _session.DisposeAsync().ConfigureAwait(false); _session = null; }
        finally { _gate.Release(); }
    }
}
