using System.Globalization;
using System.Runtime.InteropServices;
using DevExpress.XtraBars;
using DevExpress.XtraEditors;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.App.Diagnostics;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task CallerCaptionUsesWindowsRegionForNationalSipNumberWithoutChangingMatching() => WithWorkspace(async (workspace, _, _) =>
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            using var window = new FrmCallerLookup(workspace, null);
            window.PrepareForBackgroundRun();
            var call = CommandCall() with { RemoteAddress = new(NumberPresentation.Available, "0301234567") };
            window.BindCall(call, (_, _) => Task.CompletedTask);
            Assert.Contains("0301234567 (Berlin)", window.Text);
            Assert.AreEqual(PhoneNumberAddressKind.Unresolved, window.Page.InterpretAddress(call.RemoteAddress)?.Kind);
            var shortNumber = call with { RemoteAddress = new(NumberPresentation.Available, "030") };
            window.ObserveCall(shortNumber);
            Assert.Contains("030 ·", window.Text);
            Assert.DoesNotContain("Berlin", window.Text);
            await window.StopAsync();
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }, new ComTelephonyFixture.Backend { Line = new("sip:test", "test") });

    [TestMethod]
    public Task IncomingCallToastPreferenceCanBeSavedIndependentlyOfTheCallerWindow() => WithWorkspace(async (workspace, _, _) =>
    {
        using var settings = new FrmSettings(workspace);
        settings.PrepareForBackgroundRun();
        await settings.PrepareAsync();
        var page = Field<SettingsPage>(settings, "settingsPage");
        var toast = Field<CheckEdit>(page, "incomingCallToastEdit");
        Assert.IsFalse(toast.Checked);
        Field<CheckEdit>(page, "notificationsEdit").Checked = false;
        var callerAttention = Field<ComboBoxEdit>(page, "callerWindowAttentionEdit");
        var mainAttention = Field<ComboBoxEdit>(page, "mainWindowAttentionEdit");
        Assert.IsFalse(callerAttention.Enabled);
        Assert.IsTrue(mainAttention.Enabled);
        callerAttention.SelectedIndex = (int)IncomingWindowAttention.None;
        mainAttention.SelectedIndex = (int)IncomingWindowAttention.TaskbarFlash;
        toast.Checked = true;
        await page.SaveAsync(CancellationToken.None);
        var saved = (await workspace.Settings.LoadAsync()).Options.User;
        Assert.IsTrue(saved.ShowIncomingCallToasts);
        Assert.IsFalse(saved.ShowCallNotifications);
        Assert.AreEqual(IncomingWindowAttention.None, saved.CallerWindowAttention);
        Assert.AreEqual(IncomingWindowAttention.TaskbarFlash, saved.MainWindowAttention);
        await settings.StopAsync();
    });

    [TestMethod]
    [DataRow(IncomingWindowAttention.TaskbarFlash, IncomingWindowAttention.None, true, false, FormWindowState.Normal, FormWindowState.Minimized)]
    [DataRow(IncomingWindowAttention.None, IncomingWindowAttention.TaskbarFlash, true, true, FormWindowState.Minimized, FormWindowState.Normal)]
    [DataRow(IncomingWindowAttention.TaskbarFlash, IncomingWindowAttention.TaskbarFlash, true, true, FormWindowState.Minimized, FormWindowState.Minimized)]
    [DataRow(IncomingWindowAttention.TaskbarFlash, IncomingWindowAttention.Foreground, false, true, FormWindowState.Normal, FormWindowState.Normal)]
    public Task IncomingWindowPreferencesAreIndependentFromTray(IncomingWindowAttention callerAttention, IncomingWindowAttention mainAttention,
        bool showCaller, bool showMain, FormWindowState mainState, FormWindowState callerState) => WithWorkspace(async (workspace, services, _) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        var snapshot = await workspace.Settings.LoadAsync();
        await workspace.Settings.SaveAsync(snapshot.Options with
        {
            User = snapshot.Options.User with
            {
                ShowCallNotifications = showCaller,
                CallerWindowAttention = callerAttention,
                MainWindowAttention = mainAttention
            }
        }, snapshot);
        using var main = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        main.PrepareForBackgroundRun();
        main.Show();
        Assert.IsTrue(main.MoveToTray());
        var call = (await CreateWorkspaceCallAsync(services)) with { Revision = 2, State = CallState.Ringing };
        await main.ObserveCallAsync(call);
        var caller = main.OwnedForms.OfType<FrmCallerLookup>().Single(dialog => dialog.CallId == call.Id);
        Assert.AreEqual(showMain, main.Visible);
        Assert.AreEqual(mainState, main.WindowState);
        Assert.AreEqual(showCaller, caller.Visible);
        if (showCaller) Assert.AreEqual(callerState, caller.WindowState);
        Assert.IsFalse(main.TopMost);
        Assert.IsFalse(caller.TopMost);
        await main.PrepareToCloseAsync();
    });

    [TestMethod]
    public Task IncomingCallToastWorksFromTrayAndUsesTheCorrectCallActions()
    {
        var phone = new CommandTelephony();
        return WithWorkspace(async (workspace, services, _) =>
        {
            await SeedCallerCachesAsync(workspace, services);
            var snapshot = await workspace.Settings.LoadAsync();
            await workspace.Settings.SaveAsync(snapshot.Options with
            {
                User = snapshot.Options.User with { ShowIncomingCallToasts = true, ShowCallNotifications = false }
            }, snapshot);
            using var main = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
            main.PrepareForBackgroundRun();
            main.Show();
            Assert.IsTrue(main.MoveToTray());

            var first = await RingAsync();
            var toast = Toast(first.Id);
            Assert.IsTrue(toast.Visible);
            Assert.IsFalse(main.Visible);
            Assert.IsNull(toast.Owner);
            Assert.Contains("+49301234567 (Berlin)", Field<LabelControl>(toast, "messageLabel").Text);
            Assert.IsFalse(main.OwnedForms.OfType<FrmCallerLookup>().Single(dialog => dialog.CallId == first.Id).Visible);
            var revised = first with { Revision = 3, RemoteAddress = new(NumberPresentation.Withheld, "+49301234567") };
            phone.Current = revised;
            await main.ObserveCallAsync(revised);
            Assert.AreSame(toast, Toast(first.Id));
            Assert.AreEqual("Rufnummer unterdrückt", Field<LabelControl>(toast, "messageLabel").Text);

            var look = DevExpress.LookAndFeel.UserLookAndFeel.Default;
            var oldSkin = look.ActiveSkinName;
            var oldPalette = look.ActiveSvgPaletteName;
            try
            {
                look.SetSkinStyle("Basic", "Blue Dark");
                var output = Path.Combine(RenderOutput(), "incoming-toast");
                Directory.CreateDirectory(output);
                using var large = new Font(toast.Font.FontFamily, 16);
                foreach (var scale in new[] { 1F, 1.5F })
                {
                    if (scale > 1F) { toast.Font = large; toast.Scale(new SizeF(scale, scale)); }
                    toast.PerformLayout();
                    Application.DoEvents();
                    CheckTableBounds(toast);
                    var area = Screen.FromControl(main).WorkingArea;
                    Assert.IsTrue(area.Contains(toast.Bounds), $"Toast {toast.Bounds}, work area {area}");
                    using var image = UiAudit.Capture(toast);
                    image.Save(Path.Combine(output, $"toast-{typeof(MainForm).Assembly.GetName().Name}-{scale:0.0}.png"));
                }
            }
            finally
            {
                if (string.IsNullOrEmpty(oldPalette)) look.SetSkinStyle(oldSkin);
                else look.SetSkinStyle(oldSkin, oldPalette);
            }

            ClickAction(toast, "Ablehnen");
            Assert.AreEqual(("Reject", first.Id), phone.Commands.Single());
            Assert.IsTrue(toast.IsDisposed);
            await EndAsync(revised);

            var second = await RingAsync();
            ClickAction(Toast(second.Id), "Annehmen");
            Assert.AreEqual(("Answer", second.Id), phone.Commands.Last());
            await EndAsync(second);

            var third = await RingAsync();
            ClickAction(Toast(third.Id), "Details");
            Assert.IsTrue(main.Visible);
            Assert.IsTrue(main.OwnedForms.OfType<FrmCallerLookup>().Single(dialog => dialog.CallId == third.Id).Visible);
            await EndAsync(third);

            var fourth = await RingAsync();
            var dismissed = Toast(fourth.Id);
            Field<SimpleButton>(dismissed, "closeButton").PerformClick();
            Assert.IsTrue(dismissed.IsDisposed);
            Assert.HasCount(2, phone.Commands);
            await main.ObserveCallAsync(fourth with { Revision = 3 });
            Assert.IsFalse(Field<Dictionary<Guid, FrmToast>>(main, "_callToasts").ContainsKey(fourth.Id));
            await EndAsync(fourth);

            var fifth = await RingAsync();
            var pending = Toast(fifth.Id);
            await EndAsync(fifth);
            Assert.IsTrue(pending.IsDisposed);
            await main.PrepareToCloseAsync();

            FrmToast Toast(Guid id) => Field<Dictionary<Guid, FrmToast>>(main, "_callToasts")[id];
            static void ClickAction(FrmToast card, string caption) =>
                Field<TableLayoutPanel>(card, "actionsLayout").Controls.OfType<SimpleButton>().Single(button => button.Text == caption).PerformClick();

            async Task<CallSnapshot> RingAsync()
            {
                var call = (await CreateWorkspaceCallAsync(services)) with { Revision = 2, State = CallState.Ringing };
                phone.Current = call;
                await main.ObserveCallAsync(call);
                return call;
            }

            async Task EndAsync(CallSnapshot call)
            {
                var ended = call with { Revision = call.Revision + 2, State = CallState.Ended,
                    EndedAtUtc = DateTimeOffset.UtcNow, EndReason = CallEndReason.Completed };
                phone.Current = ended;
                await main.ObserveCallAsync(ended);
            }
        }, phone);
    }

    [TestMethod]
    [DataRow("0301234567", "0301234567")]
    [DataRow("+49301234567", "+49 30 1234567")]
    public Task RepeatIncomingNumberReusesItsOwnEndedWindow(string firstNumber, string nextNumber)
    {
        var phone = new CommandTelephony();
        return WithWorkspace(async (workspace, services, _) =>
        {
            await SeedCallerCachesAsync(workspace, services);
            using var main = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
            var visible = Environment.GetEnvironmentVariable("WCP_VERIFY_VISIBLE_CALLER_REUSE") == "1";
            if (!visible) main.PrepareForBackgroundRun();
            main.Show();

            var first = await RingAsync(firstNumber);
            var original = Window(first.Id);
            var originalNotes = Field<CallNotesPanel>(original.Page, "notesPanel");
            Field<MemoEdit>(originalNotes, "draftEdit").Text = "Notiz zum ersten Anruf";
            await EndAsync(first);

            var other = await RingAsync("+49401234567");
            var otherWindow = Window(other.Id);
            Assert.AreNotSame(original, otherWindow);
            await EndAsync(other);

            // Cover both an open window behind another window and a minimized window.
            if (firstNumber != nextNumber) original.WindowState = FormWindowState.Minimized;
            Assert.IsTrue(SetWindowPos(otherWindow.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0213));
            Assert.IsTrue(IsAbove(otherWindow, original));
            if (visible) Quantarix.Windows.Win32.User32.SetForegroundWindow(otherWindow.Handle);
            var hiddenDuringReuse = false;
            original.VisibleChanged += (_, _) => hiddenDuringReuse |= !original.Visible;
            var repeat = await RingAsync(nextNumber);
            Assert.AreSame(original, Window(repeat.Id));
            Assert.AreSame(otherWindow, Window(other.Id));
            Assert.HasCount(2, main.OwnedForms.OfType<FrmCallerLookup>().ToArray());
            Assert.IsTrue(original.Visible);
            Assert.IsFalse(hiddenDuringReuse);
            Assert.IsTrue(IsAbove(original, otherWindow));
            if (visible)
            {
                var foreground = Quantarix.Windows.Win32.User32.GetForegroundWindow() == original.Handle;
                Assert.IsTrue(foreground || original.TopMost);
                Console.WriteLine($"Wiederholter Anruf, minimiert: {firstNumber != nextNumber}, Vordergrund: {foreground}, über anderen Fenstern: {original.TopMost}");
            }
            Assert.AreEqual(FormWindowState.Normal, original.WindowState);
            Assert.Contains(nextNumber, original.Text);
            Assert.Contains(repeat.StartedAtUtc.LocalDateTime.ToString("T"), original.Text);
            Assert.AreEqual("", Field<MemoEdit>(Field<CallNotesPanel>(original.Page, "notesPanel"), "draftEdit").Text);

            var answer = Field<SimpleButton>(Field<CallControlPanel>(original, "callControls"), "answerButton");
            Assert.IsTrue(answer.Enabled);
            answer.PerformClick();
            await WaitForDialStateAsync(() => phone.Commands.Count == 1);
            Assert.AreEqual(("Answer", repeat.Id), phone.Commands.Single());
            await EndAsync(repeat);
            Assert.IsFalse(original.TopMost);
            await main.PrepareToCloseAsync();
            Assert.AreEqual("Notiz zum ersten Anruf", (await workspace.History.GetCallAsync(first.Id))!.Notes.Single().Text);
            Assert.IsTrue((await workspace.History.GetCallAsync(repeat.Id))!.Notes.IsEmpty);

            FrmCallerLookup Window(Guid callId) => main.OwnedForms.OfType<FrmCallerLookup>().Single(window => window.CallId == callId);

            async Task<CallSnapshot> RingAsync(string number)
            {
                var call = (await CreateWorkspaceCallAsync(services)) with
                {
                    Revision = 2, State = CallState.Ringing, RemoteAddress = new(NumberPresentation.Available, number)
                };
                phone.Current = call;
                await main.ObserveCallAsync(call);
                return call;
            }

            async Task EndAsync(CallSnapshot call)
            {
                phone.Current = call with { Revision = 3, State = CallState.Ended, EndedAtUtc = DateTimeOffset.UtcNow, EndReason = CallEndReason.Completed };
                await main.ObserveCallAsync(phone.Current);
            }
        }, phone);
    }

    private static bool IsAbove(Form first, Form second)
    {
        const uint previousWindow = 3;
        for (var window = GetWindow(second.Handle, previousWindow); window != IntPtr.Zero; window = GetWindow(window, previousWindow))
            if (window == first.Handle) return true;
        return false;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task CallerWindowPreferenceReusesOnlyEndedWindows(bool reuse) => WithWorkspace(async (workspace, services, _) =>
    {
        await SeedCallerCachesAsync(workspace, services);
        using (var settings = new FrmSettings(workspace))
        {
            settings.PrepareForBackgroundRun();
            var page = Field<SettingsPage>(settings, "settingsPage");
            await settings.PrepareAsync();
            Field<CheckEdit>(page, "reuseCallDialogEdit").Checked = reuse;
            await page.SaveAsync(CancellationToken.None);
            Assert.AreEqual(reuse, (await workspace.Settings.LoadAsync()).Options.User.ReuseCallDialog);
            await settings.StopAsync();
        }
        using var main = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        main.PrepareForBackgroundRun();
        main.Show();
        var first = (await CreateWorkspaceCallAsync(services)) with { Revision = 2, State = CallState.Ringing };
        await main.ObserveCallAsync(first);
        var original = main.OwnedForms.OfType<FrmCallerLookup>().Single(window => window.CallId == first.Id);
        Assert.IsTrue(original.Visible);
        Assert.Contains("+49301234567 (Berlin)", original.Text);
        Assert.IsFalse(Field<TextEdit>(original.Page, "numberEdit").Visible);

        var second = (await CreateWorkspaceCallAsync(services)) with { Revision = 2, State = CallState.Ringing };
        await main.ObserveCallAsync(second);
        var concurrent = main.OwnedForms.OfType<FrmCallerLookup>().Single(window => window.CallId == second.Id);
        Assert.AreNotSame(original, concurrent);
        concurrent.ObserveCall(second with { RemoteAddress = new(NumberPresentation.Available, E164: "+4940123456") });
        Assert.Contains("+4940123456 (Hamburg)", concurrent.Text);
        concurrent.ObserveCall(second with { RemoteAddress = new(NumberPresentation.Available, "+80012345678") });
        Assert.Contains("+80012345678 ·", concurrent.Text);
        Assert.DoesNotContain("Hamburg", concurrent.Text);
        await main.ObserveCallAsync(first with { Revision = 3, State = CallState.Ended, EndedAtUtc = DateTimeOffset.UtcNow, EndReason = CallEndReason.Completed });
        var status = Field<BarStaticItem>(original, "statusText");
        Assert.AreEqual("Bereit", status.Caption);
        Assert.AreSame(Field<Bar>(original, "statusBar"), status.Manager.StatusBar);
        original.PerformLayout();
        Application.DoEvents();
        var dock = original.Controls.OfType<BarDockControl>()
            .Single(control => control.Dock == DockStyle.Bottom && control.Height > 0);
        Assert.AreEqual(BarDockStyle.Bottom, status.Manager.StatusBar.DockStyle);
        Assert.AreEqual(original.ClientSize.Height, dock.Bottom);
        Assert.AreEqual(Field<TableLayoutPanel>(original, "layout").Bottom, dock.Top);
        if (reuse)
        {
            original.ClientSize = new Size(680, 500);
            original.PerformLayout();
            Application.DoEvents();
            CheckTableBounds(original);
            var output = Path.Combine(RenderOutput(), "caller-window");
            Directory.CreateDirectory(output);
            using var screenshot = UiAudit.Capture(original);
            screenshot.Save(Path.Combine(output, "ended.png"), System.Drawing.Imaging.ImageFormat.Png);
            using var largeFont = new Font(original.Font.FontFamily, 16);
            original.Font = largeFont;
            original.ClientSize = new Size(680, 500);
            original.PerformLayout();
            Application.DoEvents();
            using var largeScreenshot = UiAudit.Capture(original);
            largeScreenshot.Save(Path.Combine(output, "ended-large.png"), System.Drawing.Imaging.ImageFormat.Png);
        }

        var third = (await CreateWorkspaceCallAsync(services)) with
        {
            Revision = 2, State = CallState.Ringing, RemoteAddress = new(NumberPresentation.Withheld, "030555555")
        };
        await main.ObserveCallAsync(third);
        var selected = main.OwnedForms.OfType<FrmCallerLookup>().Single(window => window.CallId == third.Id);
        Assert.AreEqual(reuse, ReferenceEquals(original, selected));
        Assert.Contains("Rufnummer unterdrückt", selected.Text);
        Assert.DoesNotContain("030555555", selected.Text);
        Assert.DoesNotContain("Berlin", selected.Text);
        Assert.DoesNotContain("Gespräch beendet", Field<BarStaticItem>(selected, "statusText").Caption);
        Assert.AreEqual(second.Id, concurrent.CallId);
        await main.PrepareToCloseAsync();
    });
}
