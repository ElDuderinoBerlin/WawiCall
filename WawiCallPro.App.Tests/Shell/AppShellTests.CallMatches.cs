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
