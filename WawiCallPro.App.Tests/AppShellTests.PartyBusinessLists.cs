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
    public Task PurchasesDistinguishSourceUnavailableEmptyAndFilledInBackground() => RunStaAsync(async () =>
    {
        var party = new PartyKey(new(LexwareProductLine.Pro, "view-fixture", "1"), PartyKind.Supplier, "1");
        var today = new DateOnly(2026, 12, 1);
        var populated = new PurchasesFixture(new([new("E-1", today, PartyPurchaseKind.Invoice, null)]));
        await CheckBusinessListAsync("purchases-filled", () => PartyBusinessViews.CreatePurchasesAsync(populated, party, today, default),
            1, "01.12.2025", "Eingangsrechnung");
        await CheckBusinessListAsync("purchases-empty", () => PartyBusinessViews.CreatePurchasesAsync(new PurchasesFixture(new([])), party, today, default),
            0, "Keine Einkaufsbelege im Zeitraum");
        await CheckBusinessListAsync("purchases-unavailable", () => PartyBusinessViews.CreatePurchasesAsync(null, party, today, default),
            0, "stellt keine Einkaufsbelege bereit");
    });

    private static async Task CheckBusinessListAsync(string name, Func<Task<IPluginViewLease>> open, int count,
        string message, string? firstType = null)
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

    private sealed class PurchasesFixture(PartyBusinessList<PartyPurchase> result) : IPartyPurchaseSource
    {
        public Task<PartyBusinessList<PartyPurchase>> ReadPurchasesAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token) =>
            Task.FromResult(result);
    }
}
