using System.Collections.Concurrent;
using System.Data;
using Dapper;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using Microsoft.Extensions.DependencyInjection;
using Quantarix.Pcfk.DataAccess.Domain;
using Quantarix.Pcfk.DataAccess.Entities;
using Quantarix.Pcfk.DataAccess.Infrastructure;
using Quantarix.Pcfk.DataAccess.Manager;
using Quantarix.Pcfk.DataAccess.Repositories;
using Quantarix.Pcfk.DataAccess.Sql;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Common;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Core.Companies;
using WawiCallPro.Core.Threading;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.Plugins.Lexware.FinOffice.Tests;

[TestClass]
public sealed class FinOfficeAdapterTests
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WawiCallPro-fin-adapter-" + Guid.NewGuid().ToString("N"));
    private readonly CatalogClock _clock = new();
    private FixtureManager _manager = null!;

    [TestInitialize]
    public async Task Initialize()
    {
        Directory.CreateDirectory(_root);
        _manager = new FixtureManager(_root);
        using (var catalog = await Open(_manager.CatalogPath, readOnly: false))
        {
            await catalog.ExecuteAsync("CREATE TABLE lx_firma_view_verwaltg (lNr INTEGER, iKennung INTEGER, szName TEXT);");
            await catalog.ExecuteAsync("CREATE TABLE lx_firma_view_einst (lNr INTEGER); CREATE TABLE lx_firma_view_version (lNr INTEGER);");
            await catalog.ExecuteAsync("INSERT INTO lx_firma_view_verwaltg VALUES (2, 2, 'Alpha'), (1, 1, 'Zeta');");
        }
        foreach (var nr in new[] { 1, 2 })
        {
            var path = _manager.CompanyPath(nr);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var connection = await Open(path, readOnly: false);
            await connection.ExecuteAsync("CREATE TABLE sentinel (value TEXT); INSERT INTO sentinel VALUES (@value);", new { value = "company-" + nr });
        }
    }

    [TestMethod]
    public async Task CapabilitiesKeepCompanyRoleAndSourceLimitsAndDisposeReadOnlyConnection()
    {
        await using var provider = Build();
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        var report = await directory.GetCapabilitiesAsync(company);
        Assert.AreEqual(company, report.Context!.Company);
        Assert.AreEqual(FeatureAvailability.Partial, report.Context.Customers.GetAvailability(BusinessFeature.ShippingAddresses));
        Assert.AreEqual(FeatureAvailability.Partial, report.Context.Suppliers.GetAvailability(BusinessFeature.ContactPersons));
        Assert.AreEqual(FeatureAvailability.Unsupported, report.GetAvailability(BusinessFeature.AdditionalAddresses));
        Assert.AreEqual(FeatureAvailability.Unsupported, report.GetAvailability(BusinessFeature.CreateParties));
        Assert.AreEqual(FeatureAvailability.Partial, report.GetAvailability(BusinessFeature.UpdateAddresses));
        Assert.AreEqual(FeatureAvailability.Partial, report.GetAvailability(BusinessFeature.UpdateMasterData));
        Assert.AreEqual(FeatureAvailability.Unsupported, report.GetAvailability(BusinessFeature.CustomerPriceLists));
        Assert.AreEqual(Enum.GetValues<BusinessFeature>().Length, report.Entries.Count);
        Assert.IsTrue(report.Entries.Values.All(support => !string.IsNullOrWhiteSpace(support.Details)));
        Assert.IsTrue(_manager.ReadOnlyRequests.All(readOnly => readOnly));
        AssertConnectionsDisposed();
        await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => directory.GetCapabilitiesAsync(
            new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "99")));
        await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => directory.GetCapabilitiesAsync(
            new CompanyKey(LexwareProductLine.FinOffice, "other", "1")));
    }

    [TestMethod]
    public async Task CapabilitiesDoNotPublishAfterCancellationDuringConnectionOpen()
    {
        using var cancellation = new CancellationTokenSource();
        _manager.ConnectionOpened = _ => { cancellation.Cancel(); return Task.CompletedTask; };
        await using var provider = Build();
        await Assert.ThrowsAsync<OperationCanceledException>(() => provider.GetRequiredService<IBusinessDirectory>()
            .GetCapabilitiesAsync(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"), cancellation.Token));
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task CapabilitiesDoNotHideInstallationFailure()
    {
        _manager.DetectionError = new IOException("private-source-value");
        await using var provider = Build();
        await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>()
            .GetCapabilitiesAsync(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1")));
    }

    [TestMethod]
    public async Task CapabilitiesDoNotHideConnectionFailure()
    {
        // The catalog can enumerate a company whose database cannot be opened.
        using var lockedDatabase = File.Open(_manager.CompanyPath(1), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await using var provider = Build();
        await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>()
            .GetCapabilitiesAsync(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1")));
    }

    [TestMethod]
    public void PluginModuleConsumesOnlyFinOfficeHostSettingsWithoutSourceAccess()
    {
        var services = new ServiceCollection();
        new FinOfficePluginServices().ConfigureServices(services);
        services.AddSingleton<WawiCallPro.Interfaces.Plugins.IPluginConnectionConfiguration>(new ConnectionSettings());
        using var provider = services.BuildServiceProvider();
        Assert.AreEqual("host-fin-installation", provider.GetRequiredService<FinOfficeConnectionOptions>().InstallationId);
    }

    private sealed class ConnectionSettings : WawiCallPro.Interfaces.Plugins.IPluginConnectionConfiguration
    {
        public WawiCallPro.Interfaces.Plugins.ProConnectionConfiguration? ReadPro() => throw new AssertFailedException("Wrong product settings requested.");
        public string? ReadFinOfficeInstallationId() => "host-fin-installation";
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [TestMethod]
    public async Task RealDataAccessCatalogMapsSortedCompaniesAndReadsWithoutWrites()
    {
        await using var provider = Build();
        var companies = await provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync();
        CollectionAssert.AreEqual(new[] { "Alpha", "Zeta" }, companies.Select(company => company.DisplayName).ToArray());
        Assert.AreEqual(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "2"), companies[0].Key);
        var result = await provider.GetRequiredService<IFinOfficeCompanySession>().ReadAsync(companies[1].Key,
            (connection, _) => connection.QuerySingleAsync<string>("SELECT value FROM sentinel"));
        Assert.AreEqual("company-1", result);
        Assert.IsTrue(_manager.ReadOnlyRequests.All(readOnly => readOnly));
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task EmptySuccessfulCatalogIsEmptyAndDoesNotInventCompanies()
    {
        using (var catalog = await Open(_manager.CatalogPath, false)) await catalog.ExecuteAsync("DELETE FROM lx_firma_view_verwaltg");
        await using var provider = Build();
        Assert.IsEmpty(await provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
        Assert.IsEmpty(_manager.Connections);
    }

    [TestMethod]
    [DataRow("duplicate")]
    [DataRow("missing-name")]
    [DataRow("zero-id")]
    [DataRow("null-list")]
    [DataRow("relative-path")]
    [DataRow("wrong-directory")]
    public async Task InvalidOrPartialCatalogsFailWithoutLeakingSourceValues(string fault)
    {
        _manager.Transform = installation => fault switch
        {
            "duplicate" => installation with { Mandanten = [installation.Mandanten[0], installation.Mandanten[0]] },
            "missing-name" => installation with { Mandanten = [installation.Mandanten[0] with { Firma = new LxFirmaVerwaltungView { Nr = 1 } }] },
            "zero-id" => installation with { Mandanten = [installation.Mandanten[0] with { Firma = new LxFirmaVerwaltungView { Nr = 0, Name = "private-source-value" } }] },
            "null-list" => installation with { Mandanten = null! },
            "relative-path" => installation with { CompaniesDatabasePath = "private-source-value" },
            "wrong-directory" => installation with { Mandanten = [installation.Mandanten[0] with { DirectoryPath = _root }] },
            _ => throw new InvalidOperationException()
        };
        await using var provider = Build();
        var error = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
        Assert.AreEqual(FinOfficeFailure.InvalidCatalog, error.Failure);
        Assert.IsNull(error.InnerException);
        Assert.DoesNotContain(_root, error.ToString());
        Assert.DoesNotContain("private-source-value", error.ToString());
    }

    [TestMethod]
    public async Task MissingDatabaseDoesNotFallBackToAnotherCompanyOrCreateAFile()
    {
        var missing = _manager.CompanyPath(1);
        File.Delete(missing);
        await using var provider = Build();
        var installation = await provider.GetRequiredService<IFinOfficeInstallationSource>().DetectAsync();
        Assert.AreEqual("2", installation.Companies.Single().Key.ExternalId);
        Assert.AreEqual("1", installation.UnavailableCompanies.Single().Key.ExternalId);
        var session = provider.GetRequiredService<IFinOfficeCompanySession>();
        var error = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => session.ReadAsync(
            installation.UnavailableCompanies.Single().Key, (_, _) => Task.FromResult("wrong company")));
        Assert.AreEqual(FinOfficeFailure.CompanyUnavailable, error.Failure);
        Assert.IsFalse(File.Exists(missing));
        Assert.IsEmpty(_manager.Connections);
        Assert.AreEqual("company-2", await session.ReadAsync(installation.Companies.Single().Key,
            (connection, _) => connection.QuerySingleAsync<string>("SELECT value FROM sentinel")));
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task MissingCompanyReportedByPcfkCanRecoverTheRemainingCatalogReadOnly()
    {
        var missing = _manager.CompanyPath(1);
        File.Delete(missing);
        _manager.DetectionError = new FileNotFoundException("synthetic PCFK error", missing);
        using (var catalog = await Open(_manager.CatalogPath, false))
            await catalog.ExecuteAsync("UPDATE lx_firma_view_verwaltg SET iKennung=2 WHERE lNr=1");

        await using var provider = Build();
        var installation = await provider.GetRequiredService<IFinOfficeInstallationSource>().DetectAsync();
        Assert.AreEqual("2", installation.Companies.Single().Key.ExternalId);
        Assert.AreEqual("1", installation.UnavailableCompanies.Single().Key.ExternalId);
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        Assert.AreEqual("2", (await directory.GetCompaniesAsync()).Single().Key.ExternalId);
        Assert.IsFalse(File.Exists(missing));
    }

    [TestMethod]
    public async Task InstallationErrorsAreNotConvertedToEmptySuccessOrRawExceptionText()
    {
        _manager.DetectionError = new IOException("private-source-value");
        await using var provider = Build();
        var error = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
        Assert.AreEqual(FinOfficeFailure.InstallationUnavailable, error.Failure);
        Assert.IsNull(error.InnerException);
        Assert.DoesNotContain("private-source-value", error.ToString());
    }

    [TestMethod]
    [DataRow("product", FinOfficeFailure.ForeignCompany)]
    [DataRow("installation", FinOfficeFailure.ForeignCompany)]
    [DataRow("unknown", FinOfficeFailure.CompanyUnavailable)]
    [DataRow("leading-zero", FinOfficeFailure.CompanyUnavailable)]
    public async Task ForeignOrUnknownCompanyCannotOpenAnotherDatabase(string fault, FinOfficeFailure expected)
    {
        var company = fault switch
        {
            "product" => new CompanyKey(LexwareProductLine.Pro, "isolated-fin", "1"),
            "installation" => new CompanyKey(LexwareProductLine.FinOffice, "another-installation", "1"),
            "unknown" => new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "99"),
            _ => new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "01")
        };
        await using var provider = Build();
        var error = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => provider.GetRequiredService<IFinOfficeCompanySession>()
            .ReadAsync(company, (_, _) => Task.FromResult(0)));
        Assert.AreEqual(expected, error.Failure);
        Assert.IsEmpty(_manager.Connections);
    }

    [TestMethod]
    public async Task ParallelCompanyReadsUseIndependentConnectionsAndDisposeThem()
    {
        await using var provider = Build();
        var session = provider.GetRequiredService<IFinOfficeCompanySession>();
        var results = await Task.WhenAll(Enumerable.Range(1, 2).Select(nr => session.ReadAsync(
            new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", nr.ToString()), async (connection, token) =>
            {
                await Task.Delay(20, token);
                return await connection.QuerySingleAsync<string>("SELECT value FROM sentinel");
            })));
        CollectionAssert.AreEquivalent(new[] { "company-1", "company-2" }, results);
        Assert.AreEqual(2, _manager.Connections.Distinct().Count());
        Assert.AreEqual(1, _manager.DetectionCount);
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task CompanyReadsRefreshExpiredCatalogsAndInvalidateAfterReadErrors()
    {
        await using var provider = Build();
        var session = provider.GetRequiredService<IFinOfficeCompanySession>();
        var key = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        Task<string> Read() => session.ReadAsync(key, (connection, _) => connection.QuerySingleAsync<string>("SELECT value FROM sentinel"));

        Assert.AreEqual("company-1", await Read());
        _clock.AdvanceSeconds(4);
        Assert.AreEqual("company-1", await Read());
        Assert.AreEqual(1, _manager.DetectionCount);
        _clock.AdvanceSeconds(1);
        Assert.AreEqual("company-1", await Read());
        Assert.AreEqual(2, _manager.DetectionCount);

        var error = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(
            () => session.ReadAsync<string>(key, (_, _) => throw new IOException("synthetic read failure")));
        Assert.AreEqual(FinOfficeFailure.ReadFailed, error.Failure);
        Assert.AreEqual(2, _manager.DetectionCount);
        Assert.AreEqual("company-1", await Read());
        Assert.AreEqual(3, _manager.DetectionCount);
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task VanishedCompanyDatabaseInvalidatesTheRecentCatalogBeforeOpening()
    {
        await using var provider = Build();
        var session = provider.GetRequiredService<IFinOfficeCompanySession>();
        var selected = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        await session.ReadAsync(selected, (_, _) => Task.FromResult(true));
        File.Delete(_manager.CompanyPath(1));
        var unavailable = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(
            () => session.ReadAsync(selected, (_, _) => Task.FromResult(false)));
        Assert.AreEqual(FinOfficeFailure.CompanyUnavailable, unavailable.Failure);
        Assert.AreEqual(2, _manager.DetectionCount);
        Assert.AreEqual(1, _manager.Connections.Count);
        var other = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "2");
        Assert.AreEqual("company-2", await session.ReadAsync(other,
            (connection, _) => connection.QuerySingleAsync<string>("SELECT value FROM sentinel")));
        Assert.AreEqual(2, _manager.DetectionCount);
    }

    [TestMethod]
    public async Task ReadOnlySourceRejectsWritesAndDisposesOnFailure()
    {
        await using var provider = Build();
        var error = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => provider.GetRequiredService<IFinOfficeCompanySession>()
            .ReadAsync(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"),
                (connection, _) => connection.ExecuteAsync("INSERT INTO sentinel VALUES ('not-permitted')")));
        Assert.AreEqual(FinOfficeFailure.ReadFailed, error.Failure);
        using var check = await Open(_manager.CompanyPath(1), true);
        Assert.AreEqual(1, await check.ExecuteScalarAsync<long>("SELECT count(*) FROM sentinel"));
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task PreCancelledDiscoveryDoesNotTouchTheInstallation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await using var provider = Build();
        await Assert.ThrowsAsync<OperationCanceledException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync(cancellation.Token));
        Assert.IsEmpty(_manager.ReadOnlyRequests);
    }

    [TestMethod]
    public async Task CancellationAfterReadStartsWaitsForConnectionDisposalAndDropsTheResult()
    {
        await using var provider = Build();
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = provider.GetRequiredService<IFinOfficeCompanySession>().ReadAsync(
            new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"), async (_, _) =>
            {
                entered.SetResult();
                await release.Task;
                return "stale";
            }, cancellation.Token);
        await entered.Task;
        cancellation.Cancel();
        Assert.IsFalse(operation.IsCompleted);
        release.SetResult();
        await Assert.ThrowsAsync<OperationCanceledException>(() => operation);
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task DeterministicIdentityUsesCatalogPathAndSupportsAnExplicitPersistentId()
    {
        var first = await new FinOfficeInstallationSource(_manager, new FinOfficeConnectionOptions()).DetectAsync();
        var second = await new FinOfficeInstallationSource(_manager, new FinOfficeConnectionOptions()).DetectAsync();
        Assert.AreEqual(first.Id, second.Id);
        Assert.StartsWith("lexware-finoffice/", first.Id);
        Assert.DoesNotContain(_root, first.Id);
        var persistent = await new FinOfficeInstallationSource(_manager, new FinOfficeConnectionOptions { InstallationId = "persistent" }).DetectAsync();
        Assert.AreEqual("persistent", persistent.Id);
    }

    [TestMethod]
    public async Task ProductionRegistrationIsLazyAndResolvesTheActualQuantarixManager()
    {
        var services = new ServiceCollection();
        new FinOfficePluginServices().ConfigureServices(services);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        Assert.IsInstanceOfType<PcfkInstallationManager>(provider.GetRequiredService<IPcfkInstallationManager>());
        Assert.IsInstanceOfType<FinOfficeBusinessDirectory>(provider.GetRequiredService<IBusinessDirectory>());
        Assert.IsInstanceOfType<FinOfficeCompanySession>(provider.GetRequiredService<IFinOfficeCompanySession>());
    }

    [TestMethod]
    public async Task PartySnapshotsKeepNumbersNativeIdsRolesAndContactOwners()
    {
        await SeedPartiesAsync();
        await using var provider = Build();
        var company = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        var page = await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(company, new PageRequest()));
        Assert.AreEqual(company, page.Company);
        Assert.HasCount(6, page.Page.Items);
        Assert.HasCount(6, page.Page.Items.Select(party => party.Key).Distinct().ToArray());
        var customer = page.Page.Items.Single(party => party.Key.Kind == PartyKind.Customer && party.Key.ExternalId == "11");
        var supplier = page.Page.Items.Single(party => party.Key.Kind == PartyKind.Supplier);
        Assert.AreEqual("00042", customer.Number);
        Assert.AreEqual(customer.Number, supplier.Number);
        Assert.AreNotEqual(customer.Key, supplier.Key);
        Assert.AreEqual("Kunde Ä", customer.DisplayName);
        Assert.IsTrue(customer.IsInactive);
        Assert.IsNull(customer.SourceUpdatedAtUtc);
        Assert.AreEqual(new SourceRecord("fk_kd_view", "11"), customer.Source);
        var customerContact = page.Page.Items.Single(party => party.Key.Kind == PartyKind.CustomerContact && party.Key.OwnerExternalId == "11");
        var supplierContact = page.Page.Items.Single(party => party.Key.Kind == PartyKind.SupplierContact);
        Assert.AreEqual("77", customerContact.Key.ExternalId);
        Assert.AreEqual(customerContact.Key.ExternalId, supplierContact.Key.ExternalId);
        Assert.AreEqual("12", supplierContact.Key.OwnerExternalId);
        Assert.AreEqual(new SourceRecord("fk_kontaktperson", "77"), supplierContact.Source);
        Assert.IsFalse(page.Page.Items.Any(party => party.Key.ExternalId == "99"));
        AssertConnectionsDisposed();
    }

    [TestMethod]
    [DataRow(PartyKind.Customer, 2)]
    [DataRow(PartyKind.Supplier, 1)]
    [DataRow(PartyKind.CustomerContact, 2)]
    [DataRow(PartyKind.SupplierContact, 1)]
    public async Task PartyQueriesSelectExactRolesWithoutConfusingTheContactAssignmentCode(PartyKind kind, int count)
    {
        await SeedPartiesAsync();
        await using var provider = Build();
        var page = await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(
            new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"), new PageRequest(), Kind: kind));
        Assert.HasCount(count, page.Page.Items);
        Assert.IsTrue(page.Page.Items.All(party => party.Key.Kind == kind));
    }

    [TestMethod]
    public async Task PartyPagingSearchAndCompanyIsolationUseCompleteStableSnapshots()
    {
        await SeedPartiesAsync();
        await using var provider = Build();
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        var first = await directory.GetPartiesAsync(new PartyQuery(company, new PageRequest(limit: 1)));
        var second = await directory.GetPartiesAsync(new PartyQuery(company, new PageRequest(offset: 1, limit: 1)));
        Assert.IsTrue(first.Page.HasMore);
        Assert.AreEqual("11", first.Page.Items.Single().Key.ExternalId);
        Assert.AreEqual("13", second.Page.Items.Single().Key.ExternalId);
        var search = await directory.GetPartiesAsync(new PartyQuery(company, new PageRequest(limit: 1), "ALICE@EXAMPLE.INVALID", PartyKind.SupplierContact));
        Assert.AreEqual(PartyKind.SupplierContact, search.Page.Items.Single().Key.Kind);
        Assert.IsFalse(search.Page.HasMore);
        var other = await directory.GetPartiesAsync(new PartyQuery(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "2"), new PageRequest()));
        Assert.IsEmpty(other.Page.Items);
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task PartyDetailsRequireTheExactOwnerAndPreserveConfirmedNotFound()
    {
        await SeedPartiesAsync();
        await using var provider = Build();
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        var key = new PartyKey(company, PartyKind.SupplierContact, "77", "12");
        Assert.AreEqual(key, (await directory.GetPartyAsync(key))!.Key);
        Assert.IsNull(await directory.GetPartyAsync(new PartyKey(company, PartyKind.CustomerContact, "77", "13")));
        Assert.IsNull(await directory.GetPartyAsync(new PartyKey(company, PartyKind.Customer, "00042")));
        Assert.IsNull(await directory.GetPartyAsync(new PartyKey(company, PartyKind.Customer, "011")));
        Assert.IsNull(await directory.GetPartyAsync(new PartyKey(company, PartyKind.Customer, "12")));
    }

    [TestMethod]
    [DataRow("orphan-owner")]
    [DataRow("orphan-contact")]
    [DataRow("duplicate-link")]
    [DataRow("duplicate-id")]
    [DataRow("invalid-contact")]
    public async Task InconsistentContactRelationsCannotBecomeEmptyOrMisassignedParties(string fault)
    {
        await SeedPartiesAsync();
        using (var connection = await Open(_manager.CompanyPath(1), false))
        {
            await connection.ExecuteAsync(fault switch
            {
                "orphan-owner" => "INSERT INTO fk_kunde2kontaktperson VALUES (800, 2000, 77)",
                "orphan-contact" => "INSERT INTO fk_kunde2kontaktperson VALUES (800, 11, 2000)",
                "duplicate-link" => "INSERT INTO fk_kunde2kontaktperson VALUES (800, 11, 77)",
                "duplicate-id" => "UPDATE fk_kd_view SET lNr = 11 WHERE lNr = 12",
                _ => "UPDATE fk_kontaktperson SET lID = 0 WHERE lID = 77"
            });
        }
        await using var provider = Build();
        var error = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(
            new PartyQuery(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"), new PageRequest())));
        Assert.AreEqual(FinOfficeFailure.InvalidCatalog, error.Failure);
        Assert.DoesNotContain(_root, error.ToString());
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task MissingPartySchemaIsReadFailureRatherThanSuccessfulEmptyData()
    {
        await using var provider = Build();
        var error = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(
            new PartyQuery(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"), new PageRequest())));
        Assert.AreEqual(FinOfficeFailure.ReadFailed, error.Failure);
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task PartyReadsRejectForeignCompaniesAndAlreadyCancelledOperations()
    {
        await SeedPartiesAsync();
        await using var provider = Build();
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        foreach (var company in new[] { new CompanyKey(LexwareProductLine.Pro, "isolated-fin", "1"), new CompanyKey(LexwareProductLine.FinOffice, "foreign", "1") })
            await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() => directory.GetPartiesAsync(new PartyQuery(company, new PageRequest())));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => directory.GetPartiesAsync(
            new PartyQuery(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"), new PageRequest()), cancellation.Token));
        Assert.IsEmpty(_manager.Connections);
    }

    [TestMethod]
    [DataRow(PartyKind.Customer, "11")]
    [DataRow(PartyKind.Supplier, "12")]
    public async Task MainAndShippingAddressesKeepPcfkPhoneFieldsAndCountryNames(PartyKind kind, string id)
    {
        await SeedPartiesAsync();
        using (var db = await Open(_manager.CompanyPath(1), false))
            await db.ExecuteAsync("""
                UPDATE fk_kd_view SET szStrasse=@street, szZusatz=@extra, szPLZ=@postal, szOrt='Dresden',
                  szLand='DE', szLandBez='Deutschland', szTel1=@phone, szTel2=@phone, szFax='0351/99',
                  szLieferStrasse='Lieferweg 5', szLieferZusatz='Lager', szLieferPLZ='00123',
                  szLieferOrt='Wien', szLieferLand='AT', szLandBezLiefer=@country, szLieferTel='0043 1 234'
                WHERE lNr=@id
                """, new { id, street = PcfkDbString.Ansi("Hauptstraße 3a", 35), extra = PcfkDbString.Ansi("Haus B", 60),
                    postal = PcfkDbString.Ansi("01234", 10), phone = PcfkDbString.Ansi(" +49 (0)351 / 12-34", 20), country = PcfkDbString.Ansi("Österreich", 35) });
        await using var provider = Build();
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var key = new PartyKey(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"), kind, id);
        var party = (await directory.GetPartyAsync(key))!;
        Assert.HasCount(2, party.Addresses);
        var billing = party.Addresses.Single(address => address.Kind == AddressKind.Billing);
        Assert.AreEqual("Hauptstraße 3a", billing.Street);
        Assert.IsNull(billing.HouseNumber);
        Assert.AreEqual("Haus B", billing.AddressLine2);
        Assert.AreEqual("01234", billing.PostalCode);
        Assert.AreEqual("DE", billing.CountryCode);
        Assert.AreEqual("Deutschland", billing.Country);
        Assert.AreEqual(new SourceField("fk_kd_view", id, "szStrasse"), billing.Source);
        Assert.HasCount(3, billing.Phones);
        Assert.AreEqual(" +49 (0)351 / 12-34", billing.Phones[0].OriginalValue);
        Assert.AreEqual(billing.Phones[0].OriginalValue, billing.Phones[1].OriginalValue);
        Assert.AreNotEqual(billing.Phones[0].Source, billing.Phones[1].Source);
        Assert.AreEqual(new SourceField("fk_kd_view", id, "szTel1"), billing.Phones[0].Source);
        Assert.IsTrue(billing.Phones.All(phone => phone.E164 is null && phone.Extension is null));
        var shipping = party.Addresses.Single(address => address.Kind == AddressKind.Shipping);
        Assert.AreEqual("00123", shipping.PostalCode);
        Assert.AreEqual("Österreich", shipping.Country);
        Assert.AreEqual(new SourceField("fk_kd_view", id, "szLieferTel"), shipping.Phones.Single().Source);
        Assert.IsEmpty(party.Phones);
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task ContactPhoneAndMobileFieldsStayOwnedByEachExplicitContactKey()
    {
        await SeedPartiesAsync();
        using (var db = await Open(_manager.CompanyPath(1), false))
            await db.ExecuteAsync("UPDATE fk_kontaktperson SET szTel1='030/1', szTel2='030/2', szMobil='0171-1', szFax='030/9' WHERE lID=77");
        await using var provider = Build();
        var result = await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(
            new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"), new PageRequest()));
        var contacts = result.Page.Items.Where(party => party.Key.ExternalId == "77").ToArray();
        Assert.HasCount(2, contacts);
        foreach (var contact in contacts)
        {
            Assert.HasCount(4, contact.Phones);
            Assert.AreEqual("0171-1", contact.Phones.Single(phone => phone.Kind == PhoneKind.Mobile).OriginalValue);
            Assert.AreEqual(new SourceField("fk_kontaktperson", "77", "szMobil"), contact.Phones.Single(phone => phone.Kind == PhoneKind.Mobile).Source);
            Assert.IsEmpty(contact.Addresses);
        }
        var found = await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(
            result.Company, new PageRequest(), "0302"));
        CollectionAssert.AreEquivalent(contacts.Select(contact => contact.Key).ToArray(),
            found.Page.Items.Select(contact => contact.Key).ToArray());
    }

    [TestMethod]
    public async Task MissingShippingAndBlankNumbersStayEmptyWithoutInventingAdditionalAddresses()
    {
        await SeedPartiesAsync();
        using (var db = await Open(_manager.CompanyPath(1), false))
            await db.ExecuteAsync("UPDATE fk_kd_view SET szTel1=@phone, szTel2='', szLieferTel=''", new { phone = PcfkDbString.Ansi("   ", 20) });
        await using var provider = Build();
        var result = await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(
            new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"), new PageRequest(), Kind: PartyKind.Customer));
        Assert.IsTrue(result.Page.Items.All(party => party.Addresses.Length == 1 && party.Addresses[0].Kind == AddressKind.Billing));
        Assert.IsTrue(result.Page.Items.All(party => party.Addresses[0].Phones.IsEmpty));
    }

    [TestMethod]
    public async Task SwitchingDuringConnectionCreationDisposesTheOldReadBeforePublishingNewParties()
    {
        await SeedPartiesAsync();
        await using var provider = Build();
        await using var context = new CompanyContext();
        var first = new Company(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1"), "First");
        var second = new Company(new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "2"), "Second");
        await context.SelectAsync(first);
        using var old = context.BeginOperation();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _manager.ConnectionOpened = async mandant =>
        {
            if (mandant.Nr != 1) return;
            entered.TrySetResult();
            await release.Task; // Simulate non-cancellable upstream connection creation.
        };
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        Task<PartyPage> Read(CompanyKey company, CancellationToken token) =>
            directory.GetPartiesAsync(new PartyQuery(company, new PageRequest(), Kind: PartyKind.Customer), token);
        var dispatcher = new InlineUiDispatcher();
        var oldRead = old.LoadAndPublishAsync(dispatcher, Read, _ => Assert.Fail("Stale party data."), _ => Assert.Fail("Stale error view."));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        PartyPage? bound = null;
        try
        {
            await context.SelectAsync(second);
            using var current = context.BeginOperation();
            Assert.IsTrue(await current.LoadAndPublishAsync(dispatcher, Read, page => bound = page));
            Assert.AreEqual(second.Key, bound!.Company);
            Assert.IsEmpty(bound.Page.Items, "The second fixture company is genuinely empty, not a cancelled first-company result.");
            Assert.IsFalse(oldRead.IsCompleted);
        }
        finally { release.TrySetResult(); }

        await Assert.ThrowsAsync<OperationCanceledException>(() => oldRead);
        Assert.AreEqual(second.Key, bound!.Company);
        AssertConnectionsDisposed();
    }

    private async Task SeedPartiesAsync()
    {
        foreach (var nr in new[] { 1, 2 })
        {
            using var connection = await Open(_manager.CompanyPath(nr), false);
            await connection.ExecuteAsync("""
                CREATE TABLE fk_kd_view (lNr INTEGER, iKennung INTEGER, szKundenNr TEXT, szFirma TEXT,
                  szVorName TEXT, szName TEXT, szMatchcode TEXT, szEMail TEXT, fGeloescht INTEGER, datGeaendert INTEGER, szStrasse TEXT, szZusatz TEXT, szPLZ TEXT, szOrt TEXT, szLand TEXT, szLandBez TEXT, szTel1 TEXT, szTel2 TEXT, szFax TEXT, szLieferStrasse TEXT, szLieferZusatz TEXT, szLieferPLZ TEXT, szLieferOrt TEXT, szLieferLand TEXT, szLandBezLiefer TEXT, szLieferTel TEXT, szElectronicInvoiceRecipientEmail TEXT, fUseElectronicInvoiceRecipientEmail INTEGER);
                CREATE TABLE fk_kontaktperson (lID INTEGER, szVorname TEXT, szName TEXT, szEmail1 TEXT, szEmail2 TEXT, szTel1 TEXT, szTel2 TEXT, szMobil TEXT, szFax TEXT);
                CREATE TABLE fk_kunde2kontaktperson (lID INTEGER, lIdKunde INTEGER, lIdKontaktperson INTEGER);
                -- General assignment codes are deliberately unrelated to the customer owner ID.
                CREATE TABLE fk_kontaktperson2zuordnung (lId INTEGER, lIdKontaktperson INTEGER, lIdZuordnung INTEGER);
                """);
            if (nr != 1) continue;
            await connection.ExecuteAsync("""
                INSERT INTO fk_kd_view (lNr,iKennung,szKundenNr,szFirma,szVorName,szName,szMatchcode,szEMail,fGeloescht,datGeaendert) VALUES (11, 0, @number, @name, null, null, 'match', 'customer@example.invalid', 1, @modified);
                INSERT INTO fk_kd_view (lNr,iKennung,szKundenNr,szFirma,szVorName,szName,szMatchcode,szEMail,fGeloescht,datGeaendert) VALUES (12, 1, '00042', 'Lieferant', null, null, null, null, 0, null);
                INSERT INTO fk_kd_view (lNr,iKennung,szKundenNr,szFirma,szVorName,szName,szMatchcode,szEMail,fGeloescht,datGeaendert) VALUES (13, 0, '00013', null, 'Chris', 'Kunde', null, null, 0, null);
                INSERT INTO fk_kontaktperson (lID,szVorname,szName,szEmail1) VALUES (77, 'Alice', 'Kontakt', 'alice@example.invalid');
                INSERT INTO fk_kontaktperson (lID,szVorname,szName,szEmail1) VALUES (78, 'Chris', 'Kontakt', 'chris@example.invalid');
                INSERT INTO fk_kontaktperson (lID,szVorname,szName,szEmail1) VALUES (99, 'Ohne', 'Zuordnung', null);
                INSERT INTO fk_kunde2kontaktperson VALUES (1, 11, 77), (2, 12, 77), (3, 13, 78);
                INSERT INTO fk_kontaktperson2zuordnung VALUES (1, 99, 11);
                """, new { number = PcfkDbString.Ansi("00042", 20), name = PcfkDbString.Ansi("Kunde Ä", 60), modified = PcfkDateTimeConverter.ToLxDate(new DateOnly(2026, 11, 6)) });
        }
    }

    [TestMethod]
    [DataRow(PartyKind.Customer, "11")]
    [DataRow(PartyKind.Supplier, "12")]
    public async Task MasterDataWriteUsesTheCompanyViewAndRejectsAnOutdatedSnapshot(PartyKind kind, string id)
    {
        await SeedPartiesAsync();
        using (var connection = await Open(_manager.CompanyPath(1), false))
        {
            await connection.ExecuteAsync("""
                ALTER TABLE fk_kd_view RENAME TO party_fixture;
                CREATE VIEW fk_kd_view AS SELECT * FROM party_fixture;
                CREATE TRIGGER update_fk_kd_view INSTEAD OF UPDATE ON fk_kd_view BEGIN
                    UPDATE party_fixture SET szTel1 = new.szTel1, szOrt = new.szOrt, datGeaendert = new.datGeaendert
                    WHERE lNr = old.lNr AND iKennung = old.iKennung;
                END;
                """);
        }
        await using var provider = Build();
        var directory = (IPartyMasterDataDirectory)provider.GetRequiredService<IBusinessDirectory>();
        var key = new PartyKey(new(LexwareProductLine.FinOffice, "isolated-fin", "1"), kind, id);
        var original = (await directory.GetMasterDataAsync(key, default))!;
        var changed = original.Fields with { Telephone = "030123", City = "Köln" };
        var saved = await directory.SaveMasterDataAsync(original, changed, default);
        Assert.AreEqual(key, saved.Party.Key);
        Assert.AreEqual(changed, saved.Fields);
        await Assert.ThrowsExactlyAsync<PartyMasterDataConflictException>(() =>
            directory.SaveMasterDataAsync(original, original.Fields with { City = "Berlin" }, default));
        var wrongCompany = new PartyMasterData(original.Party with
        { Key = new PartyKey(new(LexwareProductLine.FinOffice, "isolated-fin", "2"), kind, id) }, original.Address);
        await Assert.ThrowsExactlyAsync<PartyMasterDataConflictException>(() =>
            directory.SaveMasterDataAsync(wrongCompany, changed, default));
        Assert.AreEqual(changed, (await directory.GetMasterDataAsync(key, default))!.Fields);
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task OrderPositionsStayBoundToTheCompanyRoleAndInternalOrderId()
    {
        await SeedOrdersAsync();
        await using var provider = Build();
        var source = (IPartyOrderSource)provider.GetRequiredService<IBusinessDirectory>();
        var companyA = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        var companyB = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "2");
        var from = new DateOnly(2026, 11, 6);
        var before = new DateOnly(2026, 12, 1);
        var customer = await source.ReadOrdersAsync(new(companyA, PartyKind.Customer, "11"), from, before, default);
        CollectionAssert.AreEqual(new[] { 102, 101 }, customer.Select(order => order.Id).ToArray());
        Assert.AreEqual("701", customer[1].Number);
        Assert.AreEqual(from, customer[1].EntryDate);
        Assert.IsEmpty(customer[0].Positions);
        CollectionAssert.AreEqual(new[]
        {
            new PartyOrderPosition("7", 51, "A-001", "Stift", "Stück", 2.5m),
            new PartyOrderPosition(null, null, null, "Hinweis", null, null) { CountsAsOrderedArticle = false }
        }, customer[1].Positions.ToArray());

        var supplier = (await source.ReadOrdersAsync(new(companyA, PartyKind.Supplier, "12"), from, before, default)).Single();
        Assert.AreEqual(201, supplier.Id);
        Assert.AreEqual("701", supplier.Number);
        Assert.AreEqual("B-001", supplier.Positions.Single().ArticleNumber);
        Assert.IsEmpty(await source.ReadOrdersAsync(new(companyA, PartyKind.Supplier, "11"), from, before, default));
        var otherCompany = (await source.ReadOrdersAsync(new(companyB, PartyKind.Customer, "11"), from, before, default)).Single();
        Assert.AreEqual(101, otherCompany.Id);
        Assert.AreEqual("C-001", otherCompany.Positions.Single().ArticleNumber);
        Assert.IsTrue(_manager.ReadOnlyRequests.All(readOnly => readOnly));
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task OrderReadRefusesNonCanonicalPartyKeysAndForeignInstallations()
    {
        await using var provider = Build();
        var source = (IPartyOrderSource)provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        var from = new DateOnly(2026, 11, 6);
        var before = new DateOnly(2026, 12, 1);
        var invalid = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() =>
            source.ReadOrdersAsync(new(company, PartyKind.Customer, "011"), from, before, default));
        Assert.AreEqual(FinOfficeFailure.InvalidCatalog, invalid.Failure);
        var foreign = new CompanyKey(LexwareProductLine.FinOffice, "foreign-installation", "1");
        var blocked = await Assert.ThrowsExactlyAsync<FinOfficeAdapterException>(() =>
            source.ReadOrdersAsync(new(foreign, PartyKind.Customer, "11"), from, before, default));
        Assert.AreEqual(FinOfficeFailure.ForeignCompany, blocked.Failure);
        Assert.IsEmpty(_manager.Connections);
    }

    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task FinOfficeViewsUseRealScopedSqliteRowsForBothDirections()
    {
        await SeedOrdersAsync();
        using (var connection = await Open(_manager.CompanyPath(1), false))
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            await connection.ExecuteAsync("""
                INSERT INTO fk_kd_view (lNr, iKennung, szKundenNr) VALUES (22, 1, '00042');
                INSERT INTO fk_auf_view VALUES
                    (501, 22, 5, 801, @recent, @recent, 0), (502, 22, 5, 802, @older, @older, 0),
                    (503, 22, 5, 803, @recent, @recent, 1);
                INSERT INTO fk_plst_view VALUES
                    (501, 501, 1, 1, 51, 'B-001', 'Artikel', NULL, @unit, 4, 0),
                    (502, 501, 2, 2, 51, 'B-001', 'Alternative', NULL, @unit, 100, 5),
                    (503, 502, 1, 1, 51, 'B-ALT', 'Artikel', NULL, @unit, 3, 0),
                    (504, 502, 2, 2, 51, 'B-ALT', 'Artikel', NULL, @unit, -1, 0),
                    (505, 502, 3, 3, 51, 'B-ALT', 'Artikel', NULL, 'Karton', 20, 0),
                    (506, 503, 1, 1, 51, 'B-001', 'Storno', NULL, @unit, 80, 0);
                """, new
            {
                recent = PcfkDateTimeConverter.ToLxDate(today.AddDays(-1)),
                older = PcfkDateTimeConverter.ToLxDate(today.AddDays(-2)),
                unit = PcfkDbString.Ansi("Stück", 20)
            });
        }

        await using var provider = Build();
        var host = new OrderViewHost();
        var plugin = new LexwarePlugin(host, provider.GetRequiredService<IBusinessDirectory>());
        plugin.Initialize(host);
        plugin.Configure(host);
        var party = new PartyKey(new(LexwareProductLine.FinOffice, "isolated-fin", "1"), PartyKind.Supplier, "22");
        try
        {
            using var orders = await plugin.CreateViewAsync("orders", party, default);
            var (master, detail) = ReadOrderGrids(orders);
            Assert.AreEqual(2, master.DataRowCount);
            Assert.AreEqual("801", master.GetRowCellValue(0, "Number"));
            Assert.AreEqual(2, detail.DataRowCount);
            Assert.AreEqual("Alternative", detail.GetRowCellValue(1, "Description"));
            master.FocusedRowHandle = 1;
            Assert.AreEqual(3, detail.DataRowCount);

            using var topItems = await plugin.CreateViewAsync("top-items", party, default);
            var (articles, documents) = ReadOrderGrids(topItems);
            Assert.AreEqual(2, articles.DataRowCount);
            Assert.AreEqual("Karton", articles.GetRowCellValue(0, "Unit"));
            Assert.AreEqual(20m, articles.GetRowCellValue(0, "Quantity"));
            Assert.AreEqual("802", documents.GetRowCellValue(0, "Number"));
            articles.FocusedRowHandle = 1;
            Assert.AreEqual("Stück", articles.GetRowCellValue(1, "Unit"));
            Assert.AreEqual(6m, articles.GetRowCellValue(1, "Quantity"));
            Assert.AreEqual(2, documents.DataRowCount);
            Assert.AreEqual("801", documents.GetRowCellValue(0, "Number"));
            Assert.AreEqual("802", documents.GetRowCellValue(1, "Number"));
            Assert.AreEqual(2m, documents.GetRowCellValue(1, "Quantity"));
        }
        finally { plugin.Shutdown(); }
        Assert.IsTrue(_manager.ReadOnlyRequests.All(readOnly => readOnly));
        AssertConnectionsDisposed();
    }

    private static (GridView Master, GridView Detail) ReadOrderGrids(IPluginViewLease lease)
    {
        Assert.IsInstanceOfType<PartyOrderPage>(lease.View);
        Assert.IsFalse(lease.View.IsHandleCreated);
        var master = (GridControl)lease.View.Controls.Find("masterGrid", true).Single();
        var detail = (GridControl)lease.View.Controls.Find("detailGrid", true).Single();
        master.ForceInitialize();
        detail.ForceInitialize();
        return ((GridView)master.MainView, (GridView)detail.MainView);
    }

    private sealed class OrderViewHost : Quantarix.Plugin.Abstractions.IPluginHost, IWawiCallHostServices
    {
        public Quantarix.Plugin.Abstractions.ILogger Logger => throw new NotSupportedException();
        public ICompanyContext Companies => throw new NotSupportedException();
        public IUiDispatcher UiDispatcher => throw new NotSupportedException();
        public ICallHistoryService History => throw new NotSupportedException();
    }

    [TestMethod]
    public async Task PurchaseReadUsesOnlyScopedSupplierAndSeparatesPurchaseKinds()
    {
        await SeedOrdersAsync();
        using (var connection = await Open(_manager.CompanyPath(1), false))
        {
            await connection.ExecuteAsync("""
                ALTER TABLE fk_auf_view ADD COLUMN lProjektNr INTEGER;
                UPDATE fk_auf_view SET lProjektNr=9 WHERE lNr=201;
                INSERT INTO fk_auf_view VALUES
                    (210, 12, 16, 811, @day, @day, 0, NULL), (211, 12, 18, 812, @day, @day, 0, 9),
                    (212, 12, 18, 813, @day, @day, 1, 9), (213, 11, 5, 814, @day, @day, 0, 9);
                """, new { day = PcfkDateTimeConverter.ToLxDate(new DateOnly(2026, 11, 6)) });
        }
        await using var provider = Build();
        var source = (IPartyPurchaseSource)provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        var from = new DateOnly(2026, 11, 6);
        var before = new DateOnly(2026, 12, 1);
        var customer = await source.ReadPurchasesAsync(new(company, PartyKind.Customer, "11"), from, before, default);
        StringAssert.Contains(customer.Message!, "keine eindeutige Zuordnung");
        Assert.IsEmpty(_manager.Connections);
        var supplier = await source.ReadPurchasesAsync(new(company, PartyKind.Supplier, "12"), from, before, default);
        CollectionAssert.AreEqual(new[] { PartyPurchaseKind.Order, PartyPurchaseKind.GoodsReceipt, PartyPurchaseKind.Invoice },
            supplier.Items.Select(item => item.Kind).ToArray());
        Assert.AreEqual("9", supplier.Items[0].ProjectReference);
        var wrongRole = await source.ReadPurchasesAsync(new(company, PartyKind.Supplier, "11"), from, before, default);
        Assert.IsEmpty(wrongRole.Items);
        Assert.IsTrue(_manager.ReadOnlyRequests.All(readOnly => readOnly));
        AssertConnectionsDisposed();
    }

    [TestMethod]
    public async Task ProjectsRequireCustomerOwnershipOrTheSupplierPurchaseForeignKey()
    {
        await SeedOrdersAsync();
        using (var connection = await Open(_manager.CompanyPath(1), false))
        {
            await connection.ExecuteAsync("""
                CREATE TABLE fk_prj_view (lNr INTEGER PRIMARY KEY, lKunde INTEGER, szProjektNr TEXT,
                    szBezeichnung TEXT, datStartIst INTEGER, datEndeIst INTEGER, fAbgeschlossen INTEGER);
                ALTER TABLE fk_auf_view ADD COLUMN lProjektNr INTEGER;
                INSERT INTO fk_prj_view VALUES
                    (5, 11, 'P-C', 'Kundenprojekt', @day, NULL, 1),
                    (6, 13, 'P-S', 'Lieferantenprojekt', NULL, NULL, 0),
                    (7, 13, 'P-X', 'Falscher Belegtyp', NULL, NULL, 0),
                    (8, 13, 'P-O', 'Ausserhalb des Zeitraums', NULL, NULL, NULL),
                    (9, 13, 'P-K', 'Stornierter Beleg', NULL, NULL, NULL);
                UPDATE fk_auf_view SET lProjektNr=6 WHERE lNr=201;
                UPDATE fk_auf_view SET lProjektNr=7 WHERE lNr=202;
                INSERT INTO fk_auf_view VALUES
                    (211, 12, 5, 811, @old, @old, 0, 8),
                    (212, 12, 18, 812, @day, @day, 1, 9),
                    (213, 12, 16, 813, @day, @day, 0, 6);
                """, new
            {
                day = PcfkDateTimeConverter.ToLxDate(new DateOnly(2026, 11, 6)),
                old = PcfkDateTimeConverter.ToLxDate(new DateOnly(2024, 11, 6))
            });
        }
        await using var provider = Build();
        var source = (IPartyProjectSource)provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        var today = new DateOnly(2026, 12, 1);
        var customer = (await source.ReadProjectsAsync(new(company, PartyKind.Customer, "11"), today, default)).Items.Single();
        Assert.AreEqual(new PartyProject("P-C", "Kundenprojekt", new(2026, 11, 6), null, true), customer);
        var supplier = await source.ReadProjectsAsync(new(company, PartyKind.Supplier, "12"), today, default);
        Assert.AreEqual("P-S", supplier.Items.Single().Number);
        Assert.AreEqual(false, supplier.Items.Single().Completed);
        var unlinked = await source.ReadProjectsAsync(new(company, PartyKind.Supplier, "11"), today, default);
        Assert.IsEmpty(unlinked.Items);
        StringAssert.Contains(unlinked.Message!, "keine auflösbare Projektzuordnung");
        var missing = await source.ReadProjectsAsync(new(new(LexwareProductLine.FinOffice, "isolated-fin", "2"), PartyKind.Customer, "11"), today, default);
        Assert.IsEmpty(missing.Items);
        StringAssert.Contains(missing.Message!, "konnte die Projektdaten nicht lesen");
        Assert.IsTrue(_manager.ReadOnlyRequests.All(readOnly => readOnly));
        AssertConnectionsDisposed();
    }

    private async Task SeedOrdersAsync()
    {
        await SeedPartiesAsync();
        foreach (var nr in new[] { 1, 2 })
        {
            using var connection = await Open(_manager.CompanyPath(nr), false);
            await connection.ExecuteAsync("""
                CREATE TABLE fk_auf_view (lNr INTEGER PRIMARY KEY, lKunde INTEGER, iKennung INTEGER,
                    lBelegNr INTEGER, datErfass INTEGER, datBeleg INTEGER, fStorniert INTEGER);
                CREATE TABLE fk_plst_view (lNr INTEGER PRIMARY KEY, lAuftrNr INTEGER, iLfdNr INTEGER, iPos INTEGER,
                    lArtikelNr INTEGER, szArtikelNr TEXT, szBezeichnung TEXT, szText TEXT, szEinheit TEXT, dftMenge REAL, iTyp INTEGER);
                """);
            var dates = new
            {
                first = PcfkDateTimeConverter.ToLxDate(new DateOnly(2026, 11, 6)),
                second = PcfkDateTimeConverter.ToLxDate(new DateOnly(2026, 11, 7)),
                before = PcfkDateTimeConverter.ToLxDate(new DateOnly(2026, 12, 1)),
                outside = PcfkDateTimeConverter.ToLxDate(new DateOnly(2026, 11, 5)),
                unit = PcfkDbString.Ansi("Stück ", 20)
            };
            if (nr == 2)
            {
                await connection.ExecuteAsync("""
                    INSERT INTO fk_kd_view (lNr, iKennung, szKundenNr) VALUES (11, 0, '00042');
                    INSERT INTO fk_auf_view VALUES (101, 11, 1, 701, @first, @first, 0);
                    INSERT INTO fk_plst_view VALUES (1, 101, 1, 7, 51, 'C-001', 'Artikel Mandant 2', NULL, @unit, 99, 0);
                    """, dates);
                continue;
            }
            await connection.ExecuteAsync("""
                UPDATE fk_kd_view SET szKundenNr = '00042' WHERE lNr = 13;
                INSERT INTO fk_auf_view VALUES
                    (101, 11, 1, 701, @first, @outside, 0),
                    (102, 11, 1, 702, 0, @second, NULL),
                    (103, 11, 1, 703, @before, @second, 0),
                    (104, 11, 1, 704, NULL, @outside, 0),
                    (105, 11, 1, 705, @second, @second, 1),
                    (106, 11, 3, 706, @second, @second, 0),
                    (201, 12, 5, 701, @second, @second, 0),
                    (202, 12, 1, 702, @second, @second, 0),
                    (301, 13, 1, 701, @second, @second, 0);
                INSERT INTO fk_plst_view VALUES
                    (1, 101, 2, NULL, NULL, NULL, ' ', 'Hinweis', NULL, NULL, 2),
                    (2, 101, 1, 7, 51, 'A-001' || char(0) || 'alt', 'Stift', NULL, @unit, 2.5, 0),
                    (3, 201, 1, 7, 51, 'B-001', 'Artikel Lieferant', NULL, @unit, 5, 0),
                    (4, 301, 1, 7, 51, 'FREMD', 'Gleiche sichtbare Kundennummer', NULL, @unit, 100, 0),
                    (5, 105, 1, 7, 51, 'STORNO', 'Stornierter Beleg', NULL, @unit, 100, 0);
                """, dates);
        }
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public async Task BothContactMailsAndMainDeliveryOverrideRemainBoundToCustomersAndSuppliers(int enabled)
    {
        await SeedPartiesAsync();
        using (var db = await Open(_manager.CompanyPath(1), false))
        {
            await db.ExecuteAsync("UPDATE fk_kd_view SET szElectronicInvoiceRecipientEmail='billing@example.test', fUseElectronicInvoiceRecipientEmail=@enabled WHERE lNr=12", new { enabled });
            await db.ExecuteAsync("UPDATE fk_kontaktperson SET szEmail2='second@example.test',szTel1='1',szTel2='2',szMobil='3',szFax='4' WHERE lID=77");
        }
        await using var provider = Build(); var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.FinOffice, "isolated-fin", "1");
        var page = await directory.GetPartiesAsync(new(company, new()));
        var contacts = page.Page.Items.Where(item => item.Key.ExternalId == "77" && item.Key.OwnerExternalId is not null).ToArray();
        Assert.HasCount(2, contacts);
        foreach (var contact in contacts)
        {
            Assert.HasCount(2, contact.Emails); Assert.HasCount(4, contact.Phones); Assert.AreEqual(Party.CurrentContactFieldsVersion, contact.ContactFieldsVersion);
            Assert.AreEqual(new SourceField("fk_kontaktperson", "77", "szEmail2"), contact.Emails[1].Source);
        }
        var supplier = page.Page.Items.Single(item => item.Key.Kind == PartyKind.Supplier);
        Assert.AreEqual(enabled != 0, supplier.Emails.Single(item => item.Source.FieldName == "szElectronicInvoiceRecipientEmail").UseForMatching);
        Assert.IsFalse(page.Page.Items.Any(item => item.Key.ExternalId == "99"));
    }

    private void AssertConnectionsDisposed()
    {
        foreach (var connection in _manager.Connections)
            Assert.ThrowsExactly<ObjectDisposedException>(() => _ = connection.State);
    }

    private ServiceProvider Build()
    {
        var services = new ServiceCollection();
        new FinOfficePluginServices().ConfigureServices(services);
        services.AddSingleton<IPcfkInstallationManager>(_manager);
        services.AddSingleton<IFinOfficeCatalogLocation>(new FixtureCatalogLocation(_manager.CatalogPath));
        services.AddSingleton<TimeProvider>(_clock);
        services.AddSingleton(new FinOfficeConnectionOptions { InstallationId = "isolated-fin" });
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static Task<IDbConnection> Open(string path, bool readOnly)
        => new PcfkSqliteConnectionFactory(new PcfkConnectionOptions { DatabasePath = path, ReadOnly = readOnly }).CreateOpenConnectionAsync();

    private sealed class FixtureCatalogLocation(string path) : IFinOfficeCatalogLocation
    {
        public string ReadCatalogPath() => path;
    }

    private sealed class CatalogClock : TimeProvider
    {
        private long _milliseconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _milliseconds;
        public void AdvanceSeconds(int seconds) => _milliseconds += seconds * 1000L;
    }

    private sealed class FixtureManager(string root) : IPcfkInstallationManager
    {
        private int _detectionCount;
        public int DetectionCount => Volatile.Read(ref _detectionCount);
        public string CatalogPath { get; } = Path.Combine(root, "companies.dbs");
        public ConcurrentBag<bool> ReadOnlyRequests { get; } = [];
        public ConcurrentBag<IDbConnection> Connections { get; } = [];
        public Exception? DetectionError { get; set; }
        public Func<PcfkInstallationInfo, PcfkInstallationInfo>? Transform { get; set; }
        public Func<PcfkMandantInfo, Task>? ConnectionOpened { get; set; }
        public string CompanyPath(int nr) => Path.Combine(root, nr.ToString("D8"), "fkstdcompany.dbs");
        public async Task<PcfkInstallationInfo> GetInstallationAsync(bool readOnly = true)
        {
            Interlocked.Increment(ref _detectionCount);
            ReadOnlyRequests.Add(readOnly);
            if (DetectionError is not null) throw DetectionError;
            using var connection = await Open(CatalogPath, readOnly);
            var rows = await new PcfkFirmaRepository(connection).GetAllAsync();
            var mandants = rows.Select(row => new PcfkMandantInfo(row, null, null, Path.GetDirectoryName(CompanyPath(row.Nr))!, CompanyPath(row.Nr))).ToArray();
            var result = new PcfkInstallationInfo(root, CatalogPath, mandants);
            return Transform?.Invoke(result) ?? result;
        }
        public async Task<IReadOnlyList<PcfkMandantInfo>> GetMandantenAsync(bool readOnly = true) => (await GetInstallationAsync(readOnly)).Mandanten;
        public async Task<PcfkMandantInfo?> GetMandantAsync(int firmaNr, bool readOnly = true) => (await GetMandantenAsync(readOnly)).SingleOrDefault(mandant => mandant.Nr == firmaNr);
        public Task<IDbConnection> CreateCompaniesConnectionAsync(bool readOnly = true) => Open(CatalogPath, readOnly);
        public async Task<IDbConnection> CreateMandantConnectionAsync(PcfkMandantInfo mandant, bool readOnly = true)
        {
            ReadOnlyRequests.Add(readOnly);
            var connection = await Open(mandant.DatabasePath, readOnly);
            Connections.Add(connection);
            if (ConnectionOpened is not null) await ConnectionOpened(mandant);
            return connection;
        }
    }
}
