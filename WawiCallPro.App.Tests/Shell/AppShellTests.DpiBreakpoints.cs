using System.Drawing.Imaging;
using System.Reflection;
using DevExpress.LookAndFeel;
using DevExpress.Utils;
using DevExpress.XtraBars.Navigation;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using DevExpress.XtraEditors;
using WawiCallPro.App.Diagnostics;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task ConversationViewRailReflowsWithoutLosingSelectionFocusOrDraft() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        plugin.ViewDescriptors = PartyBusinessViews.Descriptors.Select(view => view with { IsPlaceholder = false })
            .Append(new PluginViewDescriptor("subscriptions", "Abo-Vorlagen")).ToArray();
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var party = decision.Groups[0].Candidates.Single(candidate => candidate.Party.Kind == PartyKind.Customer).Party;
        var look = UserLookAndFeel.Default;
        var oldSkin = look.ActiveSkinName;
        var oldPalette = look.ActiveSvgPaletteName;
        var oldFont = WindowsFormsSettings.DefaultFont;
        var oldAppearance = AppearanceObject.DefaultFont;
        using var regular = new Font("Segoe UI", 10F);
        using var large = new Font("Segoe UI", 16F);
        try
        {
            look.SetSkinStyle("The Bezier");
            WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = regular;
            using var host = new FrmCallerLookup { Font = regular };
            host.PrepareForBackgroundRun();
            foreach (Control child in host.Controls.Cast<Control>().ToArray()) child.Dispose();
            host.MinimumSize = Size.Empty;
            using var page = new CallDetailsPage { Dock = DockStyle.Fill };
            host.Controls.Add(page);
            host.ClientSize = new Size(1400, 700);
            host.Show();
            page.Bind(workspace, await CreateWorkspaceCallAsync(services));
            await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, party), default);
            await page.PendingLoads;

            var frame = Field<NavigationFrame>(page, "tabs");
            var rail = Field<TableLayoutPanel>(page, "viewButtons");
            var navigation = Field<PanelControl>(page, "viewNavigation");
            var buttons = Field<Dictionary<NavigationPage, CheckButton>>(page, "_viewButtons");
            var notes = Field<NavigationPage>(page, "notesTab");
            page.ChooseCallView(notes);
            const string text = "Ein Entwurf während des Ansichtswechsels";
            var draft = Field<MemoEdit>(Field<CallNotesPanel>(page, "notesPanel"), "draftEdit");
            draft.Text = text;
            draft.Select(4, 7);
            Application.DoEvents();
            var original = VisibleRailButtons();
            var originalSizes = original.Select(button => button.Size).ToArray();
            var expectedCaptions = new[] { "Stammdaten", "Aufträge", "Top-Artikel", "Offene Posten", "Zahlungsverhalten",
                "Umsatzentwicklung", "Projekte", "Notizen", "E-Mails" };
            Assert.AreEqual(1, VisibleRailRows().Length);
            CollectionAssert.AreEqual(expectedCaptions, original.Select(button => button.Text).ToArray());
            var railInset = host.ClientSize.Width - rail.ClientSize.Width;
            var totalWidth = original.Sum(button => button.Width + button.Margin.Horizontal);
            host.ClientSize = new Size(railInset + totalWidth - 1, 700);
            Application.DoEvents();
            Assert.HasCount(2, VisibleRailRows());
            Assert.AreSame(original[0].Parent, buttons[notes].Parent);
            Assert.AreNotSame(buttons[notes].Parent, original[^1].Parent);
            host.ClientSize = new Size(railInset + totalWidth, 700);
            Application.DoEvents();
            Assert.HasCount(1, VisibleRailRows());

            var sendKey = typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!;
            sendKey.Invoke(original[^3], [new KeyEventArgs(Keys.Right)]);
            Assert.AreSame(notes, frame.SelectedPage);
            sendKey.Invoke(buttons[notes], [new KeyEventArgs(Keys.Right)]);
            Assert.AreSame(original[^1].Tag, frame.SelectedPage);
            sendKey.Invoke(original[^1], [new KeyEventArgs(Keys.Left)]);
            Assert.AreSame(notes, frame.SelectedPage);
            draft.Select(4, 7);
            var focus = original[^1];
            page.ActiveControl = focus;
            focus.Focus();
            Assert.AreSame(focus, page.ActiveControl);
            var initialRow = focus.Parent;
            var output = Path.Combine(RenderOutput(), "call-view-reflow");
            Directory.CreateDirectory(output);

            host.ClientSize = new Size(480, 700);
            CheckLayout("narrow", 2);
            Assert.AreNotSame(initialRow, focus.Parent, "Der fokussierte Button muss in eine andere Zeile wechseln.");
            WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = host.Font = large;
            host.ClientSize = new Size(480, 700);
            CheckLayout("large-font", 2);
            look.SetSkinStyle("Office 2019 Black");
            CheckLayout("dark", 2);

            var notifyDpi = typeof(Control).GetMethod("OnDpiChangedAfterParent", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var currentScale = 1F;
            foreach (var scale in new[] { 1.25F, 1.5F, 2F, 1F })
            {
                var change = scale / currentScale;
                host.Scale(new SizeF(change, change));
                currentScale = scale;
                host.ClientSize = new Size((int)(480 * scale), (int)(700 * scale));
                foreach (var button in buttons.Values) notifyDpi.Invoke(button, [EventArgs.Empty]);
                notifyDpi.Invoke(page, [EventArgs.Empty]);
                CheckLayout($"scale-{(int)(scale * 100)}", 2);
            }

            // Reflow must also leave focus in the editor when no navigation button is focused.
            draft.Focus();
            draft.Select(4, 7);
            Assert.IsTrue(draft.ContainsFocus);
            look.SetSkinStyle("The Bezier");
            WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = host.Font = regular;
            host.ClientSize = new Size(1400, 700);
            CheckLayout("wide-again", 1, checkNavigationFocus: false);
            CollectionAssert.AreEqual(originalSizes, original.Select(button => button.Size).ToArray());
            Assert.IsTrue(draft.ContainsFocus);
            Assert.AreEqual(4, draft.SelectionStart);
            Assert.AreEqual(7, draft.SelectionLength);

            focus.Focus();
            var rowChanges = 0;
            focus.ParentChanged += (_, _) => { if (focus.Parent is not null) rowChanges++; };
            host.ClientSize = new Size(480, 700);
            WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = host.Font = large;
            look.SetSkinStyle("Office 2019 Black");
            host.ClientSize = new Size(480, 700);
            CheckLayout("combined-change", 2);
            Assert.AreEqual(1, rowChanges, "Die Leiste soll erst mit den endgültigen Größen umgebrochen werden.");

            var snapshot = await workspace.Settings.LoadAsync();
            await workspace.Settings.SaveAsync(snapshot.Options with
            {
                User = snapshot.Options.User with { ShowSubscriptionTemplates = true }
            }, snapshot);
            var master = Field<NavigationPage>(page, "masterTab");
            page.ChooseCallView(master);
            Field<SimpleButton>(page, "reloadButton").PerformClick();
            await page.PendingLoads;
            Application.DoEvents();
            CollectionAssert.AreEqual(expectedCaptions.Take(2).Append("Abo-Vorlagen").Concat(expectedCaptions.Skip(2)).ToArray(),
                VisibleRailButtons().Select(button => button.Text).ToArray());
            Assert.AreSame(buttons[master], VisibleRailButtons().Single(button => button.Checked));
            await page.StopAsync();

            TableLayoutPanel[] VisibleRailRows() => rail.Controls.OfType<TableLayoutPanel>().Where(row => row.Visible)
                .OrderBy(row => row.TabIndex).ToArray();
            CheckButton[] VisibleRailButtons() => VisibleRailRows().SelectMany(row => row.Controls.OfType<CheckButton>()
                .Where(button => button.Visible).OrderBy(button => button.TabIndex)).ToArray();
            void CheckLayout(string stage, int minimumRows, bool checkNavigationFocus = true)
            {
                Application.DoEvents();
                var rows = VisibleRailRows();
                Assert.IsGreaterThanOrEqualTo(minimumRows, rows.Length, stage);
                if (minimumRows == 1) Assert.HasCount(1, rows, stage);
                CollectionAssert.AreEqual(original, VisibleRailButtons(), stage);
                Assert.AreSame(notes, frame.SelectedPage, stage);
                Assert.AreSame(buttons[notes], VisibleRailButtons().Single(button => button.Checked), stage);
                Assert.AreEqual(text, draft.Text, stage);
                Assert.AreEqual(text, page.Notes.Draft, stage);
                if (checkNavigationFocus)
                {
                    Assert.AreSame(focus, page.ActiveControl, stage);
                    Assert.IsTrue(focus.Focused, stage);
                }
                foreach (var button in original)
                {
                    var bounds = rail.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));
                    Assert.IsTrue(rail.ClientRectangle.Contains(bounds), $"{stage} · {button.Text} liegt bei {bounds} außerhalb von {rail.ClientRectangle}.");
                }
                var gap = rail.LogicalToDeviceUnits(4);
                foreach (var row in rows)
                {
                    var entries = row.Controls.OfType<CheckButton>().Where(button => button.Visible)
                        .OrderBy(button => button.Left).ToArray();
                    Assert.AreEqual(0, entries[0].Left, stage);
                    foreach (var (left, right) in entries.Zip(entries.Skip(1)))
                        Assert.AreEqual(gap, right.Left - left.Right, $"{stage} · {left.Text} / {right.Text}");
                }
                foreach (var (upper, lower) in rows.Zip(rows.Skip(1)))
                    Assert.AreEqual(gap, lower.Top - upper.Bottom + upper.Controls.OfType<CheckButton>()
                        .Max(button => button.Margin.Bottom), stage);
                var frameTop = frame.PointToScreen(Point.Empty).Y;
                var navigationBottom = navigation.PointToScreen(new Point(0, navigation.Height)).Y;
                Assert.IsTrue(frameTop >= navigationBottom, stage);
                if (stage is "large-font" or "dark" or "wide-again" or "scale-200")
                {
                    using var picture = UiAudit.Capture(host);
                    picture.Save(Path.Combine(output, $"rail-{stage}.png"), ImageFormat.Png);
                }
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            AppearanceObject.DefaultFont = oldAppearance;
            if (string.IsNullOrEmpty(oldPalette)) look.SetSkinStyle(oldSkin);
            else look.SetSkinStyle(oldSkin, oldPalette);
        }
    });

    [TestMethod]
    public Task DynamicallyAddedPluginButtonsUseTheHostNativeHeightAndInsets() => RunStaAsync(() =>
    {
        using var pluginView = new Panel();
        UiButtonSizing.Attach(pluginView, useNativeHeight: true);
        using var actions = new TableLayoutPanel { ColumnCount = 2 };
        pluginView.Controls.Add(actions);
        using var save = new SimpleButton { Text = "Änderungen speichern" };
        using var cancel = new SimpleButton { Text = "Abbrechen" };
        actions.Controls.Add(save, 0, 0);
        actions.Controls.Add(cancel, 1, 0);

        Assert.AreEqual(save.Size, cancel.Size);
        var initialWidth = save.Width;
        using var larger = new Font("Segoe UI", 18F);
        save.Font = cancel.Font = larger;
        Assert.AreEqual(save.Size, cancel.Size);
        Assert.IsGreaterThan(initialWidth, save.Width);
        Assert.AreEqual(Math.Max(save.CalcBestSize().Height, TextRenderer.MeasureText(save.Text, save.Font).Height), save.Height);
        Assert.AreEqual(save.LogicalToDeviceUnits(12), save.Padding.Left);
        Assert.AreEqual(cancel.LogicalToDeviceUnits(12), cancel.Padding.Right);
        return Task.CompletedTask;
    });

    [TestMethod]
    [DataRow(96)]
    [DataRow(120)]
    [DataRow(144)]
    [DataRow(192)]
    public void ResponsiveBreakpointsUseLogicalWidthAndHeightAtEachDpi(int dpi)
    {
        foreach (var font in new[] { 9F, 10F, 16F, 24F })
        foreach (var breakpoint in new[] { 800, 1000 })
        {
            var expected = (int)Math.Ceiling(breakpoint * font / 10d * dpi / 96d);
            Assert.AreEqual(expected, DpiLayoutMetrics.FontThreshold(breakpoint, font, dpi));
            foreach (var logicalWidth in new[] { 600, 800, 1000, 1600, 2500 })
                Assert.AreEqual(logicalWidth < breakpoint * font / 10d,
                    logicalWidth * dpi / 96 < DpiLayoutMetrics.FontThreshold(breakpoint, font, dpi));
        }
        foreach (var height in new[] { 600, 899, 900, 1080 })
        {
            Assert.AreEqual(height < 900, DpiLayoutMetrics.MinimizeRibbon(height * dpi / 96, 16F, dpi));
            Assert.IsFalse(DpiLayoutMetrics.MinimizeRibbon(height * dpi / 96, 9F, dpi));
        }
    }

    [TestMethod]
    public Task DashboardReflowsOnFontChangeWithoutReplacingControls() => RunStaAsync(() =>
    {
        AppUiStartup.Apply();
        using var dashboard = new HomeDashboard();
        dashboard.Size = new Size(dashboard.LogicalToDeviceUnits(1400), dashboard.LogicalToDeviceUnits(900));
        var cards = Field<TableLayoutPanel>(dashboard, "cards");
        var body = Field<TableLayoutPanel>(dashboard, "body");
        var database = Field<DevExpress.XtraEditors.LabelControl>(dashboard, "databaseValue");
        database.Text = "Erhaltener Datenbankstatus";
        using var regular = new Font("Segoe UI", 10F);
        dashboard.Font = regular;
        // Font autoscaling also resizes the control; hold the available viewport constant.
        dashboard.Size = new Size(dashboard.LogicalToDeviceUnits(1400), dashboard.LogicalToDeviceUnits(900));
        Assert.AreEqual(1, body.RowCount); Assert.AreEqual(2, cards.ColumnCount);
        using var large = new Font("Segoe UI", 24F);
        dashboard.Font = large;
        dashboard.Size = new Size(dashboard.LogicalToDeviceUnits(1400), dashboard.LogicalToDeviceUnits(900));
        Assert.AreEqual(2, body.RowCount); Assert.AreEqual(1, cards.ColumnCount);
        Assert.AreSame(database, Field<DevExpress.XtraEditors.LabelControl>(dashboard, "databaseValue"));
        Assert.AreEqual("Erhaltener Datenbankstatus", database.Text);
        Assert.IsFalse(dashboard.Visible && dashboard.IsHandleCreated);
        return Task.CompletedTask;
    });
}
