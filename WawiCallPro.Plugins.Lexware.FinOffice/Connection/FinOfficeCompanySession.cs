using System.Data;
using Quantarix.Pcfk.DataAccess.Infrastructure;
using WawiCallPro.Interfaces.Companies;

namespace WawiCallPro.Plugins.Lexware.FinOffice;

public interface IFinOfficeCompanySession
{
    Task<T> ReadAsync<T>(CompanyKey company, Func<IDbConnection, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default);
}

public interface IFinOfficeCompanyWriter : IFinOfficeCompanySession
{
    Task<T> WriteAsync<T>(CompanyKey company, Func<IDbConnection, IDbTransaction, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken);
}

/// <summary>Owns separate connections for read and transactional write operations on the explicit company.</summary>
public sealed class FinOfficeCompanySession(IFinOfficeInstallationSource source, IPcfkInstallationManager manager) : IFinOfficeCompanyWriter
{
    private static readonly TimeSpan CatalogLifetime = TimeSpan.FromSeconds(5);
    private readonly SemaphoreSlim _catalogGate = new(1);
    private readonly TimeProvider _clock = TimeProvider.System;
    private CachedInstallation? _catalog;

    public FinOfficeCompanySession(IFinOfficeInstallationSource source, IPcfkInstallationManager manager, TimeProvider clock)
        : this(source, manager) => _clock = clock;

    public async Task<T> ReadAsync<T>(CompanyKey company, Func<IDbConnection, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(operation);
        cancellationToken.ThrowIfCancellationRequested();
        if (company.ProductLine != LexwareProductLine.FinOffice) throw new FinOfficeAdapterException(FinOfficeFailure.ForeignCompany);
        var cached = await GetCatalogAsync(company, cancellationToken).ConfigureAwait(false);
        var installation = cached.Installation;
        if (!string.Equals(installation.Id, company.InstallationId, StringComparison.Ordinal))
            throw new FinOfficeAdapterException(FinOfficeFailure.ForeignCompany);
        if (!installation.Mandants.TryGetValue(company.ExternalId, out var mandant))
            throw new FinOfficeAdapterException(FinOfficeFailure.CompanyUnavailable);
        return await Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!File.Exists(mandant.DatabasePath)) throw new FinOfficeAdapterException(FinOfficeFailure.CompanyUnavailable);
                using var connection = await manager.CreateMandantConnectionAsync(mandant, readOnly: true).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var result = await operation(connection, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (FinOfficeAdapterException)
            {
                Interlocked.CompareExchange(ref _catalog, null, cached);
                throw;
            }
            catch
            {
                Interlocked.CompareExchange(ref _catalog, null, cached);
                throw new FinOfficeAdapterException(File.Exists(mandant.DatabasePath)
                    ? FinOfficeFailure.ReadFailed : FinOfficeFailure.CompanyUnavailable);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<T> WriteAsync<T>(CompanyKey company,
        Func<IDbConnection, IDbTransaction, CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (company.ProductLine != LexwareProductLine.FinOffice) throw new FinOfficeAdapterException(FinOfficeFailure.ForeignCompany);
        var installation = await source.DetectAsync(cancellationToken).ConfigureAwait(false);
        if (installation.Id != company.InstallationId) throw new FinOfficeAdapterException(FinOfficeFailure.ForeignCompany);
        if (!installation.Mandants.TryGetValue(company.ExternalId, out var mandant) || !File.Exists(mandant.DatabasePath))
            throw new FinOfficeAdapterException(FinOfficeFailure.CompanyUnavailable);
        return await Task.Run(async () =>
        {
            try
            {
                using var connection = await manager.CreateMandantConnectionAsync(mandant, readOnly: false).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                using var transaction = connection.BeginTransaction();
                var result = await operation(connection, transaction, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                transaction.Commit();
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (WawiCallPro.Interfaces.Directory.PartyMasterDataConflictException) { throw; }
            catch (FinOfficeAdapterException) { throw; }
            catch { throw new FinOfficeAdapterException(FinOfficeFailure.WriteFailed); }
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<CachedInstallation> GetCatalogAsync(CompanyKey company, CancellationToken token)
    {
        await _catalogGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _catalog) is { } cached && _clock.GetElapsedTime(cached.Timestamp) < CatalogLifetime
                && cached.Installation.Id == company.InstallationId
                && cached.Installation.Mandants.TryGetValue(company.ExternalId, out var mandant) && File.Exists(mandant.DatabasePath))
                return cached;

            Volatile.Write(ref _catalog, null);
            var installation = await source.DetectAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var updated = new CachedInstallation(installation, _clock.GetTimestamp());
            Volatile.Write(ref _catalog, updated);
            return updated;
        }
        finally { _catalogGate.Release(); }
    }

    private sealed record CachedInstallation(FinOfficeInstallation Installation, long Timestamp);
}
