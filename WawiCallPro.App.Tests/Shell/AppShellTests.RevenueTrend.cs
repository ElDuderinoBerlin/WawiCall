using DevExpress.LookAndFeel;
using DevExpress.XtraCharts;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;
using WawiCallPro.Plugin.Windows;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task CustomerChartSettingsRenderAndReachNewPluginViews() => WithWorkspace(async (workspace, services, plugin) =>
    {
        AppUiStartup.Apply();
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearanceFont = DevExpress.Utils.AppearanceObject.DefaultFont;
        var appearance = UserLookAndFeel.Default;
        var oldSkin = appearance.ActiveSkinName;
        var oldPalette = appearance.ActiveSvgPaletteName;
        var output = Path.Combine(RenderOutput(), "customer-chart-settings");
        Directory.CreateDirectory(output);
        var expected = new PartyChartPreferences
        {
            Palette = PartyChartPalette.Contrast,
            Legend = PartyChartLegend.Hidden,
            Period = PartyChartPeriod.Quarter,
            RevenueChartType = PartyRevenueChartType.Bars,
            GrossRevenue = true,
            Tooltips = false,
            Animate = true
        };
        try
        {
            foreach (var (skin, width, fontSize, scale) in new[]
            {
                ("Basic", 980, 10F, 1F),
                ("Office 2019 Black", 720, 16F, 1F),
                ("Basic", 800, 12F, 1.5F)
            })
            {
                appearance.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = DevExpress.Utils.AppearanceObject.DefaultFont = font;
                using var form = new FrmSettings(workspace);
                form.PrepareForBackgroundRun();
                form.Font = font;
                form.ClientSize = new(width, 565);
                await form.PrepareAsync();
                form.Show();
                var page = Field<SettingsPage>(form, "settingsPage");
                page.SelectAutomationTab("settings-customer-view");
                form.MinimumSize = Size.Empty;
                form.ClientSize = new(width, 565);
                var orderMonths = Field<SpinEdit>(page, "orderHistoryMonthsEdit");
                var orderNewestFirst = Field<CheckEdit>(page, "orderNewestFirstEdit");
                if (width == 980)
                {
                    Assert.AreEqual(12M, orderMonths.Value);
                    Assert.IsTrue(orderNewestFirst.Checked);
                }
                orderMonths.Value = 18M;
                orderNewestFirst.Checked = false;
                Assert.IsTrue(orderMonths.Visible && orderNewestFirst.Visible);
                page.SelectAutomationTab("settings-customer-charts");
                var palette = Field<ComboBoxEdit>(page, "chartPaletteEdit");
                palette.SelectedIndex = (int)expected.Palette;
                Field<ComboBoxEdit>(page, "chartLegendEdit").SelectedIndex = (int)expected.Legend;
                Field<ComboBoxEdit>(page, "chartPeriodEdit").SelectedIndex = (int)expected.Period;
                Field<ComboBoxEdit>(page, "revenueChartTypeEdit").SelectedIndex = (int)expected.RevenueChartType;
                Field<ComboBoxEdit>(page, "revenueValueEdit").SelectedIndex = 1;
                Field<CheckEdit>(page, "chartTooltipsEdit").Checked = false;
                Field<CheckEdit>(page, "chartAnimationsEdit").Checked = true;
                page.SelectAutomationTab("settings-appearance");
                page.SelectAutomationTab("settings-customer-charts");
                if (scale != 1F) form.Scale(new SizeF(scale, scale));
                form.PerformLayout();
                Application.DoEvents();
                CheckTableBounds(page);
                Assert.IsTrue(palette.Visible && palette.Width >= 80);
                Assert.AreEqual(expected, page.ReadOptions().User.ChartPreferences);
                await page.SaveAsync(default);
                page.Apply(await workspace.Settings.LoadAsync());
                Assert.AreEqual(expected, page.ReadOptions().User.ChartPreferences);
                using var screenshot = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                screenshot.Save(Path.Combine(output, $"charts-{width}-{fontSize}-{scale}.png"));
                var pluginSettings = services.GetRequiredService<IPluginConnectionConfiguration>();
                Assert.AreEqual(18, pluginSettings.OrderHistoryMonths);
                Assert.IsFalse(pluginSettings.OrdersNewestFirst);
                page.SelectAutomationTab("settings-customer-view");
                Application.DoEvents();
                CheckTableBounds(page);
                using var ordersSettings = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
                ordersSettings.Save(Path.Combine(output, $"orders-settings-{width}-{fontSize}-{scale}.png"));
                await form.StopAsync();
            }

            WindowsFormsSettings.DefaultFont = oldFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = oldAppearanceFont;
            var today = new DateOnly(2026, 12, 4);
            var source = new RevenueTrendFixture(new(
                [new("R-100", "Rechnung", today, 978, PartyRevenueSeries.Sales, 100, 119)], today));
            plugin.CreateAsync = (_, party, token) => PartyBusinessViews.CreateRevenueTrendAsync(source, party, today, token);
            var preferences = services.GetRequiredService<ApplicationConfigurationService>();
            Assert.AreEqual(expected, preferences.ChartPreferences);
            var views = new PluginViewAccess(services.GetRequiredService<IProductPluginRuntime>(),
                services.GetRequiredService<IUiDispatcher>(), preferences);
            var customer = new PartyKey(new(LexwareProductLine.Pro, "fixture", "2"), PartyKind.Customer, "42");
            await using var opened = await views.OpenAsync("revenue-trend", customer);
            var chart = (ChartControl)opened.View.Controls.Find("revenueTrendChart", true).Single();
            Assert.AreEqual(DevExpress.Utils.DefaultBoolean.False, chart.Legend.Visibility);
            Assert.AreEqual(DevExpress.Utils.DefaultBoolean.False, chart.ToolTipEnabled);
            Assert.AreEqual(ChartAnimationMode.OnLoad, chart.AnimationStartMode);
            Assert.AreEqual(Color.FromArgb(20, 107, 209).ToArgb(), chart.PaletteRepository[chart.PaletteName][0].Color.ToArgb());
            Assert.IsInstanceOfType<SideBySideBarSeriesView>(chart.Series[0].View);
            var quarter = chart.Series[0].Points.Cast<SeriesPoint>().Single(point => point.Argument == "2026 Q4");
            Assert.AreEqual(119d, quarter.Values[0]);
            Assert.AreEqual(customer, source.LastRequest.Party);
        }
        finally
        {
            appearance.SetSkinStyle(oldSkin, oldPalette);
            WindowsFormsSettings.DefaultFont = oldFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = oldAppearanceFont;
        }
    });

    [TestMethod]
    public Task RevenueTrendGroupsByPeriodAndKeepsCurrenciesAndSeriesSeparate() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var appearance = UserLookAndFeel.Default;
        var oldSkin = appearance.ActiveSkinName;
        var oldPalette = appearance.ActiveSvgPaletteName;
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearanceFont = DevExpress.Utils.AppearanceObject.DefaultFont;
        var output = Path.Combine(RenderOutput(), "party-revenue-trend");
        Directory.CreateDirectory(output);
        var party = new PartyKey(new(LexwareProductLine.Pro, "view-fixture", "1"), PartyKind.Customer, "23");
        var today = new DateOnly(2026, 12, 5);
        var june = new DateOnly(2026, 6, 12);
        var result = new PartyRevenueTrend([
            new("R-1", "Rechnung", june, 978, PartyRevenueSeries.Sales, 100, 119),
            new("G-1", "Gutschrift", june.AddMonths(-1), 978, PartyRevenueSeries.Sales, -20, -23.80m),
            new("AB-1", "Auftragsbestätigung", june, 978, PartyRevenueSeries.Orders, 200, 238),
            new("R-1", "Rechnung", june, 978, PartyRevenueSeries.OpenBalances, null, 69),
            new("R-2", "Rechnung", june, 840, PartyRevenueSeries.Sales, 35, 40)
        ], today);
        var many = result with { Documents = [.. Enumerable.Range(1, 240).Select(index =>
            new PartyRevenueTrendDocument($"R-{index:D3}", "Rechnung", today.AddDays(-index),
                978, PartyRevenueSeries.Sales, 100, 119))] };
        try
        {
            foreach (var (skin, width, fontSize, scale, empty, extensive) in new[]
            {
                ("Basic", 990, 10F, 1F, false, false),
                ("Office 2019 Black", 480, 14F, 1.5F, false, false),
                ("Office 2019 Black", 480, 14F, 1.5F, true, false),
                ("Office 2019 Black", 480, 14F, 1.5F, false, true)
            })
            {
                appearance.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = DevExpress.Utils.AppearanceObject.DefaultFont = font;
                var source = new RevenueTrendFixture(empty ? result with { Documents = [] } : extensive ? many : result);
                using var lease = await PartyBusinessViews.CreateRevenueTrendAsync(source, party, today, default);
                Assert.AreEqual((party, today.AddMonths(-12), today.AddDays(1)), source.LastRequest);
                var page = lease.View;
                page.Font = font;
                page.Scale(new SizeF(scale, scale));
                using var host = new RevenueTrendTestWindow
                {
                    ClientSize = new Size(width, 600), Font = font, Opacity = 0, ShowInTaskbar = false
                };
                page.Dock = DockStyle.Fill;
                host.Controls.Add(page);
                host.Show();
                CreateHandles(page);
                page.PerformLayout();
                CheckTableBounds(page);
                var chart = (ChartControl)page.Controls.Find("revenueTrendChart", true).Single();
                var period = (ComboBoxEdit)page.Controls.Find("periodEdit", true).Single();
                var value = (ComboBoxEdit)page.Controls.Find("valueEdit", true).Single();
                var currency = (ComboBoxEdit)page.Controls.Find("currencyEdit", true).Single();
                var chartType = (ComboBoxEdit)page.Controls.Find("revenueChartType", true).Single();
                var until = (DateEdit)page.Controls.Find("toEdit", true).Single();
                Assert.AreEqual(today.ToDateTime(TimeOnly.MinValue), until.DateTime);
                var grid = (GridView)((GridControl)page.Controls.Find("revenueTrendGrid", true).Single()).MainView;
                if (width == 990)
                {
                    var filters = Field<TableLayoutPanel>(page, "filters");
                    Assert.IsLessThan(page.ClientSize.Width * 2 / 3, filters.Width);
                    Assert.AreEqual(chart.Left, filters.Left);
                }
                if (empty)
                {
                    Assert.IsFalse(chart.Visible);
                    Assert.IsFalse(chartType.Visible);
                    Assert.AreEqual(0, grid.DataRowCount);
                    StringAssert.Contains(page.Controls.Find("revenueTrendStatus", true).Single().Text, "Keine Belege");
                }
                else if (extensive)
                {
                    Assert.IsTrue(chart.Visible);
                    Assert.AreEqual(240, grid.DataRowCount);
                    Assert.AreEqual(24000d, chart.Series[0].Points.Cast<SeriesPoint>().Sum(point => point.Values[0]));
                    PressChartKey(chart, Keys.Home);
                    Assert.IsTrue(grid.DataRowCount is > 0 and < 240);
                    PressChartKey(chart, Keys.Escape);
                    Assert.AreEqual(240, grid.DataRowCount);
                }
                else
                {
                    Assert.IsTrue(chart.Visible);
                    Assert.AreEqual("Linie", chartType.EditValue);
                    Assert.AreEqual(3, grid.DataRowCount);
                    Assert.AreEqual(100m, Amount("Umsatz", "2026-06"));
                    Assert.AreEqual(200m, Amount("Auftragswert", "2026-06"));
                    Assert.AreEqual(2, chart.Series.Count);
                    period.SelectedIndex = 1;
                    value.SelectedIndex = 1;
                    Assert.AreEqual(95.20m, Amount("Umsatz", "2026 Q2"));
                    Assert.AreEqual(69m, Amount("Aktuelle Belegreste", "2026 Q2"));
                    foreach (var (index, type) in new[]
                    {
                        (0, typeof(LineSeriesView)), (1, typeof(AreaSeriesView)), (2, typeof(SideBySideBarSeriesView))
                    })
                    {
                        chartType.SelectedIndex = index;
                        Assert.IsTrue(chart.Series.OfType<Series>().All(series => series.View.GetType() == type));
                        Assert.AreEqual(95.20m, Amount("Umsatz", "2026 Q2"));
                        using var picture = new Bitmap(page.Width, page.Height);
                        page.DrawToBitmap(picture, new Rectangle(Point.Empty, page.Size));
                        picture.Save(Path.Combine(output, $"revenue-trend-{width}-{index}.png"));
                        if (scale != 1F) continue;
                        var click = index == 2
                            ? (from y in Enumerable.Range(0, chart.Height / 2)
                               from x in Enumerable.Range(0, chart.Width / 2)
                               select new Point(x * 2, y * 2)).First(location =>
                                chart.CalcHitInfo(location, true).SeriesPoint?.Tag is ValueTuple<string, string> key
                                && key == ("Umsatz", "2026 Q2"))
                            : ((XYDiagram)chart.Diagram).DiagramToPoint("2026 Q2", 95.20d).Point;
                        var mouse = new MouseEventArgs(MouseButtons.Left, 1, click.X, click.Y, 0);
                        var onClick = typeof(Control).GetMethod("OnMouseClick", System.Reflection.BindingFlags.Instance |
                            System.Reflection.BindingFlags.NonPublic)!;
                        onClick.Invoke(chart, [mouse]);
                        Assert.AreEqual(2, grid.DataRowCount);
                        Assert.AreEqual(95.20m, Enumerable.Range(0, grid.DataRowCount)
                            .Sum(row => (decimal)grid.GetRowCellValue(row, "Amount")));
                        chartType.SelectedIndex = (index + 1) % chartType.Properties.Items.Count;
                        Assert.AreEqual(2, grid.DataRowCount);
                        typeof(Control).GetMethod("OnKeyDown", System.Reflection.BindingFlags.Instance |
                            System.Reflection.BindingFlags.NonPublic)!.Invoke(chart, [new KeyEventArgs(Keys.Escape)]);
                        Assert.AreEqual(4, grid.DataRowCount);
                    }
                    currency.SelectedIndex = 1;
                    Assert.AreEqual(1, grid.DataRowCount);
                    Assert.AreEqual(40m, Amount("Umsatz", "2026 Q2"));
                    currency.SelectedIndex = 0;
                }
                using var bitmap = new Bitmap(page.Width, page.Height);
                page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, page.Size));
                bitmap.Save(Path.Combine(output, $"revenue-trend-{width}-{(extensive ? "many" : empty.ToString())}.png"));
                if (!empty && scale == 1F)
                {
                    var binding = Field<object>(page, "_chartBinding");
                    grid.FocusedRowHandle = grid.LocateByValue("Number", "G-1");
                    grid.FocusedRowHandle = grid.LocateByValue("Number", "AB-1");
                    Assert.AreEqual("AB-1", grid.GetFocusedRowCellValue("Number"));
                    Assert.AreEqual(("Auftragswert", "2026 Q2"), chart.SelectedItems.Cast<object>().Single());
                    PressChartKey(chart, Keys.Home);
                    Assert.AreEqual(2, grid.DataRowCount);
                    PressChartKey(chart, Keys.Enter);
                    Assert.AreEqual(2, grid.DataRowCount);
                    PressChartKey(chart, Keys.Escape);
                    Assert.AreEqual(4, grid.DataRowCount);
                    until.DateTime = new DateTime(2026, 5, 31);
                    await WaitForDialStateAsync(() => grid.DataRowCount == 1);
                    Assert.AreEqual((party, today.AddMonths(-12), new DateOnly(2026, 6, 1)), source.LastRequest);
                    Assert.AreEqual(-23.80m, Amount("Umsatz", "2026 Q2"));
                    var present = binding.GetType().GetMethod("ApplyPresentation", ChartProtectedMember)!;
                    present.Invoke(binding, [false, false, true]);
                    Assert.AreEqual(DevExpress.Utils.DefaultBoolean.False, chart.Legend.Visibility);
                    Assert.AreEqual(DevExpress.Utils.DefaultBoolean.False, chart.ToolTipEnabled);
                    Assert.AreEqual(DevExpress.Utils.DefaultBoolean.False, chart.CrosshairEnabled);
                    Assert.AreEqual(ChartAnimationMode.OnLoad, chart.AnimationStartMode);
                    Assert.IsInstanceOfType<XYSeriesUnwindAnimation>(((LineSeriesView)chart.Series[0].View).SeriesAnimation);
                    present.Invoke(binding, [true, true, false]);
                    Assert.AreEqual(ChartAnimationMode.None, chart.AnimationStartMode);
                    PressChartKey(chart, Keys.Home);
                    var activePoint = chart.SelectedItems.Cast<object>().Single();
                    var color = chart.PaletteRepository[chart.PaletteName][0].Color;
                    appearance.SetSkinStyle("Office 2019 Black");
                    Assert.AreNotEqual(color, chart.PaletteRepository[chart.PaletteName][0].Color);
                    Assert.AreEqual(activePoint, chart.SelectedItems.Cast<object>().Single());
                    Assert.AreEqual(1, grid.DataRowCount);
                }

                decimal Amount(string series, string argument) => Math.Round((decimal)chart.Series.OfType<Series>()
                    .Single(item => item.Name == series).Points.OfType<SeriesPoint>()
                    .Single(point => point.Argument == argument).Values[0], 2);
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = oldAppearanceFont;
            if (string.IsNullOrEmpty(oldPalette)) appearance.SetSkinStyle(oldSkin);
            else appearance.SetSkinStyle(oldSkin, oldPalette);
        }
    });

    private sealed class RevenueTrendFixture(PartyRevenueTrend result) : IPartyRevenueTrendSource
    {
        internal (PartyKey Party, DateOnly From, DateOnly Before) LastRequest { get; private set; }

        public Task<PartyRevenueTrend> ReadRevenueTrendAsync(PartyKey party, DateOnly from, DateOnly before,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            LastRequest = (party, from, before);
            return Task.FromResult(result with
            {
                Documents = [.. result.Documents.Where(document => document.DocumentDate >= from && document.DocumentDate < before)]
            });
        }
    }

    private sealed class RevenueTrendTestWindow : XtraForm
    {
        protected override bool ShowWithoutActivation => true;
    }
}
