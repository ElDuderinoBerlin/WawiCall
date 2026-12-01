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
            new(1, "A-001", day.AddDays(-1), [new("1", 1, "ART-01", "Stift", "Stück", 4)]),
            new(2, "A-002", day.AddDays(-2), [new("1", 2, "ART-02", "Papier", "Pack", 2)])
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
                using var lease = await PartyBusinessViews.CreateOrdersAsync(source, party, day, default);
                var page = lease.View;
                page.Font = font;
                page.Scale(new SizeF(scale, scale));
                page.Size = new Size(width, 470);
                CreateHandles(page);
                page.PerformLayout();
                CheckTableBounds(page);
                var master = ((GridControl)page.Controls.Find("masterGrid", true).Single()).MainView as GridView;
                var detail = (GridControl)page.Controls.Find("detailGrid", true).Single();
                Assert.AreEqual(source.Orders.Length, master!.DataRowCount);
                Assert.AreEqual((party, day.AddMonths(-12), day.AddDays(1)), source.LastRequest);
                if (!source.Orders.IsEmpty)
                {
                    master.FocusedRowHandle = 1;
                    Assert.AreEqual("ART-02", ((PartyOrderPosition[])detail.DataSource).Single().ArticleNumber);
                    master.FocusedRowHandle = 0;
                    Assert.AreEqual("ART-01", ((PartyOrderPosition[])detail.DataSource).Single().ArticleNumber);
                }
                else Assert.IsEmpty((PartyOrderPosition[])detail.DataSource);
                using var bitmap = new Bitmap(page.Width, page.Height);
                page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, page.Size));
                bitmap.Save(Path.Combine(output, $"orders-{width}-{source.Orders.Length}.png"));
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

    private sealed class TestOrderSource(ImmutableArray<PartyOrder> orders) : IPartyOrderSource
    {
        internal ImmutableArray<PartyOrder> Orders { get; } = orders;
        internal (PartyKey Party, DateOnly From, DateOnly Before) LastRequest { get; private set; }

        public Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastRequest = (party, from, before);
            return Task.FromResult(Orders);
        }
    }
}
