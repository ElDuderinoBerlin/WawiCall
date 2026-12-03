using System.Collections.Immutable;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugins.Lexware.Pro;

/// <summary>Serializes credential replacement, drains old requests and discards results from an obsolete account.</summary>
public sealed class ReloadingProBusinessDirectory(IPluginConnectionConfiguration? configuration, IProDirectoryFactory factory,
    ProBusinessDirectory fallback) : IPartyMasterDataDirectory, IBusinessDirectoryConnectionState, IPartyOrderSource, IPartyPurchaseSource, IPartyProjectSource, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private IProDirectoryLease? _session;
    private long _revision = -1;
    private bool _disposed;
    public long ConnectionRevision => configuration?.Revision ?? 0;
    public bool IsConnectionConfigured => configuration is null ? fallback.IsConnectionConfigured : configuration.ReadPro() is not null;
    public Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken cancellationToken = default) => Read(directory => directory.GetCompaniesAsync(cancellationToken), cancellationToken);
    public Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken cancellationToken = default) => Read(directory => directory.GetCapabilitiesAsync(company, cancellationToken), cancellationToken);
    public Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken cancellationToken = default) => Read(directory => directory.GetPartiesAsync(query, cancellationToken), cancellationToken);
    public Task<Party?> GetPartyAsync(PartyKey key, CancellationToken cancellationToken = default) => Read(directory => directory.GetPartyAsync(key, cancellationToken), cancellationToken);
    public Task<PartyMasterData?> GetMasterDataAsync(PartyKey key, CancellationToken cancellationToken) =>
        Read(directory => ((IPartyMasterDataDirectory)directory).GetMasterDataAsync(key, cancellationToken), cancellationToken);

    public Task<PartyMasterData> SaveMasterDataAsync(PartyMasterData original, PartyMasterFields changes, CancellationToken cancellationToken) =>
        Read(directory => ((IPartyMasterDataDirectory)directory).SaveMasterDataAsync(original, changes, cancellationToken), cancellationToken);
    public async Task<PartyBusinessList<PartyPurchase>> ReadPurchasesAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token)
    {
        try
        {
            return await Read(directory => directory is IPartyPurchaseSource purchases ? purchases.ReadPurchasesAsync(party, from, before, token)
                : Task.FromResult(new PartyBusinessList<PartyPurchase>([], "Diese Lexware-Pro-Datenquelle stellt keine Einkaufsbelege bereit.")), token)
                .ConfigureAwait(false);
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            return new([], "Lexware Pro konnte die Einkaufsbelege nicht bereitstellen. API-Verbindung und Freigabe prüfen.");
        }
    }
    public Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken) =>
        Read(directory => directory is IPartyOrderSource orders ? orders.ReadOrdersAsync(party, from, before, cancellationToken)
            : throw new NotSupportedException("Die Datenquelle bietet keine Aufträge."), cancellationToken);
    public async Task<PartyBusinessList<PartyProject>> ReadProjectsAsync(PartyKey party, DateOnly today, CancellationToken token)
    {
        try
        {
            return await Read(directory => directory is IPartyProjectSource projects ? projects.ReadProjectsAsync(party, today, token)
                : Task.FromResult(new PartyBusinessList<PartyProject>([], "Diese Lexware-Pro-Datenquelle stellt keine Projekte bereit.")), token)
                .ConfigureAwait(false);
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            return new([], "Lexware Pro konnte die Projektdaten nicht bereitstellen. API-Verbindung und Freigabe prüfen.");
        }
    }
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
        try { if (_disposed) return; _disposed = true; if (_session is not null) await _session.DisposeAsync().ConfigureAwait(false); _session = null; }
        finally { _gate.Release(); }
    }
}
