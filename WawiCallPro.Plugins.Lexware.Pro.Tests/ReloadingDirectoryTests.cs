using System.Collections.Immutable;
using System.Diagnostics.Tracing;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugins.Lexware.Pro.Tests;

[TestClass]
public sealed class ReloadingDirectoryTests
{
    [TestMethod]
    public async Task BusinessDataCacheHonorsLifetimeCompanyRangeAndConnection()
    {
        using var trace = new BusinessCacheListener();
        var clock = new TestClock();
        var configuration = new Configuration();
        configuration.Set("A");
        var factory = new Factory();
        await using var directory = new ReloadingProBusinessDirectory(configuration, factory, new(null!, null!, null!), clock);
        var party = new PartyKey(new(LexwareProductLine.Pro, "A", "1"), PartyKind.Customer, "1");
        var day = new DateOnly(2026, 12, 4);
        await directory.ReadOrdersAsync(party, day, day.AddDays(1), default);
        await directory.ReadOrdersAsync(party, day, day.AddDays(1), default);
        var first = factory.Created.Single();
        Assert.AreEqual(2, first.OrderReads);

        configuration.SetBusinessCache(15);
        await directory.ReadOrdersAsync(party, day, day.AddDays(1), default);
        await directory.ReadOrdersAsync(party, day, day.AddDays(1), default);
        Assert.AreEqual(3, first.OrderReads);
        configuration.SetBusinessCache(20);
        await directory.ReadOrdersAsync(party, day, day.AddDays(1), default);
        Assert.AreEqual(3, first.OrderReads, "A still-fresh snapshot survives a positive TTL change.");
        await directory.ReadOrdersAsync(new(new(LexwareProductLine.Pro, "A", "2"), PartyKind.Customer, "1"), day, day.AddDays(1), default);
        await directory.ReadOrdersAsync(party, day, day.AddDays(2), default);
        Assert.AreEqual(5, first.OrderReads);
        clock.Advance(TimeSpan.FromMinutes(15));
        configuration.SetBusinessCache(15);
        await directory.ReadOrdersAsync(party, day, day.AddDays(1), default);
        Assert.AreEqual(6, first.OrderReads);

        await directory.ReadPurchasesAsync(party, day, day.AddDays(1), default);
        await directory.ReadPurchasesAsync(party, day, day.AddDays(1), default);
        Assert.AreEqual(1, first.PurchaseReads);
        await directory.ReadProjectsAsync(party, day, default);
        await directory.ReadProjectsAsync(party, day, default);
        Assert.AreEqual(2, first.ProjectReads, "Eine Fehlermeldung darf einen späteren Abruf nicht verhindern.");

        configuration.SetBusinessCache(0);
        configuration.SetBusinessCache(15);
        await directory.ReadOrdersAsync(party, day, day.AddDays(1), default);
        Assert.AreEqual(7, first.OrderReads);
        configuration.Set("A");
        await directory.ReadOrdersAsync(party, day, day.AddDays(1), default);
        Assert.IsTrue(first.Disposed);
        Assert.AreEqual(1, factory.Created[1].OrderReads);
        Assert.Contains("SourceLoad", trace.Events);
        Assert.Contains("CacheHit", trace.Events);
    }

    [TestMethod]
    public async Task MasterDataWriteInvalidatesOnlyTheAffectedParty()
    {
        var configuration = new Configuration();
        configuration.Set("A");
        configuration.SetBusinessCache(15);
        var factory = new Factory();
        await using var directory = new ReloadingProBusinessDirectory(configuration, factory, new(null!, null!, null!));
        var company = new CompanyKey(LexwareProductLine.Pro, "A", "1");
        var original = new PartyMasterData(new Party { Key = new(company, PartyKind.Customer, "1"), DisplayName = "Ada" },
            new PartyAddress { ExternalId = "1", Kind = AddressKind.Billing });
        var other = new PartyKey(company, PartyKind.Customer, "2");
        var day = new DateOnly(2026, 12, 4);
        await directory.ReadOrdersAsync(original.Party.Key, day, day.AddDays(1), default);
        var session = factory.Created.Single();
        session.ProjectsAvailable = true;
        await directory.ReadProjectsAsync(original.Party.Key, day, default);
        await directory.ReadOrdersAsync(other, day, day.AddDays(1), default);
        await directory.ReadProjectsAsync(original.Party.Key, day, default);
        Assert.AreEqual(1, session.ProjectReads);

        await directory.SaveMasterDataAsync(original, original.Fields with { City = "Berlin" }, default);
        await directory.ReadOrdersAsync(other, day, day.AddDays(1), default);
        Assert.AreEqual(2, session.OrderReads);
        await directory.ReadOrdersAsync(original.Party.Key, day, day.AddDays(1), default);
        await directory.ReadProjectsAsync(original.Party.Key, day, default);
        Assert.AreEqual(3, session.OrderReads);
        Assert.AreEqual(2, session.ProjectReads);
    }

    [TestMethod]
    public async Task ExplicitRefreshInvalidatesOnlyTheSelectedParty()
    {
        var configuration = new Configuration();
        configuration.Set("A");
        configuration.SetBusinessCache(15);
        var factory = new Factory();
        await using var directory = new ReloadingProBusinessDirectory(configuration, factory, new(null!, null!, null!));
        var company = new CompanyKey(LexwareProductLine.Pro, "A", "1");
        var party = new PartyKey(company, PartyKind.Customer, "1");
        var other = new PartyKey(company, PartyKind.Customer, "2");
        var day = new DateOnly(2026, 12, 4);
        await directory.ReadOrdersAsync(party, day, day.AddDays(1), default);
        await directory.ReadOrdersAsync(other, day, day.AddDays(1), default);
        await directory.InvalidateBusinessCacheAsync(party, default);
        await directory.ReadOrdersAsync(other, day, day.AddDays(1), default);
        Assert.AreEqual(2, factory.Created.Single().OrderReads);
        await directory.ReadOrdersAsync(party, day, day.AddDays(1), default);
        Assert.AreEqual(3, factory.Created.Single().OrderReads);
    }

    [TestMethod]
    public async Task CommittedAccountChangesReplaceTheSessionAndRemovalFailsClosed()
    {
        var configuration = new Configuration(); var factory = new Factory();
        await using var directory = new ReloadingProBusinessDirectory(configuration, factory, new(null!, null!, null!));
        Assert.IsFalse(directory.IsConnectionConfigured);
        await Assert.ThrowsExactlyAsync<ProAdapterException>(() => directory.GetCompaniesAsync());
        Assert.AreEqual(0, factory.Created.Count);
        configuration.Set("A");
        Assert.AreEqual("A", (await directory.GetCompaniesAsync())[0].Key.InstallationId);
        await directory.GetCompaniesAsync(); Assert.AreEqual(1, factory.Created.Count);
        configuration.Set("B");
        Assert.AreEqual("B", (await directory.GetCompaniesAsync())[0].Key.InstallationId);
        Assert.IsTrue(factory.Created[0].Disposed);
        Assert.IsFalse(factory.Created[1].Disposed);
        configuration.Set(null);
        await Assert.ThrowsExactlyAsync<ProAdapterException>(() => directory.GetCompaniesAsync());
        Assert.IsTrue(factory.Created[1].Disposed);
    }
    [TestMethod]
    public async Task OldInFlightAccountCannotPublishAfterSaveAndShutdownWaitsForItsOwner()
    {
        var configuration = new Configuration(); configuration.Set("A"); var factory = new Factory();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Wait = async token => { entered.TrySetResult(); await release.Task.WaitAsync(token); };
        await using var directory = new ReloadingProBusinessDirectory(configuration, factory, new(null!, null!, null!));
        var reading = directory.GetCompaniesAsync(); await entered.Task;
        configuration.Set("B");
        var next = directory.GetCompaniesAsync(); Assert.IsFalse(next.IsCompleted);
        Assert.IsFalse(factory.Created[0].Disposed);
        release.TrySetResult();
        var rejected = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => reading);
        Assert.AreEqual(ProFailure.ForeignCompany, rejected.Failure);
        Assert.AreEqual("B", (await next)[0].Key.InstallationId);
        Assert.IsTrue(factory.Created[0].Disposed);
        await directory.DisposeAsync(); Assert.IsTrue(factory.Created[1].Disposed);
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => directory.GetCompaniesAsync());
    }
    private sealed class Configuration : IPluginConnectionConfiguration
    {
        public long Revision { get; private set; }
        public PartyBusinessCachePolicy BusinessCache { get; private set; } = PartyBusinessCachePolicy.Disabled;
        internal void SetBusinessCache(int minutes) =>
            BusinessCache = new(minutes) { ResetVersion = BusinessCache.ResetVersion + (minutes == 0 ? 1 : 0) };
        private ProConnectionConfiguration? _current;
        internal void Set(string? installation) { _current = installation is null ? null : new() { InstallationId = installation }; Revision++; }
        public ProConnectionConfiguration? ReadPro() => _current;
        public string? ReadFinOfficeInstallationId() => null;
    }

    private sealed class TestClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        internal void Advance(TimeSpan interval) => _timestamp += interval.Ticks;
    }

    private sealed class BusinessCacheListener : EventListener
    {
        internal System.Collections.Concurrent.ConcurrentQueue<string> Events { get; } = new();

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "WawiCallPro-LexwarePro-BusinessCache")
                EnableEvents(source, EventLevel.Informational);
        }

        protected override void OnEventWritten(EventWrittenEventArgs args)
        {
            if (args.EventName is "SourceLoad" or "CacheHit") Events.Enqueue(args.EventName);
        }
    }
    private sealed class Factory : IProDirectoryFactory
    {
        internal List<Lease> Created = [];
        internal Func<CancellationToken, Task>? Wait;
        public IProDirectoryLease Create(ProConnectionConfiguration settings)
        {
            var lease = new Lease(settings.InstallationId!, Wait); Created.Add(lease); return lease;
        }
        IPluginConnectionDirectory IPluginConnectionDirectoryFactory.Create(ProConnectionConfiguration settings) => Create(settings);
    }
    private sealed class Lease(string installation, Func<CancellationToken, Task>? wait) : IProDirectoryLease, IPartyMasterDataDirectory,
        IPartyOrderSource, IPartyPurchaseSource, IPartyProjectSource
    {
        internal bool Disposed;
        internal int OrderReads;
        internal int PurchaseReads;
        internal int ProjectReads;
        internal bool ProjectsAvailable;
        public IBusinessDirectory Directory => this;
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
        public async Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken cancellationToken = default)
        {
            if (wait is not null) await wait(cancellationToken);
            return [new(new(LexwareProductLine.Pro, installation, "1"), "Testfirma")];
        }
        public Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Party?> GetPartyAsync(PartyKey key, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PartyMasterData?> GetMasterDataAsync(PartyKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<PartyMasterData> SaveMasterDataAsync(PartyMasterData original, PartyMasterFields changes, CancellationToken token) =>
            Task.FromResult(original with { Address = original.Address with { City = changes.City } });
        public Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token)
        {
            OrderReads++;
            return Task.FromResult(ImmutableArray<PartyOrder>.Empty);
        }
        public Task<PartyBusinessList<PartyPurchase>> ReadPurchasesAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token)
        {
            PurchaseReads++;
            return Task.FromResult(new PartyBusinessList<PartyPurchase>([]));
        }
        public Task<PartyBusinessList<PartyProject>> ReadProjectsAsync(PartyKey party, DateOnly today, CancellationToken token)
        {
            ProjectReads++;
            return Task.FromResult(ProjectsAvailable ? new PartyBusinessList<PartyProject>([], "Keine Projekte gefunden.")
                : new PartyBusinessList<PartyProject>([], "Quelle aktuell nicht erreichbar.") { IsComplete = false });
        }
    }
}
