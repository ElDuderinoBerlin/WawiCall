using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Quantarix.Pcfk.Core.Registry;
using Quantarix.Pcfk.DataAccess.Domain;
using Quantarix.Pcfk.DataAccess.Infrastructure;
using Quantarix.Pcfk.DataAccess.Repositories;
using WawiCallPro.Interfaces.Companies;

namespace WawiCallPro.Plugins.Lexware.FinOffice;

public sealed record FinOfficeInstallation(string Id, ImmutableArray<Company> Companies,
    ImmutableDictionary<string, PcfkMandantInfo> Mandants)
{
    public ImmutableArray<Company> UnavailableCompanies { get; init; } = [];
}

public interface IFinOfficeCatalogLocation
{
    string ReadCatalogPath();
}

internal sealed class FinOfficeCatalogLocation : IFinOfficeCatalogLocation
{
    public string ReadCatalogPath() => PcfkRegistry.GetPcfkCompaniesDatabasePathOrThrow();
}

public interface IFinOfficeInstallationSource
{
    Task<FinOfficeInstallation> DetectAsync(CancellationToken cancellationToken = default);
}

/// <summary>Uses PCFK registry discovery and its company catalog, on a worker and with read-only connections.</summary>
public sealed class FinOfficeInstallationSource(IPcfkInstallationManager manager, FinOfficeConnectionOptions options) : IFinOfficeInstallationSource
{
    private readonly IFinOfficeCatalogLocation? _catalogLocation;

    public FinOfficeInstallationSource(IPcfkInstallationManager manager, FinOfficeConnectionOptions options,
        IFinOfficeCatalogLocation catalogLocation) : this(manager, options) => _catalogLocation = catalogLocation;

    public Task<FinOfficeInstallation> DetectAsync(CancellationToken cancellationToken = default)
        => Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            PcfkInstallationInfo installation;
            try
            {
                try { installation = await manager.GetInstallationAsync(readOnly: true).ConfigureAwait(false); }
                catch (FileNotFoundException) when (_catalogLocation is not null)
                {
                    // The PCFK manager currently aborts discovery on an absent company database.
                    installation = await ReadPartialCatalogAsync(_catalogLocation, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (FinOfficeAdapterException) { throw; }
            catch { throw new FinOfficeAdapterException(FinOfficeFailure.InstallationUnavailable); }
            cancellationToken.ThrowIfCancellationRequested();
            try { return Map(installation, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (FinOfficeAdapterException) { throw; }
            catch { throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog); }
        }, cancellationToken);

    private FinOfficeInstallation Map(PcfkInstallationInfo installation, CancellationToken cancellationToken)
    {
        if (installation is null || !IsAbsolutePath(installation.PcfkDatenPath)
            || !IsAbsolutePath(installation.CompaniesDatabasePath) || installation.Mandanten is null
            || !File.Exists(installation.CompaniesDatabasePath))
            throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog);
        if (options.InstallationId is not null && string.IsNullOrWhiteSpace(options.InstallationId))
            throw new FinOfficeAdapterException(FinOfficeFailure.ConfigurationRequired);
        // Windows paths are case-insensitive. Aliases and relocations require an explicit persistent ID.
        var canonical = Path.GetFullPath(installation.CompaniesDatabasePath).ToUpperInvariant();
        var id = options.InstallationId ?? "lexware-finoffice/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        var companies = ImmutableArray.CreateBuilder<Company>();
        var unavailable = ImmutableArray.CreateBuilder<Company>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var databasePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mandants = ImmutableDictionary.CreateBuilder<string, PcfkMandantInfo>(StringComparer.Ordinal);
        foreach (var mandant in installation.Mandanten)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (mandant?.Firma is null || mandant.Nr <= 0 || string.IsNullOrWhiteSpace(mandant.Name)
                || !IsAbsolutePath(mandant.DatabasePath) || !IsAbsolutePath(mandant.DirectoryPath)
                || !string.Equals(Path.GetDirectoryName(Path.GetFullPath(mandant.DatabasePath)),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(mandant.DirectoryPath)), StringComparison.OrdinalIgnoreCase))
                throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog);
            var externalId = mandant.Nr.ToString(CultureInfo.InvariantCulture);
            if (!ids.Add(externalId) || !databasePaths.Add(Path.GetFullPath(mandant.DatabasePath)))
                throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog);
            var company = new Company(new CompanyKey(LexwareProductLine.FinOffice, id, externalId), mandant.Name);
            if (!File.Exists(mandant.DatabasePath)) { unavailable.Add(company); continue; }
            mandants.Add(externalId, mandant);
            companies.Add(company);
        }
        return new FinOfficeInstallation(id, companies.OrderBy(company => company.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(company => company.Key.ExternalId, StringComparer.Ordinal).ToImmutableArray(), mandants.ToImmutable())
        { UnavailableCompanies = unavailable.ToImmutable() };
    }

    private static async Task<PcfkInstallationInfo> ReadPartialCatalogAsync(IFinOfficeCatalogLocation location, CancellationToken token)
    {
        var catalogPath = location.ReadCatalogPath();
        if (!IsAbsolutePath(catalogPath) || !File.Exists(catalogPath))
            throw new FinOfficeAdapterException(FinOfficeFailure.InstallationUnavailable);
        var dataPath = Path.GetDirectoryName(Path.GetFullPath(catalogPath))!;
        try
        {
            using var connection = await new PcfkSqliteConnectionFactory(new PcfkConnectionOptions { DatabasePath = catalogPath, ReadOnly = true })
                .CreateOpenConnectionAsync().ConfigureAwait(false);
            var repository = new PcfkFirmaRepository(connection);
            var companies = (await repository.GetAllAsync().ConfigureAwait(false)).ToArray();
            var settings = (await repository.GetSettingsAsync().ConfigureAwait(false)).ToDictionary(item => item.Nr);
            var versions = (await repository.GetVersionsAsync().ConfigureAwait(false)).ToDictionary(item => item.Nr);
            var companyNumbers = companies.Select(company => company.Nr).ToHashSet();
            var mandants = new List<PcfkMandantInfo>(companies.Length);
            foreach (var company in companies)
            {
                token.ThrowIfCancellationRequested();
                settings.TryGetValue(company.Nr, out var options);
                versions.TryGetValue(company.Nr, out var version);
                var path = Path.Combine(dataPath, company.Nr.ToString("D8", CultureInfo.InvariantCulture), "fkstdcompany.dbs");
                // Legacy folder numbers are meaningful only if they cannot name a different catalog entry.
                if (!File.Exists(path) && !companyNumbers.Contains(company.Kennung))
                {
                    var legacy = Path.Combine(dataPath, company.Kennung.ToString("D8", CultureInfo.InvariantCulture), "fkstdcompany.dbs");
                    if (File.Exists(legacy)) path = legacy;
                }
                mandants.Add(new(company, options, version, Path.GetDirectoryName(path)!, path));
            }
            return new(dataPath, catalogPath, mandants);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog); }
    }

    private static bool IsAbsolutePath(string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);
}
