using Quantarix.Plugin.Abstractions;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.Plugins.Lexware.Pro;

[PluginServices(typeof(ProPluginServices))]
public sealed class LexwarePlugin(
    IWawiCallHostServices services,
    IBusinessDirectory directory,
    IProDirectoryFactory directories,
    IPluginConnectionConfiguration? configuration = null) : IWawiCallPluginMasterData, IWawiCallPluginWorkspaces, IWawiCallPluginSettings, IWawiCallPluginShell, IBusinessDirectoryConnectionState, ICachedPartyRecordViews, IAsyncWawiCallPluginViews, IPartyBusinessCacheInvalidation
{
    private bool _initialized;
    private bool _configured;
    public string Name => "Lexware Pro";
    public Version Version { get; } = new(1, 0);
    public LexwareProductLine ProductLine => LexwareProductLine.Pro;
    public long ConnectionRevision => (directory as IBusinessDirectoryConnectionState)?.ConnectionRevision ?? 0;
    public bool IsConnectionConfigured => directory is not IBusinessDirectoryConnectionState connection || connection.IsConnectionConfigured;
    public IBusinessDirectory Directory => _configured ? directory : throw new InvalidOperationException("Plugin is not configured.");
    public IPartyMasterDataDirectory MasterData => (IPartyMasterDataDirectory)Directory;
    public Task InvalidateBusinessCacheAsync(PartyKey party, CancellationToken cancellationToken) =>
        Directory is IPartyBusinessCacheInvalidation cache
            ? cache.InvalidateBusinessCacheAsync(party, cancellationToken) : Task.CompletedTask;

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
        host.RegisterNavigation(new("lexware-einrichtung", "Lexware-Zugang und Mandanten",
            "Den Lexware-Bereich im Einstellungsdialog öffnen.", PluginShellIcon.Settings, PluginNavigationTarget.PluginSettings));
        host.RegisterButton(new("geschaeftspartner", "stammdaten", "geschaeftspartner"));
        host.RegisterButton(new("lexware-einrichtung", "lexware-einrichtung", "lexware-einrichtung"));
    }

    public IPluginLifetimeResource CreatePartySearch(IPartySearchWorkspaceFactory factory) => _configured
        ? factory.Create() : throw new InvalidOperationException("Plugin is not configured.");

    private static readonly IReadOnlyList<PluginViewDescriptor> ProRecordViews = Array.AsReadOnly(
        PartyBusinessViews.RecordViews.Select(view => view.Id is "open-items" or "payment-behavior" or "revenue-trend"
            ? view with { IsPlaceholder = false, OwnerKind = PartyKind.Customer } : view)
            .Append(new PluginViewDescriptor("subscriptions", "Abo-Vorlagen")).ToArray());

    public IReadOnlyList<PluginViewDescriptor> GetViews() => ProRecordViews;

    public IPluginViewLease CreateView(string id, PartyKey party) => _configured && party.Company.ProductLine == ProductLine
        ? PartyBusinessViews.CreatePlaceholder(id, party) : throw new InvalidOperationException("Plugin context is not available.");

    public IPluginViewLease CreateCachedPartyRecord(PartyKey selected, System.Collections.Immutable.ImmutableArray<Party> parties) =>
        _configured && selected.Company.ProductLine == ProductLine
            ? PartyBusinessViews.CreatePartyRecord(selected, parties)
            : throw new InvalidOperationException("Plugin context is not available.");

    public Task<IPluginViewLease> CreateViewAsync(string id, PartyKey party, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (id == "subscriptions")
        {
            if (!_configured || party.Company.ProductLine != ProductLine || directory is not IPartySubscriptionTemplateSource subscriptions)
                throw new InvalidOperationException("Plugin context is not available.");
            return PartyBusinessViews.CreateSubscriptionTemplatesAsync(subscriptions, party, cancellationToken);
        }
        if (id == "open-items")
        {
            if (!_configured || party.Company.ProductLine != ProductLine || party.Kind != PartyKind.Customer
                || directory is not IPartyOpenItemSource openItems)
                throw new InvalidOperationException("Plugin context is not available.");
            return PartyBusinessViews.CreateOpenItemsAsync(openItems, party, DateOnly.FromDateTime(DateTime.Today), cancellationToken);
        }
        if (id == "payment-behavior")
        {
            if (!_configured || party.Company.ProductLine != ProductLine || party.Kind != PartyKind.Customer
                || directory is not IPartyPaymentBehaviorSource payments)
                throw new InvalidOperationException("Plugin context is not available.");
            return PartyBusinessViews.CreatePaymentBehaviorAsync(payments, party, DateOnly.FromDateTime(DateTime.Today), cancellationToken);
        }
        if (id == "revenue-trend")
        {
            if (!_configured || party.Company.ProductLine != ProductLine || party.Kind != PartyKind.Customer
                || directory is not IPartyRevenueTrendSource revenueTrend)
                throw new InvalidOperationException("Plugin context is not available.");
            return PartyBusinessViews.CreateRevenueTrendAsync(revenueTrend, party, DateOnly.FromDateTime(DateTime.Today), cancellationToken);
        }
        if (id is "master-data" or "documents")
        {
            if (!_configured || party.Company.ProductLine != ProductLine)
                throw new InvalidOperationException("Plugin context is not available.");
            return id == "master-data"
                ? CreateEditableRecordAsync(party, cancellationToken)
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
        if (id == "orders") return PartyBusinessViews.CreateOrdersAsync(source, party, today, cancellationToken, months, newestFirst);
        var revenue = party.Kind == PartyKind.Customer ? directory as IPartyArticleRevenueSource : null;
        return PartyBusinessViews.CreateTopArticlesAsync(source, revenue, party, today, cancellationToken, months, newestFirst);
    }

    private async Task<IPluginViewLease> CreateEditableRecordAsync(PartyKey selected, CancellationToken token)
    {
        var records = await ((IPartyRecordDirectory)directory).GetRelatedPartiesAsync(selected, token);
        var owner = records.SingleOrDefault(record => record.Key.OwnerExternalId is null);
        var sections = new List<PartyRecordSection>();
        if (owner is not null && directory is ReloadingProBusinessDirectory editable)
        {
            var revision = editable.ConnectionRevision;
            try
            {
                var contacts = await editable.ReadContactFieldsAsync(owner.Key, token);
                foreach (var contact in records.Where(record => record.Key.OwnerExternalId == owner.Key.ExternalId))
                {
                    if (!int.TryParse(contact.Key.ExternalId, out var id) || !contacts.TryGetValue(id, out var baseline)) continue;
                    sections.Add(new(contact.DisplayName, ProBusinessDirectory.DescribeContactFields(baseline), async (draft, ct) =>
                    {
                        var changes = draft.ToArray();
                        await editable.SaveContactFieldsAsync(owner.Key, id, baseline, changes, revision, ct);
                        baseline = changes;
                    }, contact.Key.ExternalId));
                }
            }
            catch (Exception error) when (error is ProAdapterException or System.Text.Json.JsonException or InvalidOperationException)
            {
                sections.Add(new("Kontaktpersonen", [new("Bearbeitung", "Lexware konnte die Kontaktfelder nicht bereitstellen.", false)]));
            }
            sections.Add(await ReadTagsSectionAsync(editable, owner.Key, revision, token));
            sections.Add(await ReadFinancialSectionAsync(editable, owner.Key, revision, "Zahlungsdaten",
                (source, ct) => source.ReadBankSectionAsync(owner.Key, ct),
                (source, baseline, draft, ct) => source.SaveBankSectionAsync(owner.Key, baseline, draft, ct), token));
            if (owner.Key.Kind == PartyKind.Customer)
                sections.Add(await ReadFinancialSectionAsync(editable, owner.Key, revision, "Kundenpreisliste",
                    (source, ct) => source.ReadCustomerPricesAsync(owner.Key, ct),
                    (source, baseline, draft, ct) => source.SaveCustomerPricesAsync(owner.Key, baseline, draft, ct), token));
            sections.Add(await ReadFinancialSectionAsync(editable, owner.Key, revision, "Rechnungsstellung",
                (source, ct) => source.ReadInvoiceSectionAsync(owner.Key, ct),
                (source, baseline, draft, ct) => source.SaveInvoiceSectionAsync(owner.Key, baseline, draft, ct), token));
            sections.Add(await ReadFinancialSectionAsync(editable, owner.Key, revision, "Zahlungskonditionen",
                (source, ct) => source.ReadPaymentTermsSectionAsync(owner.Key, ct),
                (source, baseline, draft, ct) => source.SavePaymentTermsSectionAsync(owner.Key, baseline, draft, ct), token));
            sections.Add(await ReadCustomFieldsSectionAsync(editable, owner.Key, revision, token));
        }
        token.ThrowIfCancellationRequested();
        return PartyBusinessViews.CreatePartyRecord(selected, records, sections);
    }

    private static async Task<PartyRecordSection> ReadFinancialSectionAsync(ReloadingProBusinessDirectory directory,
        PartyKey owner, long revision, string caption, Func<ProBusinessDirectory, CancellationToken, Task<PartyRecordField[]>> read,
        Func<ProBusinessDirectory, PartyRecordField[], string[], CancellationToken, Task<PartyRecordField[]>> save, CancellationToken token)
    {
        try
        {
            var baseline = await directory.ReadRecordSectionAsync(read, token);
            if (baseline.Length == 0) return new(caption, [new("Verfügbarkeit", "Keine Daten vorhanden.", false)]) { IsAdditional = true };
            return new PartyRecordSection(caption, baseline, async (draft, ct) =>
            {
                var saved = await directory.WriteRecordSectionAsync(owner, revision,
                    (source, updateToken) => save(source, baseline, draft.ToArray(), updateToken), ct);
                baseline = saved;
            }) { SavedFields = () => baseline, IsAdditional = true };
        }
        catch (Exception error) when (error is ProAdapterException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return new(caption, [new("Verfügbarkeit", "Lexware konnte diese Daten nicht bereitstellen.", false)]) { IsAdditional = true };
        }
    }

    private static async Task<PartyRecordSection> ReadCustomFieldsSectionAsync(ReloadingProBusinessDirectory directory,
        PartyKey owner, long revision, CancellationToken token)
    {
        try
        {
            var baseline = await directory.ReadRecordCustomFieldsAsync(owner, token);
            if (baseline.Length == 0) return new("Freifelder", [new("Verfügbarkeit", "Keine Freifelder vorhanden.", false)]) { IsAdditional = true };
            var fields = baseline.Select(field => new PartyRecordField(field.Caption, field.Value, field.CanWrite)).ToArray();
            return new("Freifelder", fields, async (draft, ct) =>
            {
                baseline = await directory.SaveRecordCustomFieldsAsync(owner, baseline, draft.ToArray(), revision, ct);
            }) { IsAdditional = true };
        }
        catch (Exception error) when (error is ProAdapterException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return new("Freifelder", [new("Verfügbarkeit", "Lexware konnte die Freifelder nicht bereitstellen.", false)]) { IsAdditional = true };
        }
    }

    private static async Task<PartyRecordSection> ReadTagsSectionAsync(ReloadingProBusinessDirectory directory, PartyKey owner,
        long revision, CancellationToken token)
    {
        try
        {
            var (tags, baseline) = await directory.ReadRecordTagsAsync(owner, token);
            var colors = await directory.ReadRecordTagColorsAsync(owner, token);
            var palette = colors.Where(color => color.Id > 0 && !string.IsNullOrWhiteSpace(color.Color))
                .DistinctBy(color => color.Id).Select(color => new PartyRecordTagColor(color.Id, color.Color!)).ToArray();
            return new("Tags", [])
            {
                Tags = new(tags.Select(ToRecordTag).ToArray(), baseline, palette, async (desired, ct) =>
                {
                    var changes = desired.ToHashSet();
                    await directory.SaveRecordTagsAsync(owner, baseline, changes, revision, ct);
                    baseline = changes;
                }, async (name, colorId, ct) => ToRecordTag(await directory.WriteRecordSectionAsync(owner, revision,
                    (source, cancellation) => source.CreateRecordTagAsync(owner, name, colorId, cancellation), ct)))
            };
        }
        catch (Exception error) when (error is ProAdapterException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return new("Tags", [new("Verfügbarkeit", "Der Tag-Katalog ist in dieser Lexware-Verbindung nicht verfügbar.", false)]);
        }
    }

    private static PartyRecordTag ToRecordTag(Quantarix.Lexware.APIService.Models.Tag tag) =>
        new(tag.Id, tag.Name ?? $"Tag {tag.Id}", tag.TagColor?.Color);

    public IPluginSettingsView CreateConnectionSettings(IPluginConnectionEditContext context)
    {
        if (!_configured) throw new InvalidOperationException("Plugin is not configured.");
        var page = new LexwareSettingsPage { Directories = directories };
        try { page.Reload(context, directory, () => IsConnectionConfigured); return new SettingsView(page, directory, () => IsConnectionConfigured); }
        catch { page.Dispose(); throw; }
    }

    public string ConnectionSettingsTitle => "Lexware";

    private sealed class SettingsView(LexwareSettingsPage page, IBusinessDirectory directory, Func<bool> connectionReady) : IPluginSettingsView
    {
        public System.Windows.Forms.Control View => page;
        public bool HasUnsavedChanges => page.HasChanges;
        public bool SupportsCompanyValidation => true;
        public Task<Company?> ResolveCompanyAsync(CompanyKey company, CancellationToken token = default) => page.ResolveCompanyAsync(company, token);
        public void Reload(IPluginConnectionEditContext context) => page.Reload(context, directory, connectionReady);
        public void ApplyChanges(IPluginConnectionEditContext context) => page.ApplyChanges(context);
        public Task LoadAsync(CancellationToken cancellationToken = default) => page.LoadAsync(cancellationToken);
        public Task ValidateAsync(CancellationToken cancellationToken = default) => page.ValidateAsync(cancellationToken);
        public Task StopAsync(CancellationToken cancellationToken = default) => page.StopAsync(cancellationToken);
        public void Dispose() => page.Dispose();
    }

    public void Execute() => throw new NotSupportedException("Fachoperationen werden über den Datenadapter ausgeführt.");
    public void Shutdown() { _configured = false; _initialized = false; }
}
