using System.Reflection;
using Dapper;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.App.Views;
using WawiCallPro.Database;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Telephony.Sip;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Tests;

public partial class AppShellTests
{
    [TestMethod]
    public Task SipDatabasePrerequisiteFailureDoesNotBlameCredentials() => WithWorkspace(async (workspace, _, _) =>
    {
        var backend = (ComTelephonyFixture.Backend)workspace.Telephony!;
        backend.ConnectFailure = new TelephonyException("DatabaseNotReady");
        using var settings = new FrmSettings(workspace);
        settings.PrepareForBackgroundRun();
        settings.ClientSize = new Size(760, 700);
        settings.Show();
        var page = Field<SettingsPage>(settings, "settingsPage");
        await page.ReloadAsync();
        settings.SelectAutomationTab("settings-sip");
        Field<TextEdit>(page, "serverEdit").Text = "sip.example.invalid";
        Field<TextEdit>(page, "usernameEdit").Text = "isolated-test-user";
        var password = Field<ButtonEdit>(page, "passwordEdit");
        password.Text = "isolated-database-test-secret";
        await InvokeActionAsync(page, "SipConnect_Click");
        Application.DoEvents();
        var status = Field<LabelControl>(page, "sipStatus");
        StringAssert.Contains(status.Text, "Die SIP-Anmeldung wurde nicht gestartet");
        StringAssert.Contains(status.Text, "Datenbank → Datenbank einrichten");
        Assert.AreNotEqual(WawiCallPro.Utilities.Operations.SettingsMessages.Get(WawiCallPro.Utilities.Operations.OperationEvent.SettingsFailed), page.LastSettingsNoticeText);
        Assert.AreEqual("isolated-database-test-secret", password.Text);
        Assert.IsTrue(password.Properties.UseSystemPasswordChar);
        Assert.IsTrue(Field<SimpleButton>(page, "sipConnectButton").Enabled);
        CheckTableBounds(settings);
        var directory = Path.Combine(RenderOutput(), "sip-database-status");
        Directory.CreateDirectory(directory);
        using (var bitmap = WawiCallPro.App.Diagnostics.UiAudit.Capture(settings))
            bitmap.Save(Path.Combine(directory, "database-not-ready.png"), System.Drawing.Imaging.ImageFormat.Png);
        await settings.StopAsync();
    }, new ComTelephonyFixture.Backend());

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task SipSchemaUpdateRequiredDisablesDisconnectBeforeStartingTheRegistrar(bool pendingCall) => WithWorkspace(async (workspace, services, _) =>
    {
        await workspace.Database.CreateAndMigrateAsync();
        if (pendingCall)
        {
            using var outbox = new ProtectedSipCallOutbox(workspace.Paths, workspace.Secrets, workspace.Application);
            await outbox.OpenAsync(workspace.Configuration.Current.Options.Database);
            var now = DateTimeOffset.UtcNow;
            await outbox.AppendAsync(new CallSnapshot
            {
                Id = Guid.NewGuid(), Revision = 0, State = CallState.Created, Direction = CallDirection.Incoming,
                Origin = await services.GetRequiredService<ICallOriginProvider>().CaptureAsync(),
                LocalAddress = new(NumberPresentation.Unknown), RemoteAddress = new(NumberPresentation.Withheld),
                StartedAtUtc = now, StateChangedAtUtc = now
            });
        }
        await using (var database = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(workspace.Paths.RootDirectory, "communications.db"),
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString()))
        {
            await database.OpenAsync();
            await database.ExecuteAsync("DROP INDEX ix_phonecalls_workstation_state; DELETE FROM VersionInfo WHERE Version = @version;",
                new { version = 16 });
        }
        Assert.AreEqual(DatabaseSchemaState.MigrationRequired, (await workspace.Database.GetStatusAsync()).State);

        using var settings = new FrmSettings(workspace);
        settings.PrepareForBackgroundRun();
        settings.Show();
        var page = Field<SettingsPage>(settings, "settingsPage");
        await page.ReloadAsync();
        settings.SelectAutomationTab("settings-sip");
        Field<TextEdit>(page, "serverEdit").Text = "127.0.0.1";
        Field<TextEdit>(page, "usernameEdit").Text = "isolated-schema-test";
        Field<ButtonEdit>(page, "passwordEdit").Text = "isolated-schema-secret";
        await InvokeActionAsync(page, "SipConnect_Click");
        Application.DoEvents();

        var registration = workspace.Telephony!.Registration;
        Assert.AreEqual(RegistrationState.Failed, registration.State);
        Assert.AreEqual("DatabaseMigrationRequired", registration.ErrorCode);
        Assert.IsFalse(registration.CanDisconnect);
        Assert.IsFalse(Field<SimpleButton>(page, "sipDisconnectButton").Enabled);
        Assert.IsTrue(Field<SimpleButton>(page, "sipConnectButton").Enabled);
        StringAssert.Contains(Field<LabelControl>(page, "sipStatus").Text, "Schema-Update");
        await InvokeActionAsync(page, "SipDisconnect_Click");
        Assert.AreEqual(registration, workspace.Telephony.Registration);
        await settings.StopAsync();
    });

    [TestMethod]
    public Task SipSettingsEnableDisconnectOnlyAfterRegistrationIsConfirmed() => WithWorkspace(async (workspace, _, _) =>
    {
        var backend = (ComTelephonyFixture.Backend)workspace.Telephony!;
        using var settings = new FrmSettings(workspace);
        settings.PrepareForBackgroundRun();
        settings.Show();
        var page = Field<SettingsPage>(settings, "settingsPage");
        await page.ReloadAsync();
        settings.SelectAutomationTab("settings-sip");
        var disconnect = Field<SimpleButton>(page, "sipDisconnectButton");

        foreach (var state in new[] { RegistrationState.Registering, RegistrationState.Reconnecting, RegistrationState.Failed })
        {
            backend.Register(state);
            Application.DoEvents();
            Assert.IsFalse(disconnect.Enabled, $"Abmelden must be disabled in state {state}.");
            await InvokeActionAsync(page, "SipDisconnect_Click");
            Assert.AreEqual(0, backend.Disconnects);
        }

        backend.Register(RegistrationState.Registered);
        Application.DoEvents();
        Assert.IsTrue(disconnect.Enabled);

        backend.Register(RegistrationState.Reconnecting);
        Application.DoEvents();
        Assert.IsFalse(disconnect.Enabled);

        backend.Register(RegistrationState.Registered);
        Application.DoEvents();
        await InvokeActionAsync(page, "SipDisconnect_Click");
        Application.DoEvents();
        Assert.AreEqual(1, backend.Disconnects);
        Assert.IsFalse(disconnect.Enabled);
        await settings.StopAsync();
    }, new ComTelephonyFixture.Backend());

    [TestMethod]
    public Task SipPasswordSurvivesFailedRetriesAndDelayedRegistrationFailure() => WithWorkspace(async (workspace, _, _) =>
    {
        var backend = (ComTelephonyFixture.Backend)workspace.Telephony!;
        using var settings = new FrmSettings(workspace);
        var page = Field<SettingsPage>(settings, "settingsPage");
        _ = page.Handle;
        await page.ReloadAsync();
        Field<TextEdit>(page, "serverEdit").Text = "sip.example.invalid";
        Field<TextEdit>(page, "usernameEdit").Text = "isolated-test-user";
        var password = Field<ButtonEdit>(page, "passwordEdit");
        const string draft = "isolated-password-retry";
        password.Text = draft;
        backend.ConnectFailure = new TelephonyException("RegistrationFailed");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await InvokeActionAsync(page, "SipConnect_Click");
            Assert.AreEqual(draft, password.Text);
            Assert.IsTrue(password.Properties.UseSystemPasswordChar);
            Assert.IsTrue(Field<SimpleButton>(page, "sipConnectButton").Enabled);
            using var saved = workspace.Secrets.Unprotect((await workspace.Settings.LoadAsync()).Options.SipAccount!.Password!, SipAccountOptions.PasswordPurpose);
            Assert.AreEqual(draft, saved.Reveal());
        }
        backend.ConnectFailure = null;
        backend.RegisterOnConnect = false;
        await InvokeActionAsync(page, "SipConnect_Click");
        var connect = Field<SimpleButton>(page, "sipConnectButton");
        Assert.IsFalse(connect.Enabled);

        backend.Register(RegistrationState.Reconnecting);
        Application.DoEvents();
        Assert.IsTrue(connect.Enabled);
        Assert.IsFalse(Field<SimpleButton>(page, "sipDisconnectButton").Enabled);
        var attemptsBeforeRetry = backend.Connects;
        await InvokeActionAsync(page, "SipConnect_Click");
        Assert.AreEqual(attemptsBeforeRetry + 1, backend.Connects);
        Assert.IsFalse(connect.Enabled);

        backend.Register(RegistrationState.Failed);
        Application.DoEvents();
        Assert.IsTrue(connect.Enabled);
        Assert.AreEqual(draft, password.Text);
        Assert.IsFalse(page.LastSettingsNoticeText.Contains(draft, StringComparison.Ordinal));
        await settings.StopAsync();
        Assert.AreEqual("", password.Text);
        Assert.IsTrue(password.Properties.UseSystemPasswordChar);
    }, new ComTelephonyFixture.Backend());

    [TestMethod]
    public Task SipPasswordEyeRevealsOnlyOnRequestAndPreservesDraftAndSelection() => WithWorkspace(async (workspace, _, _) =>
    {
        using var settings = new FrmSettings(workspace);
        settings.PrepareForBackgroundRun();
        settings.Show();
        var page = Field<SettingsPage>(settings, "settingsPage");
        await page.ReloadAsync();
        settings.SelectAutomationTab("settings-sip");
        Application.DoEvents();
        Field<TextEdit>(page, "serverEdit").Text = "sip.example.invalid";
        Field<TextEdit>(page, "usernameEdit").Text = "isolated-test-user";
        var password = Field<ButtonEdit>(page, "passwordEdit");
        password.Text = "isolated-eye-secret";
        await page.SaveAsync(CancellationToken.None);
        Assert.AreEqual("", password.Text);
        Assert.IsTrue(password.Properties.UseSystemPasswordChar);
        Assert.AreEqual("Kennwort gespeichert", password.Properties.NullValuePrompt);
        Assert.AreEqual("sip.example.invalid", Field<TextEdit>(page, "serverEdit").Text);
        Assert.AreEqual("isolated-test-user", Field<TextEdit>(page, "usernameEdit").Text);
        var before = workspace.Configuration.Current;
        void Toggle() => typeof(SettingsPage).GetMethod("PasswordVisibility_Click", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(page, [password, new ButtonPressedEventArgs(password.Properties.Buttons[0])]);
        Toggle();
        Assert.AreEqual("isolated-eye-secret", password.Text);
        Assert.IsFalse(password.Properties.UseSystemPasswordChar);
        _ = password.Handle;
        password.SelectionStart = 3;
        password.SelectionLength = 4;
        Toggle();
        Assert.IsTrue(password.Properties.UseSystemPasswordChar);
        Assert.AreEqual(3, password.SelectionStart);
        Assert.AreEqual(4, password.SelectionLength);
        password.Text = "corrected-eye-secret";
        Toggle();
        Assert.AreEqual("corrected-eye-secret", password.Text);
        Assert.AreSame(before, workspace.Configuration.Current, "Visibility must not save settings.");
        await page.ReloadAsync();
        Assert.AreEqual("", password.Text);
        Assert.IsTrue(password.Properties.UseSystemPasswordChar);
        await settings.StopAsync();
        Assert.AreEqual("", password.Text);
        Assert.IsTrue(password.Properties.UseSystemPasswordChar);
    });
}
