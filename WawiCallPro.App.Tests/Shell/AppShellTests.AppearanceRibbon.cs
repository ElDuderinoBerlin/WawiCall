using System.Reflection;
using DevExpress.LookAndFeel;
using DevExpress.Utils;
using DevExpress.Utils.Colors;
using DevExpress.Utils.Drawing.Helpers;
using DevExpress.XtraBars;
using DevExpress.XtraBars.Navigation;
using DevExpress.XtraBars.Ribbon;
using DevExpress.XtraEditors;
using Microsoft.Win32;
using WawiCallPro.App.Diagnostics;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task AppearanceRibbonRestoresAccentColorsAndRendersWithBothSkins() => WithWorkspace(async (workspace, _, _) =>
    {
        AppUiStartup.Apply();
        var key = @"Software\WawiCallPro.Tests\Appearance\" + Guid.NewGuid().ToString("N");
        var state = new AppUiState(workspace.Application, new(false), key);
        var look = UserLookAndFeel.Default;
        var originalSkin = look.ActiveSkinName;
        var originalPalette = look.ActiveSvgPaletteName;
        var originalFont = WindowsFormsSettings.DefaultFont;
        var originalAppearanceFont = AppearanceObject.DefaultFont;
        var originalTracking = WindowsFormsSettings.TrackWindowsAccentColor;
        var originalAppMode = WindowsFormsSettings.TrackWindowsAppMode;
        var originalAccent = WindowsFormsSettings.GetAccentColor();
        var originalSecondAccent = WindowsFormsSettings.GetAccentColor2();
        var primary = Color.FromArgb(156, 71, 186);
        var secondary = Color.FromArgb(64, 151, 138);
        try
        {
            WindowsFormsSettings.TrackWindowsAppMode = DefaultBoolean.False;
            WindowsFormsSettings.TrackWindowsAccentColor = DefaultBoolean.False;
            look.SetSkinStyle("The Bezier", "Twenty Gold");
            WindowsFormsSettings.SetAccentColor(primary);
            WindowsFormsSettings.SetAccentColor2(secondary);

            using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, state);
            form.PrepareForBackgroundRun();
            state.Save(form);
            WindowsFormsSettings.SetAccentColor(Color.Empty);
            WindowsFormsSettings.SetAccentColor2(Color.Empty);
            form.Show();
            CreateHandles(form);
            Assert.AreEqual(primary.ToArgb(), WindowsFormsSettings.GetAccentColor().ToArgb());
            Assert.AreEqual(secondary.ToArgb(), WindowsFormsSettings.GetAccentColor2().ToArgb());

            var track = Field<BarCheckItem>(form, "windowsAccentItem");
            var original = Field<BarCheckItem>(form, "originalPaletteItem");
            var firstCustom = Field<BarButtonItem>(form, "customAccentItem");
            var secondCustom = Field<BarButtonItem>(form, "customAccent2Item");
            Assert.IsNotNull(firstCustom.DropDownControl);
            Assert.IsNotNull(secondCustom.DropDownControl);
            var appMode = Field<BarCheckItem>(form, "windowsAppModeItem");
            appMode.PerformClick();
            Assert.AreEqual(DefaultBoolean.True, WindowsFormsSettings.TrackWindowsAppMode);
            appMode.PerformClick();
            Assert.AreEqual(DefaultBoolean.False, WindowsFormsSettings.TrackWindowsAppMode);
            track.PerformClick();
            var windowsAccent = NativeMethods.GetWindowsAccentColor();
            Assert.AreEqual(DefaultBoolean.True, WindowsFormsSettings.TrackWindowsAccentColor);
            Assert.AreEqual(windowsAccent.ToArgb(), WindowsFormsSettings.GetAccentColor().ToArgb());
            Assert.IsTrue(WindowsFormsSettings.GetAccentColor2().IsEmpty);
            var windowsPaletteColor = ReadPaletteAccent();
            Assert.IsFalse(windowsPaletteColor.IsEmpty);
            state.Save(form);
            WindowsFormsSettings.TrackWindowsAccentColor = DefaultBoolean.False;
            WindowsFormsSettings.SetAccentColor(Color.Empty);
            state.RestoreAppearance();
            Assert.AreEqual(DefaultBoolean.True, WindowsFormsSettings.TrackWindowsAccentColor);
            Assert.AreEqual(windowsAccent.ToArgb(), WindowsFormsSettings.GetAccentColor().ToArgb());

            var gallery = ((GalleryDropDown)firstCustom.DropDownControl).Gallery;
            var swatch = gallery.Groups[0].Items.Cast<GalleryItem>().First(item => item.Tag is Color color && color != windowsAccent);
            // Run the gallery's normal click dispatch without putting a popup on the user's desktop.
            gallery.GetType().GetMethod("OnItemClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(gallery, [null, gallery, swatch]);
            Assert.AreEqual(((Color)swatch.Tag).ToArgb(), WindowsFormsSettings.GetAccentColor().ToArgb());
            Assert.AreEqual(DefaultBoolean.False, WindowsFormsSettings.TrackWindowsAccentColor);
            Assert.AreNotEqual(windowsPaletteColor.ToArgb(), ReadPaletteAccent().ToArgb());
            original.PerformClick();
            Assert.IsFalse(track.Checked);
            Assert.IsTrue(WindowsFormsSettings.GetAccentColor().IsEmpty);
            Assert.IsTrue(WindowsFormsSettings.GetAccentColor2().IsEmpty);

            using (var callHost = new XtraForm { ClientSize = new Size(640, 380), ShowInTaskbar = false, Opacity = 0 })
            using (var callPage = new CallDetailsPage { Dock = DockStyle.Fill })
            {
                callHost.Controls.Add(callPage);
                callHost.Show();
                var buttons = Field<Dictionary<NavigationPage, CheckButton>>(callPage, "_viewButtons");
                var master = Field<NavigationPage>(callPage, "masterTab");
                var notes = Field<NavigationPage>(callPage, "notesTab");
                var callOutput = Path.Combine(RenderOutput(), "call-accent");
                Directory.CreateDirectory(callOutput);
                look.SetSkinStyle("The Bezier");
                var darkMagenta = Color.FromArgb(128, 0, 160);
                WindowsFormsSettings.SetAccentColor(darkMagenta);
                Application.DoEvents();
                var navigation = Field<AccordionControl>(form, "navigation");
                var home = Field<AccordionControlElement>(form, "homeNav");
                var homeView = ((AccordionControlViewInfo)navigation.GetViewInfo()).ElementsInfo.Single(info => info.Element == home);
                using (var navShot = new Bitmap(navigation.Width, navigation.Height))
                {
                    navigation.DrawToBitmap(navShot, navigation.ClientRectangle);
                    var renderedAccent = navShot.GetPixel(homeView.HeaderBounds.Right - navigation.LogicalToDeviceUnits(8),
                        homeView.HeaderBounds.Top + homeView.HeaderBounds.Height / 2);
                    Assert.AreNotEqual(darkMagenta.ToArgb(), renderedAccent.ToArgb());
                    Assert.AreEqual(ReadPaletteAccent().ToArgb(), renderedAccent.ToArgb());
                    AssertSelection(master, notes, renderedAccent);
                }
                using (var picture = UiAudit.Capture(callHost))
                    picture.Save(Path.Combine(callOutput, "custom-accent-bezier.png"));
                WindowsFormsSettings.SetAccentColor(Color.Empty);
                look.SetSkinStyle("Basic", "Blue Dark");
                AssertSelection(master, notes, ReadPaletteAccent());
                WindowsFormsSettings.SetAccentColor(Color.DeepPink);
                Application.DoEvents();
                AssertSelection(master, notes, ReadPaletteAccent());
                using (var picture = UiAudit.Capture(callHost))
                    picture.Save(Path.Combine(callOutput, "custom-accent-dark.png"));

                callPage.ChooseCallView(notes);
                AssertSelection(notes, master, ReadPaletteAccent());
                WindowsFormsSettings.SetAccentColor(Color.Empty);
                look.SetSkinStyle("Office 2019 Black");
                AssertSelection(notes, master, ReadPaletteAccent());

                void AssertSelection(NavigationPage selected, NavigationPage inactive, Color accent)
                {
                    Assert.IsFalse(accent.IsEmpty);
                    Assert.IsTrue(buttons[selected].Checked);
                    Assert.AreEqual(accent, buttons[selected].Appearance.ForeColor);
                    Assert.AreEqual(accent, buttons[selected].AppearancePressed.ForeColor);
                    Assert.IsFalse(buttons[inactive].Checked);
                    Assert.IsTrue(buttons[inactive].Appearance.ForeColor.IsEmpty);
                    Assert.IsTrue(buttons[inactive].AppearancePressed.ForeColor.IsEmpty);
                }
            }

            var ribbon = Field<RibbonControl>(form, "ribbon");
            ribbon.SelectedPage = Field<RibbonPage>(form, "settingsRibbon");
            var output = Path.Combine(RenderOutput(), "appearance-ribbon");
            Directory.CreateDirectory(output);
            foreach (var (skin, width, fontSize, scale) in new[]
            {
                ("The Bezier", 1500, 10F, 1F),
                ("Office 2019 Black", 1000, 16F, 1F),
                ("Basic", 1250, 10F, 1.5F)
            })
            {
                if (skin == "Basic") look.SetSkinStyle(skin, "Blue Dark");
                else look.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = form.Font = font;
                form.ClientSize = new Size(width, 680);
                if (scale != 1F) form.Scale(new SizeF(scale, scale));
                form.PerformLayout();
                Application.DoEvents();
                using var image = UiAudit.Capture(form);
                image.Save(Path.Combine(output, $"appearance-{width}.png"));
            }
            await form.PrepareToCloseAsync();
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = originalFont;
            AppearanceObject.DefaultFont = originalAppearanceFont;
            WindowsFormsSettings.TrackWindowsAppMode = originalAppMode;
            WindowsFormsSettings.TrackWindowsAccentColor = originalTracking;
            if (string.IsNullOrEmpty(originalPalette)) look.SetSkinStyle(originalSkin);
            else look.SetSkinStyle(originalSkin, originalPalette);
            WindowsFormsSettings.SetAccentColor(originalAccent);
            WindowsFormsSettings.SetAccentColor2(originalSecondAccent);
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }

        Color ReadPaletteAccent() => DXSkinColorHelper.GetDXSkinColor(DXSkinColors.FillColors.Primary,
            look.ActiveSkinName, look.ActiveSvgPaletteName);
    });
}
