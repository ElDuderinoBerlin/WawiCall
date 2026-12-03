using DevExpress.XtraBars.Docking2010;
using DevExpress.XtraBars.Navigation;
using DevExpress.XtraEditors;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    [DataRow(PartyKind.Customer, true)]
    [DataRow(PartyKind.Supplier, true)]
    [DataRow(PartyKind.SupplierContact, true)]
    [DataRow(PartyKind.Customer, false)]
    [DataRow(null, true)]
    public Task CallBusinessNavigationShowsOnlyApplicableAreas(PartyKind? role, bool optionalAreas) =>
        WithWorkspace(async (workspace, services, plugin) =>
        {
            await SeedCallerCachesAsync(workspace, services);
            plugin.ViewDescriptors = optionalAreas ? PartyBusinessViews.Descriptors : [new("master-data", "Stammdaten")];
            var decision = await BuildWorkspaceDecisionAsync(workspace);
            using var host = new FrmCallerLookup();
            host.PrepareForBackgroundRun();
            using var page = new CallDetailsPage { Dock = DockStyle.Fill };
            page.Bind(workspace, await CreateWorkspaceCallAsync(services));
            host.Controls.Add(page);
            page.BringToFront();
            host.Show();

            var sections = Field<CallBusinessButtonPanel>(page, "businessButtons");
            if (role is null)
            {
                await page.AcceptAsync(decision, default);
                Assert.IsFalse(sections.Visible);
                Assert.IsNull(page.Context);
                Assert.Contains("Zuordnung offen", Field<LabelControl>(page, "selectionLabel").Text);
                Assert.IsTrue(Field<SimpleButton>(page, "chooseButton").Enabled);
            }
            else
            {
                var match = decision.Groups[1].Candidates.Single(candidate => candidate.Party.Kind == role);
                await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, match.Party), default);
                await page.PendingLoads;
                var buttons = sections.Buttons.OfType<WindowsUIButton>().ToArray();
                var expected = !optionalAreas ? new[] { "master-data" }
                    : role == PartyKind.Customer ? new[] { "master-data", "orders", "top-items", "projects" }
                    : new[] { "master-data", "orders", "purchases", "top-items", "projects" };
                CollectionAssert.AreEqual(expected, buttons.Select(button => (string)button.Tag).ToArray());
                Assert.IsTrue(sections.Visible);
                Assert.AreEqual("master-data", Field<NavigationFrame>(page, "businessFrame").SelectedPage.Name);
                Assert.AreEqual("master-data", buttons.Single(button => button.Checked).Tag);
                if (optionalAreas)
                    Assert.AreEqual(role == PartyKind.Customer ? "Aufträge" : "Bestellungen", buttons[1].Caption);
                if (role == PartyKind.SupplierContact)
                    Assert.Contains(match.DisplayName, Field<LabelControl>(page, "selectionLabel").Text);
            }
            Assert.AreEqual(0, plugin.Created);
            await page.StopAsync();
        });
}
