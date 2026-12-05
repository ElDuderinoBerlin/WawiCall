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
    public Task PaymentBehaviorUsesCompletedPaymentsAndFiltersByPaymentYear() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var appearance = UserLookAndFeel.Default;
        var oldSkin = appearance.ActiveSkinName;
        var oldPalette = appearance.ActiveSvgPaletteName;
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearanceFont = DevExpress.Utils.AppearanceObject.DefaultFont;
        var output = Path.Combine(RenderOutput(), "party-payment-behavior");
        Directory.CreateDirectory(output);
        var party = new PartyKey(new(LexwareProductLine.Pro, "view-fixture", "1"), PartyKind.Customer, "23");
        var today = new DateOnly(2026, 12, 5);
        var due = new DateOnly(2026, 2, 1);
        ImmutableArray<PartyPaymentDocument> rows =
        [
            Invoice("P-1", due.AddYears(-1), -2),
            Invoice("P-2", due.AddYears(-1), 0),
            Invoice("P-3", due, 2) with { DocumentDate = new(2025, 12, 31) },
            Invoice("P-4", due, 7),
            Invoice("P-5", due, 3) with { DueDate = null },
            Invoice("P-6", due, 3) with { PaidOn = null },
            Invoice("T-1", due, 4) with { State = PartyPaymentState.PartiallyPaid, PaidOn = null },
            Invoice("O-1", due, 4) with { State = PartyPaymentState.Open, PaidOn = null }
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
                var source = new PaymentBehaviorFixture(new(empty ? rows.Where(row => row.DeviationDays is null).ToImmutableArray() : rows));
                using var lease = await PartyBusinessViews.CreatePaymentBehaviorAsync(source, party, today, default);
                Assert.AreEqual((party, today), source.LastRequest);
                var page = lease.View;
                page.Font = font;
                page.Scale(new SizeF(scale, scale));
                page.Size = new Size(width, 600);
                CreateHandles(page);
                page.PerformLayout();
                CheckTableBounds(page);
                var chart = (ChartControl)page.Controls.Find("paymentDeviationChart", true).Single();
                var rateChart = (ChartControl)page.Controls.Find("paymentPunctualityChart", true).Single();
                var year = (ComboBoxEdit)page.Controls.Find("paymentYear", true).Single();
                var view = (GridView)((GridControl)page.Controls.Find("paymentBehaviorGrid", true).Single()).MainView;
                if (empty)
                {
                    Assert.IsFalse(chart.Visible);
                    Assert.IsFalse(rateChart.Visible);
                    Assert.AreEqual("Pünktlichkeitsquote –", Label("punctualityLabel"));
                    Assert.AreEqual("Ø Abweichung –", Label("meanLabel"));
                    Assert.AreEqual("Median –", Label("medianLabel"));
                    Assert.AreEqual(4, view.DataRowCount);
                }
                else
                {
                    Assert.IsTrue(chart.Visible);
                    Assert.IsTrue(rateChart.Visible);
                    Assert.AreEqual("Ausgewertete Zahlungen 4", Label("sampleLabel"));
                    StringAssert.Contains(Label("punctualityLabel"), $"{0.5m:P1}");
                    StringAssert.Contains(Label("meanLabel"), $"+{1.75m:0.##}");
                    Assert.AreEqual("Median +1 Tag", Label("medianLabel"));
                    Assert.AreEqual(8, view.DataRowCount);
                    Assert.AreEqual("Teilbezahlt", view.GetRowCellValue(view.LocateByValue("Number", "T-1"), "Status"));
                    Assert.AreEqual("Offen", view.GetRowCellValue(view.LocateByValue("Number", "O-1"), "Status"));
                    var yearlyRates = rateChart.Series[0].Points.OfType<SeriesPoint>().ToDictionary(point => point.Argument, point => point.Values[0]);
                    Assert.AreEqual(1d, yearlyRates["2025"]);
                    Assert.AreEqual(0d, yearlyRates["2026"]);
                    Action selectYear = () => year.SelectedIndex = year.Properties.Items.IndexOf("2026");
                    Action resetYear = () => year.SelectedIndex = 0;
                    if (scale == 1F)
                    {
                        selectYear = resetYear = () => ClickChartPoint(page, chart, "2026");
                    }
                    selectYear();
                    Assert.AreEqual("2026", year.EditValue);
                    Assert.AreEqual(3, view.DataRowCount);
                    Assert.IsGreaterThanOrEqualTo(0, view.LocateByValue("Number", "P-3"));
                    Assert.AreEqual("Ausgewertete Zahlungen 2", Label("sampleLabel"));
                    StringAssert.Contains(Label("meanLabel"), $"+{4.5m:0.##}");
                    StringAssert.Contains(Label("medianLabel"), $"+{4.5m:0.##}");
                    view.ActiveFilterString = "[Number] = 'P-3'";
                    resetYear();
                    Assert.AreEqual("Gesamter Zeitraum", year.EditValue);
                    Assert.AreEqual(1, view.DataRowCount);
                    view.ActiveFilterString = "";
                    view.FocusedRowHandle = view.LocateByValue("Number", "P-1");
                    view.MoveNext();
                    view.MoveNext();
                    Assert.AreEqual("P-3", view.GetFocusedRowCellValue("Number"));
                    Assert.AreEqual("2026", SelectedChartArgument(chart));
                    Assert.AreEqual("2026", SelectedChartArgument(rateChart));
                    PressChartKey(rateChart, Keys.Left);
                    Assert.AreEqual("2025", year.EditValue);
                    Assert.AreEqual(2, view.DataRowCount);
                    Assert.AreEqual("2025", SelectedChartArgument(chart));
                    PressChartKey(chart, Keys.Escape);
                    Assert.AreEqual(8, view.DataRowCount);
                    Assert.IsNull(SelectedChartArgument(rateChart));
                }
                using var bitmap = new Bitmap(page.Width, page.Height);
                page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, page.Size));
                bitmap.Save(Path.Combine(output, $"payment-behavior-{width}-{empty}.png"));

                string Label(string name) => page.Controls.Find(name, true).Single().Text;
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = oldAppearanceFont;
            if (string.IsNullOrEmpty(oldPalette)) appearance.SetSkinStyle(oldSkin);
            else appearance.SetSkinStyle(oldSkin, oldPalette);
        }

        static PartyPaymentDocument Invoice(string number, DateOnly due, int difference) =>
            new(number, "Rechnung", due.AddDays(-14), due, true, due.AddDays(difference), PartyPaymentState.Paid, 100, 978);
    });

    private sealed class PaymentBehaviorFixture(PartyBusinessList<PartyPaymentDocument> result) : IPartyPaymentBehaviorSource
    {
        internal (PartyKey, DateOnly) LastRequest { get; private set; }

        public Task<PartyBusinessList<PartyPaymentDocument>> ReadPaymentBehaviorAsync(PartyKey party, DateOnly today, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            LastRequest = (party, today);
            return Task.FromResult(result);
        }
    }
}
