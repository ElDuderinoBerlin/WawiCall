using System.Collections.Immutable;
using DevExpress.LookAndFeel;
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
    public Task OrderArticlesFollowSelectedOrderAndRenderInBackground() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var appearance = UserLookAndFeel.Default;
        var oldSkin = appearance.ActiveSkinName;
        var oldPalette = appearance.ActiveSvgPaletteName;
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearanceFont = DevExpress.Utils.AppearanceObject.DefaultFont;
        var output = Path.Combine(RenderOutput(), "party-orders");
        Directory.CreateDirectory(output);
        var party = new PartyKey(new(LexwareProductLine.Pro, "test-installation", "1"), PartyKind.Customer, "71");
        var day = new DateOnly(2026, 12, 1);
        var rows = new TestOrderSource([
            new(1, "A-001", day.AddDays(-1), [new("1", 1, "ART-01",
                "Wasserfester Markierstift für Kabel und raue Oberflächen, mit austauschbarer Spitze", "Stück", 4)]),
            new(2, "A-002", day.AddDays(-2), [new("1", 2, "ART-02", "Papier", "Pack", 2)])
        ]);
        var many = new TestOrderSource([.. rows.Orders, .. Enumerable.Range(3, 238).Select(index =>
            rows.Orders[0] with { Id = index, Number = $"A-{index:D3}" })]);
        try
        {
            foreach (var (skin, width, fontSize, scale, source) in new[]
            {
                ("Basic", 640, 10F, 1F, rows),
                ("Office 2019 Black", 390, 15F, 1.5F, rows),
                ("Office 2019 Black", 390, 15F, 1.5F, new TestOrderSource([])),
                ("Office 2019 Black", 390, 15F, 1.5F, many)
            })
            {
                appearance.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = DevExpress.Utils.AppearanceObject.DefaultFont = font;
                using var lease = await PartyBusinessViews.CreateOrdersAsync(source, party, day, default);
                var page = lease.View;
                page.Font = font;
                page.Scale(new SizeF(scale, scale));
                using var host = new XtraForm { ClientSize = new Size(width, 470), Opacity = 0, ShowInTaskbar = false };
                page.Dock = DockStyle.Fill;
                host.Controls.Add(page);
                host.Show();
                host.PerformLayout();
                CheckTableBounds(page);
                var master = ((GridControl)page.Controls.Find("masterGrid", true).Single()).MainView as GridView;
                Assert.AreEqual(source.Orders.Length, master!.DataRowCount);
                Assert.AreEqual(!source.Orders.IsEmpty, master.GridControl.Visible);
                Assert.AreEqual(!source.Orders.IsEmpty, Field<LabelControl>(page, "masterCaption").Visible);
                Assert.AreEqual((party, day.AddMonths(-12), day.AddDays(1)), source.LastRequest);
                Assert.AreEqual(day.AddMonths(-12).ToDateTime(TimeOnly.MinValue), Field<DateEdit>(page, "fromEdit").DateTime);
                Assert.AreEqual(day.AddMonths(-12).ToString("d"), Field<DateEdit>(page, "fromEdit").Text);
                Assert.AreEqual(day.ToString("d"), Field<DateEdit>(page, "toEdit").Text);
                Assert.IsTrue(Field<DateEdit>(page, "toEdit").Visible);
                Assert.AreEqual(DevExpress.Data.ColumnSortOrder.Descending, master.Columns["EntryDate"].SortOrder);
                if (source.Orders.Length == 2)
                {
                    Assert.AreEqual("A-001", master.GetRowCellValue(0, "Number"));
                    master.ExpandMasterRow(1);
                    var second = (GridView)master.GetDetailView(1, 0);
                    Assert.AreEqual("ART-02", second.GetRowCellValue(0, "ArticleNumber"));
                    master.CollapseMasterRow(1);
                    master.ExpandMasterRow(0);
                    var first = (GridView)master.GetDetailView(0, 0);
                    Assert.AreEqual("ART-01", first.GetRowCellValue(0, "ArticleNumber"));
                }
                using var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(host);
                bitmap.Save(Path.Combine(output, $"orders-{width}-{source.Orders.Length}.png"));
            }

            WindowsFormsSettings.DefaultFont = oldFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = oldAppearanceFont;
            var rangeSource = new TestOrderSource([]) { RangeOrders = rows.Orders, RangeFrom = day.AddYears(-2) };
            using var rangeLease = await PartyBusinessViews.CreateOrdersAsync(rangeSource, party, day, default, historyMonths: 6, newestFirst: false);
            var rangePage = rangeLease.View;
            CreateHandles(rangePage);
            Assert.AreEqual((party, day.AddMonths(-6), day.AddDays(1)), rangeSource.LastRequest);
            var rangeFrom = Field<DateEdit>(rangePage, "fromEdit");
            var rangeTo = Field<DateEdit>(rangePage, "toEdit");
            var load = Field<SimpleButton>(rangePage, "loadOrdersButton");
            rangeFrom.DateTime = day.AddYears(-2).ToDateTime(TimeOnly.MinValue);
            rangeTo.DateTime = day.AddYears(-3).ToDateTime(TimeOnly.MinValue);
            load.PerformClick();
            Assert.AreEqual(day.AddMonths(-6), rangeSource.LastRequest.From);
            rangeTo.DateTime = day.ToDateTime(TimeOnly.MinValue);
            load.PerformClick();
            Assert.AreEqual((party, day.AddYears(-2), day.AddDays(1)), rangeSource.LastRequest);
            var rangeView = Field<GridView>(rangePage, "masterView");
            Assert.AreEqual(2, rangeView.DataRowCount);
            Assert.AreEqual("A-002", rangeView.GetRowCellValue(0, "Number"));
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = oldAppearanceFont;
            if (string.IsNullOrEmpty(oldPalette)) appearance.SetSkinStyle(oldSkin);
            else appearance.SetSkinStyle(oldSkin, oldPalette);
        }
    });

    [TestMethod]
    public Task TopArticleRevenueKeepsQuantityStateAndShowsSignedDocuments() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var appearance = UserLookAndFeel.Default;
        var oldSkin = appearance.ActiveSkinName;
        var oldPalette = appearance.ActiveSvgPaletteName;
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearanceFont = DevExpress.Utils.AppearanceObject.DefaultFont;
        var day = new DateOnly(2026, 12, 1);
        var party = new PartyKey(new(LexwareProductLine.Pro, "test-installation", "1"), PartyKind.Customer, "71");
        var orders = new TestOrderSource([new(1, "A-001", day,
            [new("1", 1, "ART-01", "Stift", "Stück", 4), new("2", 2, "ART-02", "Papier", "Pack", 2)])]);
        var output = Path.Combine(RenderOutput(), "party-article-revenue");
        Directory.CreateDirectory(output);
        try
        {
            foreach (var (skin, width, fontSize, scale, empty) in new[]
            {
                ("Basic", 960, 10F, 1F, false),
                ("Office 2019 Black", 480, 14F, 1.5F, false),
                ("Office 2019 Black", 480, 14F, 1.5F, true)
            })
            {
                appearance.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = DevExpress.Utils.AppearanceObject.DefaultFont = font;
                var correction = new PartyArticleRevenueDocument("G-001", day, "Gutschrift", -25, -29.75m);
                var source = new TestRevenueSource(empty ? [] :
                    [new("ART-01", "Stift", 978, 75, 89.25m, 150,
                        [new("R-001", day.AddDays(-1), "Rechnung", 100, 119), correction]),
                     new("ART-02", "Papier", 978, -25, -29.75m, -50, [correction]),
                     new("ART-03", "Ordner", 840, 42, null, 100, [new("R-002", day, "Rechnung", 42, null)])]);
                using var lease = await PartyBusinessViews.CreateTopArticlesAsync(orders, source, party, day, default);
                var page = (PartyTopArticlesPage)lease.View;
                page.Font = font;
                page.Scale(new SizeF(scale, scale));
                page.Size = new Size(width, 620);
                CreateHandles(page);
                page.PerformLayout();
                var mode = (ComboBoxEdit)page.Controls.Find("modeEdit", true).Single();
                var quantity = page.Controls.Find("quantityPage", true).Single();
                var revenue = page.Controls.Find("revenuePage", true).Single();
                var quantityGrid = (GridView)((GridControl)quantity.Controls.Find("masterGrid", true).Single()).MainView;
                var articleGrid = (GridView)((GridControl)revenue.Controls.Find("masterGrid", true).Single()).MainView;
                var documents = (GridView)((GridControl)revenue.Controls.Find("detailGrid", true).Single()).MainView;
                var chart = (DevExpress.XtraCharts.ChartControl)page.Controls.Find("revenueChart", true).Single();
                Assert.AreEqual((party, day.AddMonths(-12), day.AddDays(1)), source.LastRequest);
                Assert.IsTrue(quantity.Visible);
                quantityGrid.ActiveFilterString = "[ArticleNumber] = 'ART-02'";
                var quantityFilter = quantityGrid.ActiveFilterString;
                mode.SelectedIndex = 1;
                Assert.IsTrue(revenue.Visible);
                Assert.AreEqual(empty ? 0 : 3, articleGrid.DataRowCount);
                Assert.AreEqual(!empty, chart.Visible);
                if (!empty)
                {
                    articleGrid.FocusedRowHandle = articleGrid.LocateByValue("ArticleNumber", "ART-02");
                    Assert.AreEqual(-25m, documents.GetRowCellValue(0, "NetAmount"));
                    Assert.AreEqual("Gutschrift", documents.GetRowCellValue(0, "Kind"));
                    Assert.IsInstanceOfType<DevExpress.XtraCharts.SideBySideBarSeriesView>(chart.Series[0].View);
                    Assert.IsTrue(chart.Series[0].Points.OfType<DevExpress.XtraCharts.SeriesPoint>().Any(point => point.Values[0] == -25d));
                    articleGrid.FocusedRowHandle = articleGrid.LocateByValue("ArticleNumber", "ART-03");
                    Assert.AreEqual(42m, documents.GetRowCellValue(0, "NetAmount"));
                    Assert.IsInstanceOfType<DevExpress.XtraCharts.DoughnutSeriesView>(chart.Series[0].View);
                    Assert.AreEqual(42d, chart.Series[0].Points.OfType<DevExpress.XtraCharts.SeriesPoint>().Single().Values[0]);
                    using (var picture = new Bitmap(page.Width, page.Height))
                    {
                        page.DrawToBitmap(picture, new Rectangle(Point.Empty, page.Size));
                        picture.Save(Path.Combine(output, $"revenue-ring-{width}.png"));
                    }
                    articleGrid.FocusedRowHandle = articleGrid.LocateByValue("ArticleNumber", "ART-01");
                    if (scale == 1F)
                    {
                        using var picture = new Bitmap(page.Width, page.Height);
                        page.DrawToBitmap(picture, new Rectangle(Point.Empty, page.Size));
                        var click = (from y in Enumerable.Range(0, chart.Height / 8)
                                     from x in Enumerable.Range(0, chart.Width / 8)
                                     select new Point(x * 8, y * 8)).First(location =>
                            chart.CalcHitInfo(location, true).SeriesPoint?.Argument == "ART-02");
                        typeof(Control).GetMethod("OnMouseClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                            .Invoke(chart, [new MouseEventArgs(MouseButtons.Left, 1, click.X, click.Y, 0)]);
                        Assert.AreEqual("ART-02", articleGrid.GetFocusedRowCellValue("ArticleNumber"));
                        Assert.AreEqual("Gutschrift", documents.GetRowCellValue(0, "Kind"));
                        Assert.AreEqual("ART-02", SelectedChartArgument(chart));
                        PressChartKey(chart, Keys.Home);
                        Assert.AreEqual("ART-01", articleGrid.GetFocusedRowCellValue("ArticleNumber"));
                        Assert.AreEqual(2, documents.DataRowCount);
                        Assert.AreEqual("ART-01", SelectedChartArgument(chart));
                        articleGrid.FocusedRowHandle = articleGrid.LocateByValue("ArticleNumber", "ART-02");
                        Assert.AreEqual("ART-02", SelectedChartArgument(chart));
                        articleGrid.ActiveFilterString = "[ArticleNumber] = 'ART-01'";
                        Assert.AreEqual("ART-01", chart.Series[0].Points.OfType<DevExpress.XtraCharts.SeriesPoint>().Single().Argument);
                        Assert.IsInstanceOfType<DevExpress.XtraCharts.DoughnutSeriesView>(chart.Series[0].View);
                        articleGrid.ActiveFilterString = string.Empty;
                        articleGrid.FocusedRowHandle = articleGrid.LocateByValue("ArticleNumber", "ART-01");
                    }
                }
                mode.SelectedIndex = 0;
                Assert.AreEqual(quantityFilter, quantityGrid.ActiveFilterString);
                Assert.AreEqual("ART-02", quantityGrid.GetFocusedRowCellValue("ArticleNumber"));
                mode.SelectedIndex = 1;
                if (!empty) Assert.AreEqual("ART-01", articleGrid.GetFocusedRowCellValue("ArticleNumber"));
                CheckTableBounds(page);
                using var bitmap = new Bitmap(page.Width, page.Height);
                page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, page.Size));
                bitmap.Save(Path.Combine(output, $"revenue-{width}-{empty}.png"));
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

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public Task TopArticlePeriodsReloadBothAvailableEvaluationsFromTheSelectedRange(bool supportsRevenue) => RunStaAsync(async () =>
    {
        var oldFont = WindowsFormsSettings.DefaultFont;
        var look = UserLookAndFeel.Default;
        var oldSkin = look.ActiveSkinName;
        var oldPalette = look.ActiveSvgPaletteName;
        using var font = new Font("Segoe UI", supportsRevenue ? 15F : 10F);
        try
        {
            look.SetSkinStyle(supportsRevenue ? "Office 2019 Black" : "Basic");
            WindowsFormsSettings.DefaultFont = font;
            var party = new PartyKey(new(LexwareProductLine.Pro, "fixture", "1"), PartyKind.Customer, "71");
            var day = new DateOnly(2026, 12, 1);
            var earlier = day.AddYears(-2);
            var orderSource = new TestOrderSource([])
            {
                RangeFrom = earlier,
                RangeOrders = [new(1, "A-001", earlier, [new("1", 1, "ART-01", "Stift", "Stück", 4)])]
            };
            var revenueSource = supportsRevenue ? new TestRevenueSource([])
            {
                RangeFrom = earlier,
                RangeArticles = [new("ART-01", "Stift", 978, 40, 47.60m, 100,
                    [new("R-001", earlier, "Rechnung", 20, 23.80m), new("R-002", day, "Rechnung", 20, 23.80m)])]
            } : null;
            using var lease = await PartyBusinessViews.CreateTopArticlesAsync(orderSource, revenueSource, party,
                day, default, historyMonths: 6, newestFirst: true);
            var page = (PartyTopArticlesPage)lease.View;
            using var form = new XtraForm { ClientSize = new Size(supportsRevenue ? 480 : 780, 640),
                Font = font, Opacity = 0, ShowInTaskbar = false };
            page.Dock = DockStyle.Fill;
            form.Controls.Add(page);
            form.Show();
            if (supportsRevenue) form.Scale(new SizeF(1.5F, 1.5F));
            var from = Field<DateEdit>(page, "fromEdit");
            var to = Field<DateEdit>(page, "toEdit");
            var mode = Field<ComboBoxEdit>(page, "modeEdit");
            var load = Field<SimpleButton>(page, "loadArticlesButton");
            Assert.AreEqual(day.AddMonths(-6).ToString("d"), from.Text);
            Assert.AreEqual(day.ToString("d"), to.Text);
            Assert.AreEqual(supportsRevenue, mode.Visible);
            var output = Path.Combine(RenderOutput(), "party-article-period");
            Directory.CreateDirectory(output);
            using (var picture = WawiCallPro.App.Diagnostics.UiAudit.Capture(form))
                picture.Save(Path.Combine(output, $"empty-{supportsRevenue}.png"));

            from.DateTime = earlier.ToDateTime(TimeOnly.MinValue);
            to.DateTime = earlier.AddDays(-1).ToDateTime(TimeOnly.MinValue);
            load.PerformClick();
            Assert.AreEqual(day.AddMonths(-6), orderSource.LastRequest.From);
            to.DateTime = day.ToDateTime(TimeOnly.MinValue);
            load.PerformClick();
            await WaitForDialStateAsync(() => load.Enabled);
            Assert.AreEqual((party, earlier, day.AddDays(1)), orderSource.LastRequest);
            var quantity = Field<PartyOrderPage>(page, "quantityPage");
            Assert.AreEqual("ART-01", Field<GridView>(quantity, "masterView").GetRowCellValue(0, "ArticleNumber"));
            if (revenueSource is not null)
            {
                Assert.AreEqual((party, earlier, day.AddDays(1)), revenueSource.LastRequest);
                mode.SelectedIndex = 1;
                var revenue = Field<PartyOrderPage>(page, "revenuePage");
                Assert.AreEqual("ART-01", Field<GridView>(revenue, "masterView").GetRowCellValue(0, "ArticleNumber"));
                Assert.AreEqual("R-002", Field<GridView>(revenue, "detailView").GetRowCellValue(0, "Number"));
                Assert.AreEqual(1, Field<DevExpress.XtraCharts.ChartControl>(page, "revenueChart").Series.Count);
                Assert.AreEqual(earlier.ToString("d"), from.Text);
            }
            CheckTopArticleFilters(page);
            using var loaded = WawiCallPro.App.Diagnostics.UiAudit.Capture(form);
            loaded.Save(Path.Combine(output, $"loaded-{supportsRevenue}.png"));
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            if (string.IsNullOrEmpty(oldPalette)) look.SetSkinStyle(oldSkin);
            else look.SetSkinStyle(oldSkin, oldPalette);
        }
    });

    [TestMethod]
    public Task TopArticleChartCanSelectDocumentsAcrossAFullArticleList() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var day = new DateOnly(2026, 12, 1);
        var party = new PartyKey(new(LexwareProductLine.Pro, "test-installation", "1"), PartyKind.Customer, "71");
        var articleName = "Artikelbezeichnung mit mehreren technischen Merkmalen, Maßen und einer ausführlichen Ergänzung";
        var articles = Enumerable.Range(1, 150).Select(index =>
        {
            var number = $"ART-{index:D3}";
            var name = $"{articleName} {number}";
            var document = new PartyArticleRevenueDocument($"R-{index:D3}", day, "Rechnung", index, null);
            return new PartyArticleRevenue(number, name, 978, index, null, null, [document]);
        }).ToArray();
        using var lease = await PartyBusinessViews.CreateTopArticlesAsync(new TestOrderSource([]), new TestRevenueSource([.. articles]),
            party, day, default);
        var page = lease.View;
        using var font = new Font("Segoe UI", 14);
        page.Font = font;
        page.Scale(new SizeF(1.5F, 1.5F));
        page.Size = new Size(480, 620);
        CreateHandles(page);
        var mode = (ComboBoxEdit)page.Controls.Find("modeEdit", true).Single();
        mode.SelectedIndex = 1;
        var revenue = page.Controls.Find("revenuePage", true).Single();
        var grid = (GridView)((GridControl)revenue.Controls.Find("masterGrid", true).Single()).MainView;
        var documents = (GridView)((GridControl)revenue.Controls.Find("detailGrid", true).Single()).MainView;
        var chart = (DevExpress.XtraCharts.ChartControl)page.Controls.Find("revenueChart", true).Single();
        Assert.AreEqual(articles.Length, grid.DataRowCount);
        Assert.AreEqual(articles.Length, chart.Series[0].Points.Count);
        PressChartKey(chart, Keys.End);
        Assert.AreEqual("ART-001", SelectedChartArgument(chart));
        Assert.AreEqual("ART-001", grid.GetFocusedRowCellValue("ArticleNumber"));
        Assert.AreEqual($"{articleName} ART-001", grid.GetFocusedRowCellValue("Description"));
        Assert.AreEqual("R-001", documents.GetRowCellValue(0, "Number"));
        PressChartKey(chart, Keys.Home);
        Assert.AreEqual("ART-150", SelectedChartArgument(chart));
        Assert.AreEqual("R-150", documents.GetRowCellValue(0, "Number"));
        grid.FocusedRowHandle = grid.LocateByValue("ArticleNumber", "ART-075");
        Assert.AreEqual("ART-075", SelectedChartArgument(chart));
        Assert.AreEqual("R-075", documents.GetRowCellValue(0, "Number"));
        CheckTableBounds(page);
        using var bitmap = new Bitmap(page.Width, page.Height);
        page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, page.Size));
        var output = Path.Combine(RenderOutput(), "party-article-revenue");
        Directory.CreateDirectory(output);
        bitmap.Save(Path.Combine(output, "revenue-many-articles.png"));
    });

    [TestMethod]
    public Task TopArticlesAggregateByUnitAndShowOnlyMatchingOrdersInBackground() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var appearance = UserLookAndFeel.Default;
        var oldSkin = appearance.ActiveSkinName;
        var oldPalette = appearance.ActiveSvgPaletteName;
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearanceFont = DevExpress.Utils.AppearanceObject.DefaultFont;
        var output = Path.Combine(RenderOutput(), "party-orders");
        Directory.CreateDirectory(output);
        var party = new PartyKey(new(LexwareProductLine.Pro, "test-installation", "2"), PartyKind.Supplier, "18");
        var day = new DateOnly(2026, 12, 1);
        var rows = new TestOrderSource([
            new(1, "B-001", day.AddDays(-1), [new("1", 1, "ART-01", "Stift", "Stück", 4),
                new("2", null, "ART-02", "Papier", "Stück", 1), new("3", null, null, "Textposition", "Stück", 200)]),
            new(2, "B-002", day.AddDays(-2), [new("1", 1, "ART-01-alt", "Stift", "Stück", 3),
                new("2", 1, "ART-01-alt", "Stift", "Stück", -1), new("3", 3, "ART-03", "Ohne Einheit", null, 50)]),
            new(3, "B-003", day.AddDays(-3), [new("1", 1, "ART-01", "Stift", "Karton", 20),
                new("2", 4, "ART-04", "Ohne Menge", "Stück", null)])
        ]);
        try
        {
            foreach (var (skin, width, fontSize, scale, source) in new[]
            {
                ("Basic", 640, 10F, 1F, rows),
                ("Office 2019 Black", 390, 15F, 1.5F, rows),
                ("Office 2019 Black", 390, 15F, 1.5F, new TestOrderSource([]))
            })
            {
                appearance.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = DevExpress.Utils.AppearanceObject.DefaultFont = font;
                using var lease = await PartyBusinessViews.CreateTopArticlesAsync(source, party, day, default);
                var page = lease.View;
                page.Font = font;
                page.Scale(new SizeF(scale, scale));
                page.Size = new Size(width, 470);
                CreateHandles(page);
                page.PerformLayout();
                CheckTopArticleFilters(page);
                var quantity = Field<PartyOrderPage>(page, "quantityPage");
                var master = Field<GridView>(quantity, "masterView");
                var detail = Field<GridView>(quantity, "detailView");
                Assert.AreEqual((party, day.AddMonths(-12), day.AddDays(1)), source.LastRequest);
                if (!source.Orders.IsEmpty)
                {
                    Assert.AreEqual(3, master!.DataRowCount);
                    Assert.AreEqual("Karton", master.GetRowCellValue(0, "Unit"));
                    Assert.AreEqual(20m, master.GetRowCellValue(0, "Quantity"));
                    Assert.AreEqual("B-003", detail!.GetRowCellValue(0, "Number"));
                    master.FocusedRowHandle = 1;
                    Assert.AreEqual("Stück", master.GetRowCellValue(1, "Unit"));
                    Assert.AreEqual(6m, master.GetRowCellValue(1, "Quantity"));
                    Assert.AreEqual(2, detail.DataRowCount);
                    Assert.AreEqual("B-001", detail.GetRowCellValue(0, "Number"));
                    Assert.AreEqual("B-002", detail.GetRowCellValue(1, "Number"));
                    Assert.AreEqual(2m, detail.GetRowCellValue(1, "Quantity"));
                    master.FocusedRowHandle = 2;
                    Assert.AreEqual("ART-02", master.GetRowCellValue(2, "ArticleNumber"));
                    Assert.AreEqual(1, detail.DataRowCount);
                    Assert.AreEqual("B-001", detail.GetRowCellValue(0, "Number"));
                    master.FocusedRowHandle = 1;
                }
                else
                {
                    Assert.AreEqual(0, master!.DataRowCount);
                    Assert.AreEqual(0, detail!.DataRowCount);
                }
                using var bitmap = new Bitmap(page.Width, page.Height);
                page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, page.Size));
                bitmap.Save(Path.Combine(output, $"top-items-{width}-{source.Orders.Length}.png"));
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

    private static void CheckTopArticleFilters(Control page)
    {
        var filters = Field<TableLayoutPanel>(page, "modeLayout");
        foreach (Control control in filters.Controls)
            if (control.Visible)
                Assert.IsTrue(filters.ClientRectangle.Contains(control.Bounds), $"Clipped {control.Name}: {control.Bounds}");
    }

    private sealed class TestOrderSource(ImmutableArray<PartyOrder> orders) : IPartyOrderSource
    {
        internal ImmutableArray<PartyOrder> Orders { get; } = orders;
        internal ImmutableArray<PartyOrder> RangeOrders { get; init; }
        internal DateOnly? RangeFrom { get; init; }
        internal (PartyKey Party, DateOnly From, DateOnly Before) LastRequest { get; private set; }

        public Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastRequest = (party, from, before);
            return Task.FromResult(from == RangeFrom ? RangeOrders : Orders);
        }
    }

    private sealed class TestRevenueSource(ImmutableArray<PartyArticleRevenue> articles) : IPartyArticleRevenueSource
    {
        internal (PartyKey Party, DateOnly From, DateOnly Before) LastRequest { get; private set; }
        internal DateOnly? RangeFrom { get; init; }
        internal ImmutableArray<PartyArticleRevenue> RangeArticles { get; init; }

        public Task<PartyBusinessList<PartyArticleRevenue>> ReadArticleRevenueAsync(PartyKey party, DateOnly from, DateOnly before,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastRequest = (party, from, before);
            return Task.FromResult(new PartyBusinessList<PartyArticleRevenue>(from == RangeFrom ? RangeArticles : articles));
        }
    }
}
