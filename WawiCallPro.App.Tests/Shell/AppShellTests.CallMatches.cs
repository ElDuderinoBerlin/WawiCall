using System.Collections.Immutable;
using DevExpress.XtraEditors;
using DevExpress.XtraBars.Docking2010.Views;
using DevExpress.XtraBars.Navigation;
using DevExpress.XtraGrid.Views.Grid;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Diagnostics;
using WawiCallPro.App.Views;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Persistence;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task SameNumberInTwoCompaniesLeavesCallOpenForAnswer()
    {
        var phone = new CommandTelephony();
        return WithWorkspace(async (workspace, services, _) =>
        {
            await SeedCallerCachesAsync(workspace, services);
            var companies = await workspace.Directory.GetCompaniesAsync();
            foreach (var company in companies)
                await ReplaceMatchCacheAsync(services, company.Key, [MatchCustomer(company.Key)]);

            using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
            form.PrepareForBackgroundRun();
            form.Show();
            var call = (await CreateWorkspaceCallAsync(services)) with { Revision = 1, State = CallState.Ringing };
            phone.Current = call;
            await form.ObserveCallAsync(call);
            var lookup = form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == call.Id);
            var page = lookup.Page;
            var decision = page.Decision!;
            Assert.AreEqual(CallerMatchDecisionKind.Ambiguous, decision.Kind);
            Assert.IsNull(decision.Selection);
            CollectionAssert.AreEquivalent(companies.Select(company => company.Key).ToArray(),
                decision.Groups.Select(group => group.Candidates.Single().Party.Company).ToArray());

            var grid = Field<GridView>(page, "view");
            var details = Field<LabelControl>(page, "detailsLabel");
            Assert.AreEqual(2, grid.DataRowCount);
            Assert.AreEqual(1, grid.GroupCount);
            var displayed = new List<string>();
            for (var row = 0; row < grid.DataRowCount; row++)
            {
                grid.FocusedRowHandle = row;
                displayed.Add(details.Text.Split(" · ", StringSplitOptions.None)[0]);
            }
            CollectionAssert.AreEquivalent(companies.Select(company => "Mandant: " + company.DisplayName).ToArray(), displayed.ToArray());

            var controls = Field<CallControlPanel>(lookup, "callControls");
            var answer = Field<SimpleButton>(controls, "answerButton");
            Assert.IsTrue(answer.Enabled);
            answer.PerformClick();
            await WaitForDialStateAsync(() => phone.Commands.Any(command => command.Command == "Answer"));
            Assert.AreEqual(("Answer", call.Id), phone.Commands.Single());
            Assert.IsNull(page.Decision!.Selection);
            var history = (await workspace.History.GetCallAsync(call.Id))!;
            Assert.IsFalse(history.Parties.Any(party => party.IsSelected));

            phone.Current = call with { Revision = 2, State = CallState.Ended };
            await form.ObserveCallAsync(phone.Current);
            await form.PrepareToCloseAsync();
        }, phone);
    }

    [TestMethod]
    public Task CallerLookupKeepsBothSourceFieldsAndSeparatesSameNamedContacts() => WithWorkspace(async (workspace, services, _) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var companies = await workspace.Directory.GetCompaniesAsync();
        var company = companies[0].Key;
        var baseCustomer = MatchCustomer(company);
        var customer = baseCustomer with
        {
            Phones = [baseCustomer.Phones[0], baseCustomer.Phones[0] with { Source = new("fixture", "01", "phone2") }]
        };
        var ownerA = customer with { Key = new(company, PartyKind.Customer, "02"), DisplayName = "Besitzer Nord", Number = "200", Phones = [] };
        var ownerB = ownerA with { Key = new(company, PartyKind.Customer, "03"), DisplayName = "Besitzer Süd", Number = "300" };
        var contactA = baseCustomer with { Key = new(company, PartyKind.CustomerContact, "05", "02"), DisplayName = "Alex Test", Number = null };
        var contactB = contactA with { Key = new(company, PartyKind.CustomerContact, "05", "03") };
        await ReplaceMatchCacheAsync(services, company, [customer, ownerA, ownerB, contactA, contactB]);
        await ReplaceMatchCacheAsync(services, companies[1].Key, []);

        using var lookup = new FrmCallerLookup(workspace, services.GetRequiredService<AppUiState>());
        lookup.PrepareForBackgroundRun();
        lookup.Show();
        var page = lookup.Page;
        Field<TextEdit>(page, "numberEdit").Text = "+49301234567";
        await page.SearchAsync();
        var group = page.Decision!.Groups.Single(group => group.Company.Company == company);
        Assert.HasCount(3, group.Candidates);
        var match = group.Candidates.Single(candidate => candidate.Party == customer.Key);
        CollectionAssert.AreEquivalent(new[] { "phone", "phone2" }, match.Evidence.Select(evidence => evidence.Match.Source!.FieldName).ToArray());
        CollectionAssert.AreEquivalent(new[] { contactA.Key, contactB.Key },
            group.Candidates.Where(candidate => candidate.DisplayName == "Alex Test").Select(candidate => candidate.Party).ToArray());

        var grid = Field<GridView>(page, "view");
        Assert.AreEqual(3, grid.DataRowCount);
        var customerRow = grid.LocateByValue("Name", customer.DisplayName);
        Assert.IsGreaterThanOrEqualTo(0, customerRow);
        grid.FocusedRowHandle = customerRow;
        var details = Field<LabelControl>(page, "detailsLabel").Text;
        Assert.IsTrue(details.Split('\n').Any(line => line.EndsWith("Quelle: phone", StringComparison.Ordinal)));
        Assert.Contains("Quelle: phone2", details);
        var owners = Enumerable.Range(0, grid.DataRowCount).Where(row => Equals(grid.GetRowCellValue(row, "Name"), "Alex Test"))
            .Select(row => grid.GetRowCellValue(row, "Organisation")).ToArray();
        CollectionAssert.AreEquivalent(new[] { "Besitzer Nord (200)", "Besitzer Süd (300)" }, owners);
        await lookup.StopAsync();
    });

    [TestMethod]
    [DataRow(PhoneNumberMatchKind.StemPrefix, "Stammnummer")]
    [DataRow(PhoneNumberMatchKind.ConfirmedBlock, "Bestätigter Block")]
    public Task CallerLookupRequiresExplicitChoiceBetweenExactAndPositivePattern(PhoneNumberMatchKind kind, string label) =>
        WithWorkspace(async (workspace, services, _) =>
        {
            await SeedCallerCachesAsync(workspace, services);
            var companies = await workspace.Directory.GetCompaniesAsync();
            var exact = MatchCustomer(companies[0].Key) with { DisplayName = "Exakter Treffer" };
            var pattern = MatchCustomer(companies[1].Key) with { DisplayName = "Positiver Nummernbereich" };
            var phone = pattern.Phones.Single() with { OriginalValue = "+49301234000", E164 = "+49301234000" };
            await ReplaceMatchCacheAsync(services, exact.Key.Company, [exact]);
            await ReplaceMatchCacheAsync(services, pattern.Key.Company,
                [pattern with { Phones = kind == PhoneNumberMatchKind.StemPrefix ? [phone] : [] }]);
            if (kind == PhoneNumberMatchKind.StemPrefix)
                await workspace.PhoneMatching.SaveProfileAsync(new(pattern.Key.Company, true, 4), null);
            else
                await services.GetRequiredService<IPhoneMatchingRepository>().WriteRuleAsync(new(new PhoneNumberBlockRule
                {
                    Id = Guid.NewGuid(), Organisation = pattern.Key, Kind = PhoneNumberBlockKind.Confirmed,
                    CountryCallingCode = 49, DestinationCode = "30", Stem = "1234", MinimumSuffixDigits = 3,
                    MaximumSuffixDigits = 3, Evidence = "Isolierter Block für die Anrufprüfung"
                }, null, DateTimeOffset.UtcNow));

            using var lookup = new FrmCallerLookup(workspace, services.GetRequiredService<AppUiState>());
            lookup.PrepareForBackgroundRun();
            lookup.Show();
            Field<TextEdit>(lookup.Page, "numberEdit").Text = "+49301234567";
            await lookup.Page.SearchAsync();
            var decision = lookup.Page.Decision!;
            var candidates = decision.Groups.SelectMany(group => group.Candidates).ToArray();
            Assert.AreEqual(CallerMatchDecisionKind.Ambiguous, decision.Kind);
            Assert.IsNull(decision.Selection);
            Assert.HasCount(2, candidates);
            Assert.IsTrue(candidates.All(candidate => candidate.IsPositive));
            Assert.AreEqual(kind, candidates.Single(candidate => candidate.Party == pattern.Key).Evidence.Single().Match.Kind);

            var view = Field<GridView>(lookup.Page, "view");
            var exactRow = view.LocateByValue("Name", exact.DisplayName);
            var patternRow = view.LocateByValue("Name", pattern.DisplayName);
            Assert.AreEqual("Vollnummer", view.GetRowCellValue(exactRow, "Trefferart"));
            Assert.AreEqual(label, view.GetRowCellValue(patternRow, "Trefferart"));
            view.FocusedRowHandle = patternRow;
            Field<SimpleButton>(lookup.Page, "chooseButton").PerformClick();
            Assert.AreEqual(pattern.Key, lookup.Page.Decision!.Selection!.Party);
            Assert.AreEqual(CallerMatchSelectionKind.Manual, lookup.Page.Decision!.Selection!.Kind);
            await lookup.StopAsync();
        });

    [TestMethod]
    [DataRow(false, PhoneSearchCompanyState.CacheMissing)]
    [DataRow(true, PhoneSearchCompanyState.CacheStale)]
    public Task CallerLookupKeepsAnExplicitChoiceProvisionalWithIncompleteCache(bool seedOldCache,
        PhoneSearchCompanyState expectedState) => WithWorkspace(async (workspace, services, _) =>
    {
        await workspace.Database.CreateAndMigrateAsync();
        var companies = await workspace.Directory.GetCompaniesAsync();
        var selections = companies.Select(company => new CompanySettings
            { Company = company.Key, DisplayName = company.DisplayName, IncludeInPhoneCache = true }).ToImmutableArray();
        var options = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(options.Options with { Companies = selections }, options);
        foreach (var company in companies)
            await services.GetRequiredService<ICompanyRepository>().WriteAsync(new(company, null, DateTimeOffset.UtcNow));
        var metadata = services.GetRequiredService<IPhoneCacheMetadata>();
        var cache = services.GetRequiredService<IPartyCacheRepository>();
        var customer = MatchCustomer(companies[0].Key);
        await cache.ReplaceAsync(new(customer.Key.Company, 0, [customer], DateTimeOffset.UtcNow,
            metadata.ParserVersion, metadata.GetContextVersion(selections[0])));
        if (seedOldCache)
            await cache.ReplaceAsync(new(companies[1].Key, 0, [], DateTimeOffset.UtcNow.AddDays(-7),
                metadata.ParserVersion, metadata.GetContextVersion(selections[1])));

        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.Show();
        var call = await CreateWorkspaceCallAsync(services);
        await form.ObserveCallAsync(call);
        var lookup = form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == call.Id);
        var page = lookup.Page;
        var decision = page.Decision!;
        Assert.AreEqual(CallerMatchDecisionKind.Incomplete, decision.Kind);
        Assert.IsNull(decision.Selection);
        Assert.AreEqual(expectedState, decision.Groups.Single(group => group.Company.Company == companies[1].Key).Company.State);
        Assert.AreEqual("Suchstand unvollständig", page.CompactStatusText);

        lookup.Show();
        Field<GridView>(page, "view").FocusedRowHandle = 0;
        Field<SimpleButton>(page, "chooseButton").PerformClick();
        await WaitForOperationAsync(page);
        Assert.AreEqual(customer.Key, page.Decision!.Selection!.Party);
        Assert.IsTrue(page.Decision.Selection.IsProvisional);
        Assert.AreEqual("Vorläufig zugeordnet", page.CompactStatusText);
        var history = (await workspace.History.GetCallAsync(call.Id))!;
        Assert.AreEqual(customer.Key, history.Parties.Single(party => party.IsSelected).Party);
        Assert.AreEqual("manual", history.Lookup!.SelectionReason);
        Assert.IsFalse(history.Lookup.IsComplete);
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task StoredCallChoiceAndOpenedViewSurviveCacheChangesAndReopenedLookup() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var companies = await workspace.Directory.GetCompaniesAsync();
        await workspace.Companies.SelectAsync(companies[0]);
        var first = MatchCustomer(companies[0].Key);
        var owner = MatchCustomer(companies[1].Key) with { DisplayName = "Gewählter Betrieb", Phones = [] };
        var contact = first with
        {
            Key = new(owner.Key.Company, PartyKind.CustomerContact, "07", owner.Key.ExternalId),
            DisplayName = "Gewählter Kontakt",
            Number = null
        };
        await ReplaceMatchCacheAsync(services, first.Key.Company, [first]);
        await ReplaceMatchCacheAsync(services, owner.Key.Company, [owner, contact]);
        var source = (TestDirectory)workspace.Directory;
        var loadedKeys = new List<PartyKey>();
        source.ReadParty = (key, _) =>
        {
            loadedKeys.Add(key);
            return Task.FromResult<Party?>(key == owner.Key ? owner : key == contact.Key ? contact : null);
        };
        source.Read = query => Task.FromResult(new PartyPage(query.Company,
            new(query.Company == first.Key.Company ? [first] : [owner, contact], false)));

        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.Show();
        var call = await CreateWorkspaceCallAsync(services);
        await form.ObserveCallAsync(call);
        var lookup = form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == call.Id);
        lookup.Show();
        var page = Field<Dictionary<Guid, (BaseDocument Document, CallDetailsPage Page)>>(form, "_callPages")[call.Id].Page;
        form.Navigate("history");
        Assert.IsInstanceOfType<HistoryPage>(form.GetActiveDocumentView());
        var grid = Field<GridView>(lookup.Page, "view");
        grid.FocusedRowHandle = grid.LocateByValue("Name", contact.DisplayName);
        Field<SimpleButton>(lookup.Page, "chooseButton").PerformClick();
        await WaitForOperationAsync(lookup.Page);
        await page.PendingLoads;
        Assert.AreEqual(contact.Key, page.Context!.Party);
        Assert.AreSame(page, form.GetActiveDocumentView());
        Assert.AreEqual("masterTab", Field<NavigationFrame>(page, "tabs").SelectedPage.Name);
        Assert.IsFalse(Field<LookUpEdit>(page, "choiceEdit").Visible);
        CollectionAssert.AreEquivalent(new[] { owner.Key, contact.Key }, loadedKeys.ToArray());
        SelectCallBusinessArea(page, "orders");
        await page.PendingLoads;
        CollectionAssert.AreEqual(new[] { owner.Key, owner.Key }, plugin.CreatedParties.ToArray());
        var frame = Field<NavigationFrame>(page, "tabs");
        var opened = frame.SelectedPage;
        var committed = (await workspace.History.GetCallAsync(call.Id))!;
        Assert.AreEqual("manual", committed.Lookup!.SelectionReason);

        var cache = services.GetRequiredService<IPartyCacheRepository>();
        var before = (await cache.GetStateAsync(owner.Key.Company)).Revision;
        contact = contact with { DisplayName = "Kontakt nach Aktualisierung" };
        var refresh = await workspace.PhoneCache.RefreshAsync();
        Assert.HasCount(2, refresh.Companies);
        Assert.IsTrue(refresh.Companies.All(result => result.State == PhoneCacheRefreshState.Updated));
        Assert.IsGreaterThan(before, (await cache.GetStateAsync(owner.Key.Company)).Revision);
        await lookup.Page.SearchAsync();
        Assert.AreEqual(contact.Key, lookup.Page.Decision!.Selection!.Party);
        Assert.AreSame(opened, frame.SelectedPage);

        contact = contact with { Phones = [contact.Phones[0] with { OriginalValue = "+49307654321", E164 = "+49307654321" }] };
        refresh = await workspace.PhoneCache.RefreshAsync();
        Assert.IsTrue(refresh.Companies.All(result => result.State == PhoneCacheRefreshState.Updated));
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await lookup.Page.SearchAsync();
            Assert.AreEqual(CallerMatchDecisionKind.SelectionUnavailable, lookup.Page.Decision!.Kind);
            Assert.IsNull(lookup.Page.Decision.Selection);
            Assert.AreEqual(first.Key, lookup.Page.Decision.Groups.SelectMany(group => group.Candidates).Single().Party);
        }

        lookup.Close();
        await WaitForDialStateAsync(() => lookup.IsDisposed);
        var openLookup = typeof(MainForm).GetMethod("OpenCallLookupAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await (Task)openLookup.Invoke(form, [page, false])!;
        var reopened = form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == call.Id);
        Assert.AreEqual(CallerMatchDecisionKind.SelectionUnavailable, reopened.Page.Decision!.Kind);
        Assert.Contains("bleibt erhalten", reopened.Page.StatusText);
        Assert.Contains("Auswahl bleibt erhalten", Field<DevExpress.XtraBars.BarStaticItem>(reopened, "statusText").Caption);
        reopened.ClientSize = new Size(720, 600);
        reopened.PerformLayout();
        Application.DoEvents();
        var renderDirectory = Path.Combine(RenderOutput(), "call-matches");
        Directory.CreateDirectory(renderDirectory);
        using (var image = UiAudit.Capture(reopened))
            image.Save(Path.Combine(renderDirectory, "manual-choice-after-cache-refresh.png"), System.Drawing.Imaging.ImageFormat.Png);
        Assert.AreEqual(contact.Key, page.Context!.Party);
        Assert.AreSame(opened, frame.SelectedPage);
        CollectionAssert.AreEqual(new[] { owner.Key, owner.Key }, plugin.CreatedParties.ToArray());
        Assert.AreEqual(first.Key.Company, workspace.Companies.Current.Company!.Key);
        var after = (await workspace.History.GetCallAsync(call.Id))!;
        Assert.AreEqual(contact.Key, after.Parties.Single(party => party.IsSelected).Party);
        Assert.AreEqual(owner.Key.Company, after.Call.Company);
        Assert.AreEqual("manual", after.Lookup!.SelectionReason);
        Assert.AreEqual(committed.Parties.Single(party => party.IsSelected).Match, after.Parties.Single(party => party.IsSelected).Match);
        await form.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task CallerDialogDoubleClickAfterHangupOpensTheSelectedCustomerInMainForm() => WithWorkspace(async (workspace, services, _) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.Show();
        form.Navigate("history");
        var history = form.GetActiveDocumentView();
        var tabs = Field<DevExpress.XtraBars.Docking2010.Views.Tabbed.TabbedView>(form, "tabbedView");
        var call = await CreateWorkspaceCallAsync(services);
        await form.ObserveCallAsync(call);
        Assert.AreSame(history, form.GetActiveDocumentView());
        Assert.HasCount(2, tabs.Documents);
        var lookup = form.PhoneWindows<FrmCallerLookup>().Single(window => window.CallId == call.Id);
        lookup.Show();
        var endedAt = call.StateChangedAtUtc.AddSeconds(1);
        await form.ObserveCallAsync(call with { Revision = 1, State = CallState.Ended, StateChangedAtUtc = endedAt,
            EndedAtUtc = endedAt, EndReason = CallEndReason.Missed });
        Assert.HasCount(2, tabs.Documents);
        Assert.IsTrue(form.MoveToTray());
        var match = lookup.Page.Decision!.Groups.SelectMany(group => group.Candidates)
            .First(candidate => candidate.Party.Kind == PartyKind.Customer);
        var grid = Field<GridView>(lookup.Page, "view");
        var row = grid.LocateByValue("Name", match.DisplayName);
        Assert.IsTrue(grid.IsDataRow(row));
        var mouse = new DevExpress.Utils.DXMouseEventArgs(MouseButtons.Left, 2, 0, 0, 0);
        typeof(CallerLookupPage).GetMethod("View_RowClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(lookup.Page, [grid, new RowClickEventArgs(mouse, row)]);
        await WaitForOperationAsync(lookup.Page);
        await WaitForDialStateAsync(() => form.GetActiveDocumentView() is CallDetailsPage { Context.Party: { } key } && key == match.Party);
        var details = (CallDetailsPage)form.GetActiveDocumentView()!;
        Assert.HasCount(3, tabs.Documents);
        Assert.AreEqual("masterTab", Field<NavigationFrame>(details, "tabs").SelectedPage.Name);
        Assert.IsFalse(Field<LookUpEdit>(details, "choiceEdit").Visible);
        Assert.IsFalse(form.Visible);
        Assert.IsTrue(lookup.Visible);
        await form.PrepareToCloseAsync();
    });

    private static Party MatchCustomer(CompanyKey company) => new()
    {
        Key = new(company, PartyKind.Customer, "01"),
        DisplayName = "Gleicher Firmenname",
        Number = "100",
        Phones = [new("+49301234567", PhoneKind.Telephone, new("fixture", "01", "phone"), "+49301234567")]
    };

    private static async Task ReplaceMatchCacheAsync(IServiceProvider services, CompanyKey company,
        System.Collections.Immutable.ImmutableArray<Party> parties, DateTimeOffset? refreshed = null)
    {
        var cache = services.GetRequiredService<IPartyCacheRepository>();
        var state = await cache.GetStateAsync(company);
        await cache.ReplaceAsync(new(company, state.Revision, parties, refreshed ?? DateTimeOffset.UtcNow, state.ParserVersion, state.ContextVersion));
    }
}
