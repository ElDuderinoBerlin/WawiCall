using System.Collections.Immutable;
using DevExpress.XtraBars.Docking2010;
using DevExpress.XtraBars.Navigation;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Grid;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Directory;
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

    [TestMethod]
    public Task SwitchingBusinessAreasKeepsOrderFilterAndFocusedOrder() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var customer = decision.Groups[0].Candidates.Single(candidate => candidate.Party.Kind == PartyKind.Customer).Party;
        var today = new DateOnly(2026, 12, 3);
        var source = new AcceptanceOrders(customer, today);
        plugin.ViewDescriptors = PartyBusinessViews.Descriptors;
        plugin.CreateAsync = (id, party, token) => id == "orders"
            ? PartyBusinessViews.CreateOrdersAsync(source, party, today, token)
            : PartyBusinessViews.CreateTopArticlesAsync(source, party, today, token);

        using var host = new FrmCallerLookup();
        host.PrepareForBackgroundRun();
        using var page = new CallDetailsPage { Dock = DockStyle.Fill };
        page.Bind(workspace, await CreateWorkspaceCallAsync(services));
        host.Controls.Add(page);
        page.BringToFront();
        host.Show();
        await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, customer), default);
        await page.PendingLoads;

        var frame = Field<NavigationFrame>(page, "businessFrame");
        SelectCallBusinessArea(page, "orders");
        await page.PendingLoads;
        var orders = (PartyOrderPage)frame.SelectedPage.Controls[0];
        var master = Field<GridView>(orders, "masterView");
        var detail = Field<GridView>(orders, "detailView");
        master.ActiveFilterString = "[Number] In ('A-101', 'A-102')";
        var filter = master.ActiveFilterString;
        master.FocusedRowHandle = master.LocateByValue("Number", "A-102");
        Assert.AreEqual(2, master.DataRowCount);
        Assert.AreEqual("A-102", master.GetFocusedRowCellValue("Number"));
        Assert.AreEqual("ART-102", detail.GetRowCellValue(0, "ArticleNumber"));

        SelectCallBusinessArea(page, "top-items");
        await page.PendingLoads;
        Assert.AreEqual("top-items", frame.SelectedPage.Name);
        SelectCallBusinessArea(page, "master-data");
        SelectCallBusinessArea(page, "orders");
        await page.PendingLoads;
        Assert.AreSame(orders, frame.SelectedPage.Controls[0]);
        Assert.AreEqual(filter, master.ActiveFilterString);
        Assert.AreEqual(2, master.DataRowCount);
        Assert.AreEqual("A-102", master.GetFocusedRowCellValue("Number"));
        Assert.AreEqual("ART-102", detail.GetRowCellValue(0, "ArticleNumber"));
        Assert.AreEqual(2, source.ReadCount);
        await page.StopAsync();
    });

    private sealed class AcceptanceOrders(PartyKey expected, DateOnly today) : IPartyOrderSource
    {
        public int ReadCount { get; private set; }

        public Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.AreEqual(expected, party);
            ReadCount++;
            return Task.FromResult<ImmutableArray<PartyOrder>>([
                new(101, "A-101", today, [new("1", 101, "ART-101", "Artikel 101", "Stück", 1)]),
                new(102, "A-102", today, [new("1", 102, "ART-102", "Artikel 102", "Stück", 2)]),
                new(103, "B-103", today, [new("1", 103, "ART-103", "Artikel 103", "Stück", 3)])
            ]);
        }
    }
}
