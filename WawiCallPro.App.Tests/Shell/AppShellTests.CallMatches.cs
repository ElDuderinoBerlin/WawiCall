using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Grid;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Interfaces.Telephony;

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
            var lookup = form.OwnedForms.OfType<FrmCallerLookup>().Single(window => window.CallId == call.Id);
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
