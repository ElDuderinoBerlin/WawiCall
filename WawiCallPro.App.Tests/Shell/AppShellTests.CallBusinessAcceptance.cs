using System.Collections.Immutable;
using DevExpress.XtraTab;
using DevExpress.XtraBars.Navigation;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraGrid.Views.Grid.ViewInfo;
using DevExpress.XtraEditors.Controls;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task CustomerTagVisibilityKeepsTheEditorAndItsDraft() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var key = decision.Groups[0].Candidates.First(candidate => candidate.Party.Kind == PartyKind.Customer).Party;
        var customer = new Party { Key = key, DisplayName = "Testkunde" };
        var tagWrites = 0;
        var section = new PartyRecordSection("Tags", [])
        {
            Tags = new([new(1, "Neukunde", null)], new HashSet<int> { 1 }, [],
                (_, _) => { tagWrites++; return Task.CompletedTask; }, (_, _, _) => throw new InvalidOperationException())
        };
        plugin.ViewDescriptors = [new("master-data", "Stammdaten") { ProvidesPartyRecordView = true }];
        plugin.CreateAsync = (_, party, _) => Task.FromResult(PartyBusinessViews.CreatePartyRecord(party, [customer], [section]));
        var selection = workspace.CallerDecisions.Choose(decision, key);

        using var host = new FrmCallerLookup();
        host.PrepareForBackgroundRun();
        host.Controls.Clear();
        using var page = new CallDetailsPage { Dock = DockStyle.Fill };
        host.Controls.Add(page);
        page.Bind(workspace, await CreateWorkspaceCallAsync(services));
        host.Show();
        await page.AcceptAsync(selection, default);
        await page.PendingLoads;
        var tokens = page.Controls.Find("tagsEdit", true).OfType<TokenEdit>().Single();
        var draft = page.Controls.Find("nameEdit", true).OfType<TextEdit>().Single();
        var record = Field<TableLayoutPanel>(page, "recordHost").Controls.OfType<PartyRecordPage>().Single();
        var sections = Field<TableLayoutPanel>(record, "details").Controls.OfType<CollapsibleSection>();
        var title = sections.Single(item => item.Caption == "Tags");
        Assert.IsTrue(tokens.Visible && title.Visible);
        draft.Text = "Tag-Entwurf";
        Assert.IsTrue(page.HasUnsavedChanges);
        title.Expanded = false;
        Assert.IsFalse(tokens.Visible);
        title.Expanded = true;
        Assert.IsTrue(tokens.Visible);
        Assert.AreEqual("Tag-Entwurf", draft.Text);
        var partner = sections.Single(item => item.Caption == "Geschäftspartner");
        partner.Expanded = false;
        Assert.IsFalse(partner.Content.Visible);
        Assert.IsTrue(title.Content.Visible);
        partner.Expanded = true;
        Assert.IsTrue(partner.Content.Visible);

        using var settings = new FrmSettings(workspace);
        settings.PrepareForBackgroundRun();
        await settings.PrepareAsync();
        var settingsPage = Field<SettingsPage>(settings, "settingsPage");
        var showTags = Field<CheckEdit>(settingsPage, "customerTagsEdit");
        Assert.IsTrue(showTags.Checked);
        showTags.Checked = false;
        await settingsPage.SaveAsync(default);
        settingsPage.Apply(await workspace.Settings.LoadAsync());
        Assert.IsFalse(showTags.Checked);
        page.RefreshTagVisibility();
        Assert.IsFalse(tokens.Visible || title.Visible);
        Assert.IsTrue(page.HasUnsavedChanges);

        using var second = new CallDetailsPage { Dock = DockStyle.Fill };
        host.Controls.Add(second);
        second.Bind(workspace, await CreateWorkspaceCallAsync(services));
        await second.AcceptAsync(selection, default);
        await second.PendingLoads;
        var secondTokens = second.Controls.Find("tagsEdit", true).OfType<TokenEdit>().Single();
        Assert.IsFalse(secondTokens.Visible);
        showTags.Checked = true;
        await settingsPage.SaveAsync(default);
        page.RefreshTagVisibility();
        second.RefreshTagVisibility();
        Assert.IsTrue(tokens.Visible && title.Visible && secondTokens.Visible);
        Assert.AreEqual("Tag-Entwurf", draft.Text);
        Assert.AreEqual(0, tagWrites);
        await settings.StopAsync();
        await page.StopAsync();
        await second.StopAsync();
    });

    [TestMethod]
    [DataRow(550, 15F, 1F, "Office 2019 Black")]
    [DataRow(550, 15F, 1.5F, "Office 2019 Black")]
    [DataRow(1020, 10F, 1F, "The Bezier")]
    public Task RecordTagsShowAssignedChipsAndCreateAndSaveInline(int width, float fontSize, float scale, string skin) => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var look = DevExpress.LookAndFeel.UserLookAndFeel.Default;
        var oldSkin = look.ActiveSkinName;
        var oldPalette = look.ActiveSvgPaletteName;
        var oldFont = WindowsFormsSettings.DefaultFont;
        using var font = new Font("Segoe UI", fontSize);
        try
        {
            look.SetSkinStyle(skin);
            WindowsFormsSettings.DefaultFont = font;
            var company = new WawiCallPro.Interfaces.Companies.CompanyKey(
                WawiCallPro.Interfaces.Companies.LexwareProductLine.Pro, "fixture", "1");
            var owner = new Party { Key = new(company, PartyKind.Customer, "1"), DisplayName = "Testkunde" };
            IReadOnlySet<int> saved = new HashSet<int> { 2, 3 };
            var created = "";
            var createdColorId = 0;
            var section = new PartyRecordSection("Tags", [])
            {
                Tags = new([new(1, "Katalogeintrag", null), new(2, "Neukunde", "#049991"), new(3, "Rahmenvertrag", "#F49E09")],
                    saved, [new(10, "#F49E09"), new(20, "#B52E40")],
                    (ids, _) => { saved = ids; return Task.CompletedTask; },
                    (name, colorId, _) =>
                    {
                        created = name;
                        createdColorId = colorId;
                        return Task.FromResult(new PartyRecordTag(4, name, "#B52E40"));
                    })
            };
            using var lease = PartyBusinessViews.CreatePartyRecord(owner.Key, [owner], [section]);
            var page = (PartyRecordPage)lease.View;
            page.GuardWrites(() => true);
            using var host = new FrmCallerLookup { ClientSize = new Size(width, 420), Font = font };
            host.PrepareForBackgroundRun();
            host.Controls.Clear();
            page.Dock = DockStyle.Fill;
            host.Controls.Add(page);
            host.Show();
            if (scale != 1F) host.Scale(new SizeF(scale, scale));
            var edit = page.Controls.Find("tagsEdit", true).OfType<TokenEdit>().Single();
            int[] Selection() => edit.SelectedItems.Cast<TokenEditToken>().Select(token => (int)token.Value).Order().ToArray();
            CollectionAssert.AreEqual(new[] { 2, 3 }, Selection());
            Assert.AreEqual(3, edit.Properties.Tokens.Count);
            Assert.IsFalse(page.Controls.Find("tagsEdit", true).Single().Bounds.IsEmpty);
            if (width > 900) Assert.IsLessThan(width / 2, edit.Width);
            edit.RemoveItem(2);
            edit.SelectItem(1);
            var cancel = page.Controls.Find("cancelButton", true).OfType<SimpleButton>().Single();
            Assert.IsTrue(cancel.Visible && cancel.Enabled);
            cancel.PerformClick();
            CollectionAssert.AreEqual(new[] { 2, 3 }, Selection());

            var name = page.Controls.Find("nameEdit", true).OfType<TextEdit>().Single();
            var color = page.Controls.Find("colorEdit", true).OfType<ImageComboBoxEdit>().Single();
            var create = page.Controls.Find("createButton", true).OfType<SimpleButton>().Single();
            Assert.AreEqual(0, color.EditValue);
            Assert.AreEqual(3, color.Properties.Items.Count);
            color.EditValue = 20;
            Assert.IsTrue(color.Left >= name.Right && create.Left >= color.Right);
            Assert.IsTrue(create.Right <= color.Parent!.ClientSize.Width);
            name.Text = "  Neu im Gespräch  ";
            create.PerformClick();
            await WaitForDialStateAsync(() => Selection().Contains(4));
            Assert.AreEqual("Neu im Gespräch", created);
            Assert.AreEqual(20, createdColorId);
            Assert.AreEqual(0, color.EditValue);
            color.EditValue = 10;
            cancel.PerformClick();
            Assert.AreEqual(0, color.EditValue);
            edit.SelectItem(4);
            CollectionAssert.AreEqual(new[] { 2, 3 }, saved.Order().ToArray());
            edit.RemoveItem(3);
            page.Controls.Find("saveButton", true).OfType<SimpleButton>().Single().PerformClick();
            await WaitForDialStateAsync(() => saved.Contains(4));
            CollectionAssert.AreEqual(new[] { 2, 4 }, saved.Order().ToArray());
            var output = Path.Combine(RenderOutput(), "record-tags");
            Directory.CreateDirectory(output);
            color.EditValue = 20;
            using var picture = WawiCallPro.App.Diagnostics.UiAudit.Capture(host);
            picture.Save(Path.Combine(output, $"tag-chips-{width}-{scale:0.0}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            if (string.IsNullOrEmpty(oldPalette)) look.SetSkinStyle(oldSkin);
            else look.SetSkinStyle(oldSkin, oldPalette);
        }
    });

    [TestMethod]
    public Task PluginRecordShowsAddressesAndContactsWithReadOnlyLabels() => RunStaAsync(async () =>
    {
        var company = new WawiCallPro.Interfaces.Companies.CompanyKey(
            WawiCallPro.Interfaces.Companies.LexwareProductLine.Pro, "fixture", "1");
        var key = new PartyKey(company, PartyKind.Customer, "1");
        var owner = new Party
        {
            Key = key, DisplayName = "Musterkunde", Number = "10001",
            Addresses =
            [
                new() { ExternalId = "billing", Kind = AddressKind.Billing, Street = "Musterstraße", HouseNumber = "1" },
                new() { ExternalId = "shipping", Kind = AddressKind.Shipping, Street = "Lieferweg", HouseNumber = "2" },
                new() { ExternalId = "additional", Kind = AddressKind.Additional, Street = "Nebenweg", HouseNumber = "3" }
            ]
        };
        var person = new Party
        {
            Key = new(company, PartyKind.CustomerContact, "34", "1"), DisplayName = "Musterkontakt",
            Email = "kontakt@example.invalid"
        };
        using var lease = PartyBusinessViews.CreatePartyRecord(person.Key, [owner, person]);
        var view = (PartyRecordPage)lease.View;
        var sections = Field<TableLayoutPanel>(view, "details").Controls.OfType<CollapsibleSection>();
        CollapsibleSection Section(string title) => sections.Single(item => item.Caption == title);
        TableLayoutPanel Editor(string title) => Section(title).Content.Controls.OfType<TableLayoutPanel>()
            .Single().Controls.OfType<TableLayoutPanel>().Single();
        var addresses = Section("Anschriften (3)").Content.Controls.OfType<TableLayoutPanel>().Single();
        CollectionAssert.AreEqual(new[] { "Rechnungsadresse", "Lieferadresse", "Zusatzanschrift" },
            addresses.Controls.OfType<LabelControl>().Where(label => addresses.GetColumn(label) == 0).Select(label => label.Text).ToArray());
        var contacts = Section("Kontaktpersonen (1)").Content.Controls.OfType<TableLayoutPanel>().Single();
        Assert.IsTrue(contacts.Controls.OfType<LabelControl>().Any(label => label.Text == "Kontakt im Gespräch"));
        Assert.AreEqual(person.Key, view.SelectedParty?.Key);
        view.AddSection(new("Kontakt bearbeiten",
            [new("Telefon", "030 555 100"), new("Quelle", "Lexware Pro", false), new("Test-Tag", "true", Boolean: true)],
            (_, _) => Task.CompletedTask));
        var editor = Editor("Kontakt bearbeiten");
        Assert.AreEqual("030 555 100", editor.Controls.OfType<TextEdit>().Single().Text);
        Assert.IsTrue(editor.Controls.OfType<LabelControl>().Any(label => label.Text == "Lexware Pro"));
        var tag = editor.Controls.OfType<CheckEdit>().Single();
        Assert.IsTrue(tag.Checked);
        Assert.AreEqual("", tag.Text);
        view.AddSection(new("Freifelder",
            [new("Referenz", ""), new("Freifeld 1", "Nur Anzeige", false)],
            (_, _) => Task.CompletedTask));
        var freeFields = Editor("Freifelder");
        Assert.AreEqual("Referenz", freeFields.Controls.OfType<TextEdit>().Single().AccessibleName);
        Assert.IsTrue(freeFields.Controls.OfType<LabelControl>().Any(label => label.Text == "Nur Anzeige"));
        view.AddSection(new("Rechnungsstellung",
            [new("Empfänger", "Musterkunde", false), new("Format", "XRechnung", Choices: ["XRechnung", "ZUGFeRD EN 16931"])],
            (_, _) => Task.CompletedTask));
        var invoice = Editor("Rechnungsstellung");
        var format = invoice.Controls.OfType<ComboBoxEdit>().Single();
        Assert.AreEqual("XRechnung", format.Text);
        Assert.AreEqual(DevExpress.XtraEditors.Controls.TextEditStyles.DisableTextEditor, format.Properties.TextEditStyle);
        view.AddSection(new("Zahlungsdaten",
            [new("IBAN", "DE00123456780000000000"), new("Bank", "Testbank"),
                new("Abweichender Kontoinhaber", "false", Boolean: true), new("Bankleitzahl", "12345678", false),
                new("Umsatzsteuer-Identifikationsnummer des abweichenden Rechnungsempfängers", "Nur Anzeige", false)],
            (_, _) => Task.CompletedTask));
        var payment = Editor("Zahlungsdaten");
        PartyRecordField[] terms =
            [new("Kondition", "Netto 10", Choices: ["Netto 10", "Netto 30"]), new("Zahlungsziel", "10 Tage", false)];
        view.GuardWrites(() => true);
        view.AddSection(new PartyRecordSection("Zahlungskonditionen", terms, (_, _) =>
        {
            terms = [terms[0] with { Value = "Netto 30" }, terms[1] with { Value = "30 Tage" }];
            return Task.CompletedTask;
        }) { SavedFields = () => terms, IsAdditional = true });
        var termSection = Editor("Zahlungskonditionen");
        var oldFont = WindowsFormsSettings.DefaultFont;
        var look = DevExpress.LookAndFeel.UserLookAndFeel.Default;
        var oldSkin = look.ActiveSkinName;
        var oldPalette = look.ActiveSvgPaletteName;
        try
        {
            await VerifyLayout(650, 15F, "Office 2019 Black");
            await VerifyLayout(930, 10F, "The Bezier");
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = oldFont;
            if (string.IsNullOrEmpty(oldPalette)) look.SetSkinStyle(oldSkin);
            else look.SetSkinStyle(oldSkin, oldPalette);
        }
        async Task VerifyLayout(int width, float fontSize, string skin)
        {
            using var font = new Font("Segoe UI", fontSize);
            WindowsFormsSettings.DefaultFont = font;
            look.SetSkinStyle(skin);
            using var host = new FrmCallerLookup { ClientSize = new Size(width, 630), Font = font };
            host.PrepareForBackgroundRun();
            host.Controls.Clear();
            view.Dock = DockStyle.Fill;
            host.Controls.Add(view);
            view.BringToFront();
            host.Show();
            host.PerformLayout();
            if (width == 650)
            {
                var header = Section("Zahlungskonditionen");
                Assert.IsFalse(termSection.Visible);
                var layout = Field<TableLayoutPanel>(view, "pageLayout");
                Assert.HasCount(1, layout.Controls);
                Assert.IsInstanceOfType<XtraScrollableControl>(layout.Controls[0]);
                var button = Field<SimpleButton>(header, "headerButton");
                Assert.AreEqual("Zugeklappt", button.AccessibleDescription);
                button.PerformClick();
                Assert.IsFalse(termSection.Visible, "Die Sektion öffnet erst nach dem Klickhandler.");
                button.PerformClick();
                await Task.Yield();
                Assert.IsFalse(termSection.Visible, "Ein zweiter Klick verwirft das ausstehende Aufklappen.");
                button.PerformClick();
                header.Expanded = false;
                await Task.Yield();
                Assert.IsFalse(termSection.Visible, "Ein programmatisch gesetzter Zustand hat Vorrang.");
                button.PerformClick();
                await Task.Yield();
                Assert.IsTrue(termSection.Visible);
                Assert.AreEqual("Aufgeklappt", button.AccessibleDescription);
                var choice = termSection.Controls.OfType<ComboBoxEdit>().Single();
                choice.Text = "Netto 30";
                button.PerformClick();
                Assert.IsFalse(termSection.Visible);
                button.PerformClick();
                await Task.Yield();
                Assert.IsTrue(termSection.Visible);
                Assert.AreEqual("Netto 30", choice.Text);
                Assert.IsTrue(addresses.Controls.OfType<LabelControl>().Any(label => label.Visible && label.Text.Contains("Lieferweg")));
                termSection.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<SimpleButton>()
                    .Single(button => button.Text == "Speichern").PerformClick();
                Assert.IsTrue(termSection.Controls.OfType<LabelControl>().Any(label => label.Text == "30 Tage"));
            }
            Assert.AreEqual(host.ClientSize.Width, view.Width);
            Assert.IsGreaterThan(500, view.Height);
            Section("Zahlungsdaten").Expanded = true;
            Application.DoEvents();
            int LeftOf(Control control) => control.PointToScreen(Point.Empty).X;
            var labels = payment.Controls.OfType<LabelControl>().Where(label => payment.GetColumn(label) == 0).ToArray();
            Assert.IsTrue(labels.All(label => LeftOf(label) == SectionTitleLeft(Section("Zahlungsdaten"))));
            var input = payment.Controls.OfType<TextEdit>().First();
            var readOnly = payment.Controls.OfType<LabelControl>().Single(label => label.Text == "12345678");
            Assert.AreEqual(LeftOf(input), LeftOf(readOnly));
            Assert.AreEqual(LeftOf(termSection.Controls.OfType<ComboBoxEdit>().Single()), LeftOf(input));
            Assert.IsGreaterThan(labels[0].Height, labels[^1].Height);
            foreach (var section in sections.Where(section => section.Expanded))
            {
                Assert.IsFalse(section.Content.AutoScroll);
                Assert.IsGreaterThanOrEqualTo(section.Content.Bottom, section.Height, $"Abschnitt {section.Caption} ist abgeschnitten.");
            }
            var folder = Path.GetFullPath(".artifacts/party-record"); Directory.CreateDirectory(folder);
            using var capture = WawiCallPro.App.Diagnostics.UiAudit.Capture(host);
            capture.Save(Path.Combine(folder, $"record-{width}.png"), System.Drawing.Imaging.ImageFormat.Png);
            host.Controls.Remove(view);
        }
    });

    private static int SectionTitleLeft(CollapsibleSection section)
    {
        var button = Field<SimpleButton>(section, "headerButton");
        var view = button.GetButtonViewInfo();
        view.CalcViewInfo();
        return button.PointToScreen(view.TextBounds.Location).X;
    }

    [TestMethod]
    [DataRow(PartyKind.Customer, true)]
    [DataRow(PartyKind.Supplier, true)]
    [DataRow(PartyKind.SupplierContact, true)]
    [DataRow(PartyKind.Customer, false)]
    [DataRow(null, true)]
    public Task CallBusinessNavigationShowsOnlyApplicableAreas(PartyKind? role, bool optionalAreas) =>
        WithWorkspace(async (workspace, services, plugin) =>
        {
            await SeedCallerCachesAsync(workspace, services);
            plugin.ViewDescriptors = optionalAreas ? PartyBusinessViews.Descriptors : [new("master-data", "Stammdaten")];
            var decision = await BuildWorkspaceDecisionAsync(workspace);
            using var host = new FrmCallerLookup();
            host.PrepareForBackgroundRun();
            using var page = new CallDetailsPage { Dock = DockStyle.Fill };
            page.Bind(workspace, await CreateWorkspaceCallAsync(services));
            host.Controls.Add(page);
            page.BringToFront();
            host.Show();

            var sections = Field<NavigationFrame>(page, "tabs");
            if (role is null)
            {
                await page.AcceptAsync(decision, default);
                Assert.HasCount(2, sections.Pages);
                Assert.IsNull(page.Context);
                Assert.Contains("Zuordnung offen", Field<LabelControl>(page, "selectionLabel").Text);
                Assert.IsTrue(Field<SimpleButton>(page, "chooseButton").Enabled);
            }
            else
            {
                var match = decision.Groups[1].Candidates.Single(candidate => candidate.Party.Kind == role);
                await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, match.Party), default);
                await page.PendingLoads;
                var buttons = sections.Pages.Cast<NavigationPage>().Where(tab => tab.PageVisible && tab.Name is not ("notesTab" or "partyMail")).ToArray();
                var expected = !optionalAreas ? new[] { "masterTab" }
                    : role == PartyKind.Customer ? new[] { "masterTab", "orders", "top-items", "projects" }
                    : new[] { "masterTab", "orders", "purchases", "top-items", "projects" };
                CollectionAssert.AreEqual(expected, buttons.Select(button => button.Name).ToArray());
                Assert.AreEqual(expected.Length - 1, plugin.Created);
                Assert.IsTrue(sections.Visible);
                Assert.AreEqual("masterTab", sections.SelectedPage.Name);
                if (optionalAreas)
                    Assert.AreEqual(role == PartyKind.Customer ? "Aufträge" : "Bestellungen", buttons[1].Caption);
                if (role == PartyKind.SupplierContact)
                    Assert.Contains(match.DisplayName, Field<LabelControl>(page, "selectionLabel").Text);
            }
            if (role is null) Assert.AreEqual(0, plugin.Created);
            await page.StopAsync();
        });

    [TestMethod]
    public Task SwitchingBusinessAreasKeepsOrderFilterAndFocusedOrder() => WithWorkspace(async (workspace, services, plugin) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var decision = await BuildWorkspaceDecisionAsync(workspace);
        var customer = decision.Groups[0].Candidates.Single(candidate => candidate.Party.Kind == PartyKind.Customer).Party;
        var today = new DateOnly(2026, 12, 3);
        var source = new AcceptanceOrders(customer, today);
        plugin.ViewDescriptors = PartyBusinessViews.Descriptors;
        plugin.CreateAsync = (id, party, token) => id switch
        {
            "orders" => PartyBusinessViews.CreateOrdersAsync(source, party, today, token),
            "top-items" => PartyBusinessViews.CreateTopArticlesAsync(source, party, today, token),
            "projects" => PartyBusinessViews.CreateProjectsAsync(new ProjectsFixture(new([])), party, today, token),
            _ => throw new InvalidOperationException(id)
        };

        using var host = new FrmCallerLookup();
        host.PrepareForBackgroundRun();
        using var page = new CallDetailsPage { Dock = DockStyle.Fill };
        page.Bind(workspace, await CreateWorkspaceCallAsync(services));
        host.Controls.Add(page);
        page.BringToFront();
        host.Show();
        await page.AcceptAsync(workspace.CallerDecisions.Choose(decision, customer), default);
        await page.PendingLoads;

        var frame = Field<NavigationFrame>(page, "tabs");
        var viewButtons = Field<Dictionary<NavigationPage, CheckButton>>(page, "_viewButtons");
        var navigation = Field<PanelControl>(page, "viewNavigation");
        var masterButton = viewButtons.Single(item => item.Key.Name == "masterTab").Value;
        var notesButton = viewButtons.Single(item => item.Key.Name == "notesTab").Value;
        Assert.AreEqual(BorderStyles.NoBorder, navigation.BorderStyle);
        Assert.AreEqual(BorderStyles.NoBorder, masterButton.ButtonStyle);
        var masterLocation = masterButton.PointToScreen(Point.Empty);
        var notesLocation = notesButton.PointToScreen(Point.Empty);
        Assert.IsTrue(notesLocation.Y > masterLocation.Y
            || notesLocation.Y == masterLocation.Y && notesLocation.X > masterLocation.X);
        var orderButton = viewButtons.Single(item => item.Key.Name == "orders").Value;
        orderButton.PerformClick();
        await page.PendingLoads;
        Assert.IsTrue(orderButton.Checked);
        var orders = (PartyOrderPage)frame.SelectedPage.Controls[0];
        var master = Field<GridView>(orders, "masterView");
        master.ActiveFilterString = "[Number] In ('A-101', 'A-102')";
        var filter = master.ActiveFilterString;
        master.FocusedRowHandle = master.LocateByValue("Number", "A-102");
        Assert.AreEqual(2, master.DataRowCount);
        Assert.AreEqual("A-102", master.GetFocusedRowCellValue("Number"));
        Assert.AreEqual(1, master.GetRelationCount(master.FocusedRowHandle));
        Assert.IsFalse(master.IsMasterRowEmptyEx(master.FocusedRowHandle, 0));
        Assert.IsFalse(master.GetMasterRowExpanded(master.FocusedRowHandle));
        var expand = new KeyEventArgs(Keys.Enter);
        typeof(PartyOrderPage).GetMethod("MasterView_KeyDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(orders, [master, expand]);
        Assert.IsTrue(expand.Handled);
        Assert.IsTrue(master.GetMasterRowExpanded(master.FocusedRowHandle));
        var orderRow = master.FocusedRowHandle;
        master.CollapseMasterRow(orderRow);
        var cell = ((GridViewInfo)master.GetViewInfo()).GetGridCellInfo(orderRow, master.VisibleColumns[0]).Bounds;
        var buttonY = cell.Top + cell.Height / 2;
        var buttonX = Enumerable.Range(0, cell.Right).FirstOrDefault(x =>
        {
            var hit = master.CalcHitInfo(new Point(x, buttonY));
            return hit.RowHandle == orderRow && hit.HitTest == GridHitTest.CellButton;
        }, -1);
        Assert.IsGreaterThanOrEqualTo(0, buttonX, $"Das native Detail-Symbol muss per Maus erreichbar sein ({cell}; "
            + string.Join(", ", Enumerable.Range(0, cell.Right).Select(x => master.CalcHitInfo(new Point(x, buttonY)).HitTest).Distinct()) + ").");
        var buttonPoint = (nint)((buttonY << 16) | buttonX);
        SendHistoryGridMouseMessage(master.GridControl.Handle, 0x0201, 1, buttonPoint);
        SendHistoryGridMouseMessage(master.GridControl.Handle, 0x0202, 0, buttonPoint);
        Assert.IsTrue(master.GetMasterRowExpanded(orderRow));
        var detail = (GridView)master.GetDetailView(master.FocusedRowHandle, 0);
        Assert.AreEqual("ART-102", detail.GetRowCellValue(0, "ArticleNumber"));
        Assert.AreEqual(12.50m, detail.GetRowCellValue(0, "UnitPrice"));
        Assert.AreEqual(25m, detail.GetRowCellValue(0, "NetLineTotal"));
        var emptyOrder = master.LocateByValue("Number", "A-101");
        master.ExpandMasterRow(emptyOrder);
        Assert.IsNull(master.GetDetailView(emptyOrder, 0));

        SelectCallBusinessArea(page, "top-items");
        await page.PendingLoads;
        Assert.AreEqual("top-items", frame.SelectedPage.Name);
        Assert.IsFalse(orderButton.Checked);
        var selectedButton = viewButtons.Single(item => item.Key.Name == "top-items").Value;
        var previousView = new KeyEventArgs(Keys.Left);
        typeof(Control).GetMethod("OnKeyDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(selectedButton, [previousView]);
        Assert.IsTrue(previousView.Handled);
        Assert.IsTrue(orderButton.Checked);
        Assert.AreSame(orders, frame.SelectedPage.Controls[0]);
        SelectCallBusinessArea(page, "masterTab");
        SelectCallBusinessArea(page, "orders");
        await page.PendingLoads;
        Assert.AreSame(orders, frame.SelectedPage.Controls[0]);
        Assert.AreEqual(filter, master.ActiveFilterString);
        Assert.AreEqual(2, master.DataRowCount);
        Assert.AreEqual("A-102", master.GetFocusedRowCellValue("Number"));
        Assert.IsTrue(master.GetMasterRowExpanded(master.FocusedRowHandle));
        Assert.AreEqual("ART-102", detail.GetRowCellValue(0, "ArticleNumber"));
        Assert.AreEqual(2, source.ReadCount);
        await page.StopAsync();
    });

    private sealed class AcceptanceOrders(PartyKey expected, DateOnly today) : IPartyOrderSource
    {
        public int ReadCount { get; private set; }

        public Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.AreEqual(expected, party);
            ReadCount++;
            return Task.FromResult<ImmutableArray<PartyOrder>>([
                new(101, "A-101", today, []),
                new(102, "A-102", today, [new("1", 102, "ART-102", "Baugruppe mit längerer Artikelbezeichnung für die umbrochene Detailzeile", "Stück", 2)
                    { UnitPrice = 12.50m, NetLineTotal = 25m }]) { GrossTotal = 29.75m, CurrencyNumber = 978 },
                new(103, "B-103", today, [new("1", 103, "ART-103", "Artikel 103", "Stück", 3)])
            ]);
        }
    }
}
