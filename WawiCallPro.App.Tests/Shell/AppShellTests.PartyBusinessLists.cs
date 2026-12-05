using DevExpress.LookAndFeel;
using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WawiCallPro.App.Hosting;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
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
        using var bitmap = new Bitmap(page.Width, page.Height);
        page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, page.Size));
        ClickSegment("Offen");
        Assert.AreEqual(2, view.DataRowCount);
        Assert.AreEqual("Offen", view.GetRowCellValue(0, "Type"));
        view.ActiveFilterString = "[Number] = 'P-2'";
        Assert.AreEqual(1, view.DataRowCount);
        ClickSegment("Offen");
        Assert.AreEqual("Alle Projekte", filter.EditValue);
        Assert.AreEqual("P-2", view.GetRowCellValue(0, "Number"));
        view.ActiveFilterString = "";
        filter.SelectedIndex = filter.Properties.Items.IndexOf("Status unbekannt");
        Assert.AreEqual(1, view.DataRowCount);
        Assert.AreEqual("P-3", view.GetRowCellValue(0, "Number"));
        filter.SelectedIndex = 0;
        Assert.AreEqual(4, view.DataRowCount);
        Assert.HasCount(3, chart.Series[0].Points);

        void ClickSegment(string category)
        {
            var point = (from y in Enumerable.Range(0, chart.Height / 4)
                         from x in Enumerable.Range(0, chart.Width / 4)
                         select new Point(x * 4, y * 4)).First(location =>
                chart.CalcHitInfo(location, true).SeriesPoint?.Argument == category);
            typeof(Control).GetMethod("OnMouseClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(chart, [new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
        }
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
