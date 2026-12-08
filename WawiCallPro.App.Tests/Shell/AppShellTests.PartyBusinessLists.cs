using DevExpress.LookAndFeel;
using DevExpress.XtraBars.Navigation;
using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task TopArticlesVisibilityPersistsAndKeepsTheLoadedView() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var party = decision.Groups[0].Candidates.First(candidate => candidate.Party.Kind == PartyKind.Customer).Party;
        var loads = 0;
        plugin.ViewDescriptors = [new("top-items", "Top-Artikel")];
        plugin.CreateAsync = (id, owner, _) =>
        {
            if (id == "top-items") loads++;
            return Task.FromResult(plugin.CreateView(id, owner));
        };

        using var host = new XtraForm { ClientSize = new Size(720, 550), Opacity = 0, ShowInTaskbar = false };
        host.Show();
        using var page = await OpenRecordAsync();
        var tabs = Field<NavigationFrame>(page, "tabs");
        var articles = TopArticles(page);
        Assert.IsTrue(articles.PageVisible);
        page.ChooseCallView(articles);
        await page.PendingLoads;
        Assert.AreEqual(1, loads);
        var loadedView = articles.Controls.Cast<Control>().Single();

        using var settings = new FrmSettings(workspace);
        settings.PrepareForBackgroundRun();
        await settings.PrepareAsync();
        var settingsPage = Field<SettingsPage>(settings, "settingsPage");
        var enabled = Field<CheckEdit>(settingsPage, "topArticlesEdit");
        Assert.IsTrue(enabled.Checked);
        await SetVisibilityAsync(false);
        Assert.IsFalse(articles.PageVisible);
        Assert.AreEqual("masterTab", tabs.SelectedPage.Name);

        using var reopened = await OpenRecordAsync();
        Assert.IsFalse(TopArticles(reopened).PageVisible);
        Assert.AreEqual(1, loads);

        await SetVisibilityAsync(true);
        Assert.IsTrue(articles.PageVisible);
        page.ChooseCallView(articles);
        await page.PendingLoads;
        Assert.AreSame(loadedView, articles.Controls.Cast<Control>().Single());
        Assert.AreEqual(1, loads);
        await reopened.StopAsync();
        await page.StopAsync();
        await settings.StopAsync();

        async Task SetVisibilityAsync(bool visible)
        {
            enabled.Checked = visible;
            await settingsPage.SaveAsync(default);
            settingsPage.Apply(await workspace.Settings.LoadAsync());
            Assert.AreEqual(visible, enabled.Checked);
            page.RefreshTopArticlesVisibility();
        }

        async Task<CallDetailsPage> OpenRecordAsync()
        {
            var record = new CallDetailsPage { Dock = DockStyle.Fill };
            host.Controls.Add(record);
            record.Bind(workspace, await CreateWorkspaceCallAsync(services));
            await record.AcceptAsync(workspace.CallerDecisions.Choose(decision, party), default);
            await record.PendingLoads;
            return record;
        }

        static NavigationPage TopArticles(CallDetailsPage record) =>
            Field<NavigationFrame>(record, "tabs").Pages.OfType<NavigationPage>().Single(tab => tab.Name == "top-items");
    });

    [TestMethod]
    public Task SubscriptionTemplatesAreOptionalAndLoadPositionsOnOpening() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var party = decision.Groups[0].Candidates.First(candidate => candidate.Party.Kind == PartyKind.Customer).Party;
        var source = new SubscriptionTemplatesFixture(new([new("ABO-1", new(2026, 1, 1), null, false, 119m, 978,
            [new("1", 10, "A-1", "Wartung", "Stk", 2m)])]));
        plugin.ViewDescriptors = [new("subscriptions", "Abo-Vorlagen")];
        plugin.CreateAsync = (_, key, token) => PartyBusinessViews.CreateSubscriptionTemplatesAsync(source, key, token);

        using var host = new XtraForm { ClientSize = new Size(720, 550), Opacity = 0, ShowInTaskbar = false };
        host.Show();
        using var disabled = await OpenRecordAsync();
        Assert.IsFalse(Field<NavigationFrame>(disabled, "tabs").Pages.OfType<NavigationPage>().Any(tab => tab.Name == "subscriptions"));
        await disabled.StopAsync();
        host.Controls.Remove(disabled);

        using var settings = new FrmSettings(workspace);
        settings.PrepareForBackgroundRun();
        await settings.PrepareAsync();
        var settingsPage = Field<SettingsPage>(settings, "settingsPage");
        var enabled = Field<CheckEdit>(settingsPage, "subscriptionTemplatesEdit");
        Assert.IsFalse(enabled.Checked);
        enabled.Checked = true;
        await settingsPage.SaveAsync(default);
        settingsPage.Apply(await workspace.Settings.LoadAsync());
        Assert.IsTrue(enabled.Checked);
        await settings.StopAsync();

        using var shown = await OpenRecordAsync();
        shown.BringToFront();
        var subscriptionTab = Field<NavigationFrame>(shown, "tabs").Pages.OfType<NavigationPage>().Single(tab => tab.Name == "subscriptions");
        Assert.IsTrue(subscriptionTab.PageVisible);
        Assert.AreEqual(1, source.ReadCount);
        shown.ChooseCallView(subscriptionTab);
        await shown.PendingLoads;
        Assert.AreEqual(1, source.ReadCount);
        Assert.AreEqual(party, source.RequestedParty);
        var view = subscriptionTab.Controls.OfType<PartyOrderPage>().Single();
        var list = Field<GridView>(view, "masterView");
        Assert.AreEqual("ABO-1", list.GetRowCellValue(0, "Number"));
        Assert.AreEqual("Offen", list.GetRowCellValue(0, "Status"));
        list.FocusedRowHandle = 0;
        list.ExpandMasterRow(0, 0);
        Assert.IsTrue(list.GetMasterRowExpanded(0));
        Assert.AreEqual("Wartung", view.ReadFocusedOrderPositions().Single().Description);
        host.PerformLayout();
        Application.DoEvents();
        CheckTableBounds(shown);
        var output = Path.Combine(RenderOutput(), "party-business-lists");
        Directory.CreateDirectory(output);
        using var shot = WawiCallPro.App.Diagnostics.UiAudit.Capture(host);
        shot.Save(Path.Combine(output, "subscription-templates.png"));
        await shown.StopAsync();

        using var empty = await PartyBusinessViews.CreateSubscriptionTemplatesAsync(new SubscriptionTemplatesFixture(new([])), party, default);
        host.Controls.Remove(shown);
        empty.View.Dock = DockStyle.Fill;
        host.Controls.Add(empty.View);
        host.PerformLayout();
        Assert.IsFalse(Field<GridControl>(empty.View, "masterGrid").Visible);
        Assert.AreEqual("Keine Abo-Vorlagen vorhanden.", Field<LabelControl>(empty.View, "periodLabel").Text);
        CheckTableBounds(empty.View);

        async Task<CallDetailsPage> OpenRecordAsync()
        {
            var page = new CallDetailsPage { Dock = DockStyle.Fill };
            host.Controls.Add(page);
            page.Bind(workspace, await CreateWorkspaceCallAsync(services));
            await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, party), default);
            await page.PendingLoads;
            return page;
        }
    });

    private sealed class SubscriptionTemplatesFixture(PartyBusinessList<PartySubscriptionTemplate> result) : IPartySubscriptionTemplateSource
    {
        internal int ReadCount { get; private set; }
        internal PartyKey? RequestedParty { get; private set; }

        public Task<PartyBusinessList<PartySubscriptionTemplate>> ReadSubscriptionTemplatesAsync(PartyKey party, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ReadCount++;
            RequestedParty = party;
            return Task.FromResult(result);
        }
    }

    [TestMethod]
    public Task PurchasesDistinguishSourceUnavailableEmptyAndFilledInBackground() => RunStaAsync(async () =>
    {
        var party = new PartyKey(new(LexwareProductLine.Pro, "view-fixture", "1"), PartyKind.Supplier, "1");
        var today = new DateOnly(2026, 12, 1);
        var populated = new PurchasesFixture(new([new("E-1", today, PartyPurchaseKind.Invoice, null)]));
        await CheckBusinessListAsync("purchases-filled", () => PartyBusinessViews.CreatePurchasesAsync(populated, party, today, default),
            1, today.AddMonths(-12).ToString("d"), "Eingangsrechnung");
        await CheckBusinessListAsync("purchases-empty", () => PartyBusinessViews.CreatePurchasesAsync(new PurchasesFixture(new([])), party, today, default),
            0, "Keine Einkaufsbelege im Zeitraum");
        await CheckBusinessListAsync("purchases-unavailable", () => PartyBusinessViews.CreatePurchasesAsync(null, party, today, default),
            0, "stellt keine Einkaufsbelege bereit");
    });

    [TestMethod]
    public Task ProjectsDistinguishUnavailableSourceMissingLinksAndStatusInBackground() => RunStaAsync(async () =>
    {
        var party = new PartyKey(new(LexwareProductLine.FinOffice, "view-fixture", "1"), PartyKind.Supplier, "1");
        var today = new DateOnly(2026, 12, 1);
        const string linked = "Zuordnung über Einkaufsbelege der letzten zwölf Monate.";
        const string missing = "Für diesen Lieferanten fehlt eine eindeutige Projektzuordnung.";
        await CheckBusinessListAsync("projects-filled", () => PartyBusinessViews.CreateProjectsAsync(
            new ProjectsFixture(new([new("P-1", "Beispiel", today, null, true) { Description = "Projektbeschreibung" },
                new("P-2", "Einrichtung", today, null, false), new("P-3", "Anpassung", today, null, null),
                new("P-4", "Migration", today, null, false)], linked)), party, today, default), 4, linked, "Abgeschlossen",
            CheckProjectStatusFilter);
        await CheckBusinessListAsync("projects-unlinked", () => PartyBusinessViews.CreateProjectsAsync(
            new ProjectsFixture(new([], missing)), party, today, default), 0, missing);
        await CheckBusinessListAsync("projects-unavailable", () => PartyBusinessViews.CreateProjectsAsync(null, party, today, default),
            0, "stellt keine Projektdaten bereit");
    });

    private static async Task CheckBusinessListAsync(string name, Func<Task<IPluginViewLease>> open, int count,
        string message, string? firstType = null, Action<Control, GridView>? verify = null)
    {
        AppUiStartup.Apply();
        var appearance = UserLookAndFeel.Default;
        var oldSkin = appearance.ActiveSkinName;
        var oldPalette = appearance.ActiveSvgPaletteName;
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearanceFont = DevExpress.Utils.AppearanceObject.DefaultFont;
        var output = Path.Combine(RenderOutput(), "party-business-lists");
        Directory.CreateDirectory(output);
        try
        {
            foreach (var (skin, width, fontSize, scale) in new[] { ("Basic", 640, 10F, 1F), ("Office 2019 Black", 390, 15F, 1.5F) })
            {
                appearance.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = DevExpress.Utils.AppearanceObject.DefaultFont = font;
                using var lease = await open();
                var page = lease.View;
                page.Font = font;
                page.Scale(new SizeF(scale, scale));
                page.Size = new Size(width, 420);
                CreateHandles(page);
                page.PerformLayout();
                CheckTableBounds(page);
                var status = (LabelControl)page.Controls.Find("businessListStatus", true).Single();
                StringAssert.Contains(status.Text, message);
                Assert.IsTrue(status.Height >= status.GetPreferredSize(new Size(status.Width, 0)).Height);
                var view = (GridView)((GridControl)page.Controls.Find("businessListGrid", true).Single()).MainView;
                Assert.AreEqual(count, view.DataRowCount);
                if (firstType is not null) Assert.AreEqual(firstType, view.GetRowCellValue(0, "Type"));
                verify?.Invoke(page, view);
                if (count == 0)
                    Assert.IsFalse(page.Controls.Find("projectStatusChart", true).Single().Visible);
                using var bitmap = new Bitmap(page.Width, page.Height);
                page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, page.Size));
                bitmap.Save(Path.Combine(output, $"{name}-{width}.png"));
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = oldAppearanceFont;
            if (string.IsNullOrEmpty(oldPalette)) appearance.SetSkinStyle(oldSkin);
            else appearance.SetSkinStyle(oldSkin, oldPalette);
        }
    }

    private static void CheckProjectStatusFilter(Control page, GridView view)
    {
        var chart = (ChartControl)page.Controls.Find("projectStatusChart", true).Single();
        var filter = (ComboBoxEdit)page.Controls.Find("projectStatusFilter", true).Single();
        Assert.IsTrue(chart.Visible);
        Assert.IsInstanceOfType<DoughnutSeriesView>(chart.Series[0].View);
        var segments = chart.Series[0].Points.OfType<SeriesPoint>().ToDictionary(point => point.Argument, point => point.Values[0]);
        Assert.AreEqual(1d, segments["Abgeschlossen"]);
        Assert.AreEqual(2d, segments["Offen"]);
        Assert.AreEqual(1d, segments["Status unbekannt"]);
        Assert.AreEqual("Projektbeschreibung", view.GetRowCellValue(0, "Description"));
        ClickChartPoint(page, chart, "Offen");
        Assert.AreEqual(2, view.DataRowCount);
        Assert.AreEqual("Offen", view.GetRowCellValue(0, "Type"));
        view.ActiveFilterString = "[Number] = 'P-2'";
        Assert.AreEqual(1, view.DataRowCount);
        ClickChartPoint(page, chart, "Offen");
        Assert.AreEqual("Alle Projekte", filter.EditValue);
        Assert.AreEqual("P-2", view.GetRowCellValue(0, "Number"));
        view.ActiveFilterString = "";
        filter.SelectedIndex = filter.Properties.Items.IndexOf("Status unbekannt");
        Assert.AreEqual(1, view.DataRowCount);
        Assert.AreEqual("P-3", view.GetRowCellValue(0, "Number"));
        filter.SelectedIndex = 0;
        Assert.AreEqual(4, view.DataRowCount);
        Assert.HasCount(3, chart.Series[0].Points);
        view.FocusedRowHandle = view.LocateByValue("Number", "P-2");
        Assert.AreEqual("Offen", SelectedChartArgument(chart));
        PressChartKey(chart, Keys.End);
        Assert.AreEqual("P-3", view.GetRowCellValue(0, "Number"));
        Assert.AreEqual("Status unbekannt", SelectedChartArgument(chart));
        PressChartKey(chart, Keys.Escape);
        Assert.AreEqual(4, view.DataRowCount);

    }

    private sealed class PurchasesFixture(PartyBusinessList<PartyPurchase> result) : IPartyPurchaseSource
    {
        public Task<PartyBusinessList<PartyPurchase>> ReadPurchasesAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token) =>
            Task.FromResult(result);
    }

    private sealed class ProjectsFixture(PartyBusinessList<PartyProject> result) : IPartyProjectSource
    {
        public Task<PartyBusinessList<PartyProject>> ReadProjectsAsync(PartyKey party, DateOnly today, CancellationToken token) =>
            Task.FromResult(result);
    }
}
