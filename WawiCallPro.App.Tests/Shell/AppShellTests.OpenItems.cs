using System.Collections.Immutable;
using DevExpress.LookAndFeel;
using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using WawiCallPro.App.Hosting;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task OpenItemsAgeByRemainingAmountAndKeepGridFilters() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var appearance = UserLookAndFeel.Default;
        var oldSkin = appearance.ActiveSkinName;
        var oldPalette = appearance.ActiveSvgPaletteName;
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearanceFont = DevExpress.Utils.AppearanceObject.DefaultFont;
        var output = Path.Combine(RenderOutput(), "party-open-items");
        Directory.CreateDirectory(output);
        var party = new PartyKey(new(LexwareProductLine.Pro, "view-fixture", "1"), PartyKind.Customer, "23");
        var day = new DateOnly(2026, 4, 10);
        ImmutableArray<PartyOpenItem> rows =
        [
            Invoice("Künftig", day.AddDays(1), 10),
            Invoice("Heute", day, 20),
            Invoice("R-103", day.AddDays(-1), 197.50m, PartyReceivableState.PartiallyPaid),
            Invoice("30", day.AddDays(-30), 30),
            Invoice("31", day.AddDays(-31), 40),
            Invoice("60", day.AddDays(-60), 50),
            Invoice("61", day.AddDays(-61), 60),
            Invoice("90", day.AddDays(-90), 70),
            Invoice("91", day.AddDays(-91), 80),
            Invoice("Ohne Frist", null, 90),
            Invoice("Ohne Betrag", null, null),
            Invoice("USD", day, 100) with { CurrencyNumber = 840 },
            Invoice("Ohne Währung", day, 999) with { CurrencyNumber = null }
        ];
        try
        {
            foreach (var (skin, width, fontSize, scale, empty) in new[]
            {
                ("Basic", 990, 10F, 1F, false),
                ("Office 2019 Black", 480, 14F, 1.5F, false),
                ("Office 2019 Black", 480, 14F, 1.5F, true)
            })
            {
                appearance.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = DevExpress.Utils.AppearanceObject.DefaultFont = font;
                var source = new OpenItemsFixture(new(empty ? [] : rows, empty ? null : "Bei einzelnen Belegen fehlen Restbetrag oder Währung.")
                    { IsComplete = empty });
                using var lease = await PartyBusinessViews.CreateOpenItemsAsync(source, party, day, default);
                Assert.AreEqual((party, day), source.LastRequest);
                var page = lease.View;
                page.Font = font;
                page.Scale(new SizeF(scale, scale));
                page.Size = new Size(width, 600);
                CreateHandles(page);
                page.PerformLayout();
                CheckTableBounds(page);
                var chart = (ChartControl)page.Controls.Find("openItemsAgingChart", true).Single();
                var currency = (ComboBoxEdit)page.Controls.Find("openItemsCurrency", true).Single();
                var due = (ComboBoxEdit)page.Controls.Find("openItemsDueFilter", true).Single();
                var summary = (LabelControl)page.Controls.Find("openItemsSummary", true).Single();
                var view = (GridView)((GridControl)page.Controls.Find("openItemsGrid", true).Single()).MainView;
                if (empty)
                {
                    Assert.IsFalse(chart.Visible);
                    Assert.IsFalse(due.Visible);
                    Assert.AreEqual(0, view.DataRowCount);
                }
                else
                {
                    Assert.IsTrue(chart.Visible);
                    Assert.IsInstanceOfType<DoughnutSeriesView>(chart.Series[0].View);
                    Assert.AreEqual("EUR", currency.EditValue);
                    var segments = chart.Series[0].Points.OfType<SeriesPoint>().ToDictionary(point => point.Argument, point => point.Values[0]);
                    Assert.HasCount(7, segments);
                    Assert.AreEqual(20d, segments["Heute fällig"]);
                    Assert.AreEqual(227.50d, segments["1–30 Tage überfällig"]);
                    Assert.AreEqual(90d, segments["31–60 Tage überfällig"]);
                    Assert.AreEqual(130d, segments["61–90 Tage überfällig"]);
                    Assert.AreEqual(90d, segments["Fälligkeit unbekannt"]);
                    StringAssert.Contains(summary.Text, $"{647.50m:N2} EUR");
                    Assert.AreEqual(11, view.DataRowCount);
                    using var picture = new Bitmap(page.Width, page.Height);
                    page.DrawToBitmap(picture, new Rectangle(Point.Empty, page.Size));
                    var click = (from y in Enumerable.Range(0, chart.Height / 4)
                                 from x in Enumerable.Range(0, chart.Width / 4)
                                 select new Point(x * 4, y * 4)).First(location =>
                        chart.CalcHitInfo(location, true).SeriesPoint?.Argument == "1–30 Tage überfällig");
                    var method = typeof(Control).GetMethod("OnMouseClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                    var mouse = new MouseEventArgs(MouseButtons.Left, 1, click.X, click.Y, 0);
                    method.Invoke(chart, [mouse]);
                    Assert.AreEqual(2, view.DataRowCount);
                    view.ActiveFilterString = "[Number] = 'R-103'";
                    Assert.AreEqual(1, view.DataRowCount);
                    Assert.AreEqual("Teilbezahlt", view.GetRowCellValue(0, "State"));
                    StringAssert.Contains(view.GetRowCellDisplayText(0, "DueDate"), "(berechnet)");
                    method.Invoke(chart, [mouse]);
                    Assert.AreEqual("Alle Fälligkeiten", due.EditValue);
                    Assert.AreEqual(1, view.DataRowCount);
                    view.ActiveFilterString = "";
                    currency.SelectedIndex = currency.Properties.Items.IndexOf("USD");
                    Assert.AreEqual(1, view.DataRowCount);
                    StringAssert.Contains(summary.Text, $"{100m:N2} USD");
                    currency.SelectedIndex = currency.Properties.Items.IndexOf("Währung unbekannt");
                    Assert.AreEqual(1, view.DataRowCount);
                    Assert.IsFalse(chart.Visible);
                    currency.SelectedIndex = currency.Properties.Items.IndexOf("EUR");
                }
                using var bitmap = new Bitmap(page.Width, page.Height);
                page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, page.Size));
                bitmap.Save(Path.Combine(output, $"open-items-{width}-{empty}.png"));
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = oldAppearanceFont;
            if (string.IsNullOrEmpty(oldPalette)) appearance.SetSkinStyle(oldSkin);
            else appearance.SetSkinStyle(oldSkin, oldPalette);
        }

        PartyOpenItem Invoice(string number, DateOnly? dueDate, decimal? amount, PartyReceivableState state = PartyReceivableState.Open) =>
            new(number, "Rechnung", day.AddDays(-100), dueDate, dueDate.HasValue, 978, amount, state);
    });

    private sealed class OpenItemsFixture(PartyBusinessList<PartyOpenItem> result) : IPartyOpenItemSource
    {
        internal (PartyKey, DateOnly) LastRequest { get; private set; }

        public Task<PartyBusinessList<PartyOpenItem>> ReadOpenItemsAsync(PartyKey party, DateOnly today, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            LastRequest = (party, today);
            return Task.FromResult(result);
        }
    }
}
