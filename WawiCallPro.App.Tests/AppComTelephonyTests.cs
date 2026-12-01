using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.App.Hosting;
using WawiCallPro.Automation;
using WawiCallPro.Automation.Contracts;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Licensing;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Security;

namespace WawiCallPro.App.Tests;

[TestClass]
public sealed class AppComTelephonyTests
{
    [TestMethod]
    public async Task SipReadinessSeparatesMissingAccountDatabaseAndRegistrationWithoutLeakingProviderText()
    {
        await using var h = await Harness.CreateAsync();
        var client = (IApplicationV2)h.App;
        Verify("Stopped", "AccountMissing");
        Assert.AreEqual(0, h.Fixture.Phone.Connects);

        var saved = await h.Settings.LoadAsync();
        var account = new SipAccountOptions
        {
            Server = "fixture.invalid", Username = "private-user",
            Password = new WindowsUserSecretProtector().Protect("private-password", SipAccountOptions.PasswordPurpose)
        };
        await h.Settings.SaveAsync(saved.Options with { SipAccount = account }, saved);
        Verify("Stopped", "NotRegistered");
        Assert.AreEqual(0, h.Fixture.Phone.Connects);

        foreach (var (providerCode, reason) in new[] { ("DatabaseNotReady", "DatabaseNotReady"),
            ("DatabaseMigrationRequired", "DatabaseNotReady"), ("private-provider-value", "ConnectionFailed") })
        {
            h.Fixture.Phone.ConnectFailure = new TelephonyException(providerCode);
            await Done(h.App, h.App.ConnectTelephony());
            Verify("Failed", reason);
        }
        h.Fixture.Phone.ConnectFailure = null;
        Assert.AreEqual("Succeeded", (await Done(h.App, h.App.ConnectTelephony())).State);
        Verify("Registered", "Ready");
        h.State.Stopping();
        Verify("Registered", "Stopping");

        void Verify(string state, string reason)
        {
            var raw = client.GetSipReadinessJson();
            Assert.DoesNotContain("private", raw);
            using var json = JsonDocument.Parse(raw);
            CollectionAssert.AreEquivalent(new[] { "SchemaVersion", "SipState", "Reason" },
                json.RootElement.EnumerateObject().Select(field => field.Name).ToArray());
            Assert.AreEqual(1, json.RootElement.GetProperty("SchemaVersion").GetInt32());
            Assert.AreEqual(state, json.RootElement.GetProperty("SipState").GetString());
            Assert.AreEqual(reason, json.RootElement.GetProperty("Reason").GetString());
        }
    }

    [TestMethod]
    public async Task CurrentCallsExposeOnlyActiveCallIdentityDirectionAndState()
    {
        await using var h = await Harness.CreateAsync();
        await h.SetTelephonyPermissionAsync(false);
        var catalog = (IApplicationV2)h.App;
        using (var empty = JsonDocument.Parse(catalog.GetCurrentCallsJson()))
            Assert.AreEqual(0, empty.RootElement.GetProperty("Items").GetArrayLength());

        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var ringing = new WawiCallPro.Interfaces.Telephony.CallSnapshot
        {
            Id = id, Revision = 1, Direction = CallDirection.Incoming, State = CallState.Ringing, Company = h.Fixture.A,
            StartedAtUtc = now, StateChangedAtUtc = now, LocalAddress = new(NumberPresentation.Unknown),
            RemoteAddress = new(NumberPresentation.Available, "+49301234567")
        };
        await h.Fixture.Phone.PublishAsync(ringing);
        Verify("Ringing");
        var connected = ringing with { Revision = 2, State = CallState.Connected, AnsweredAtUtc = now };
        await h.Fixture.Phone.PublishAsync(connected);
        Verify("Connected");
        await h.Fixture.Phone.PublishAsync(connected with { Revision = 3, State = CallState.Ended, EndedAtUtc = now });
        using (var after = JsonDocument.Parse(catalog.GetCurrentCallsJson()))
            Assert.AreEqual(0, after.RootElement.GetProperty("Items").GetArrayLength());
        Assert.AreEqual("Ended", h.App.GetCall(id.ToString("D")).State);
        Assert.AreEqual(0, h.Fixture.Phone.Connects);
        Assert.AreEqual(0, h.Presentation.Shown);

        h.State.Failed(new LicenseAccessException(LicenseStatus.Revoked));
        Assert.AreEqual(unchecked((int)0x8004A104), Assert.Throws<COMException>(() => catalog.GetCurrentCallsJson()).HResult);

        void Verify(string state)
        {
            using var json = JsonDocument.Parse(catalog.GetCurrentCallsJson());
            Assert.AreEqual(1, json.RootElement.GetProperty("SchemaVersion").GetInt32());
            var call = json.RootElement.GetProperty("Items").EnumerateArray().Single();
            CollectionAssert.AreEquivalent(new[] { "Id", "Direction", "State" }, call.EnumerateObject().Select(field => field.Name).ToArray());
            Assert.AreEqual(id, call.GetProperty("Id").GetGuid());
            Assert.AreEqual("Incoming", call.GetProperty("Direction").GetString());
            Assert.AreEqual(state, call.GetProperty("State").GetString());
        }
    }

    [TestMethod]
    public async Task DisconnectRequiresTheLocalPermissionAndPreservesAnActiveCall()
    {
        await using var h = await Harness.CreateAsync();
        var client = (IApplicationV2)h.App;
        await h.SetTelephonyPermissionAsync(false);
        Assert.AreEqual(unchecked((int)0x80070005), Assert.Throws<COMException>(() => client.DisconnectTelephony()).HResult);

        await h.SetTelephonyPermissionAsync(true);
        Assert.AreEqual("Succeeded", (await Done(h.App, h.App.ConnectTelephony())).State);
        var call = RingingIncoming();
        var id = call.Id.ToString("D");
        await h.Fixture.Phone.PublishAsync(call);
        Assert.AreEqual("Busy", (await Done(h.App, client.DisconnectTelephony())).ErrorCode);
        Assert.AreEqual("Ringing", h.App.GetCall(id).State);
        Assert.AreEqual("Registered", h.App.GetStatus().SipState);
        Assert.AreEqual(0, h.Fixture.Phone.Disconnects);

        await h.Fixture.Service.RejectAsync(call.Id);
        Assert.AreEqual("Succeeded", (await Done(h.App, client.DisconnectTelephony())).State);
        Assert.AreEqual("Stopped", h.App.GetStatus().SipState);
        Assert.AreEqual(1, h.Fixture.Phone.Disconnects);
        Assert.AreEqual(0, h.Presentation.Shown);
    }

    [TestMethod]
    public async Task TransferUsesOutboundPermissionAndTheSelectedConnectedCall()
    {
        await using var h = await Harness.CreateAsync();
        await h.SetTelephonyPermissionAsync(false);
        var call = RingingIncoming();
        var id = call.Id.ToString("D");
        var client = (IApplicationV2)h.App;
        await h.Fixture.Phone.PublishAsync(call);
        await h.SetIncomingPermissionAsync(true);
        Assert.AreEqual(unchecked((int)0x80070005), Assert.Throws<COMException>(() => client.TransferCall(id, "12345")).HResult);
        Assert.IsNull(h.Fixture.Phone.Transferred);

        await h.SetTelephonyPermissionAsync(true);
        Assert.AreEqual("CallStateConflict", (await Done(h.App, client.TransferCall(id, "12345"))).ErrorCode);
        await h.Fixture.Phone.PublishAsync(call with { State = CallState.Connected, Revision = 2, AnsweredAtUtc = DateTimeOffset.UtcNow });
        Assert.AreEqual("InvalidArgument", (await Done(h.App, client.TransferCall(id, "sip:"))).ErrorCode);
        Assert.IsNull(h.Fixture.Phone.Transferred);
        var operation = await Done(h.App, client.TransferCall(id, "12345"));
        Assert.AreEqual("Succeeded", operation.State);
        Assert.AreEqual(id, operation.CallId);
        Assert.AreEqual((call.Id, "12345"), h.Fixture.Phone.Transferred!.Value);
        Assert.AreEqual("Connected", client.GetCall(id).State);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task IncomingControlRequiresItsOwnPermissionAndReportsTheWinningState(bool answer)
    {
        await using var h = await Harness.CreateAsync();
        var client = (IApplicationV2)h.App;
        var incoming = RingingIncoming();
        await h.Fixture.Phone.PublishAsync(incoming);
        var id = incoming.Id.ToString("D");
        string Submit() => answer ? client.AnswerCall(id) : client.RejectCall(id);
        Assert.IsFalse(new UserSettings().AllowComIncomingCalls);
        Assert.AreEqual(unchecked((int)0x80070005), Assert.Throws<COMException>(() => Submit()).HResult);
        Assert.AreEqual("AccessDenied", (await Done(h.App, h.App.HangUp(id))).ErrorCode);
        Assert.AreEqual("Ringing", client.GetCall(id).State);

        await h.SetTelephonyPermissionAsync(false);
        await h.SetIncomingPermissionAsync(true);
        var operation = await Done(h.App, Submit());
        Assert.AreEqual("Succeeded", operation.State);
        Assert.AreEqual(id, operation.CallId);
        Assert.AreEqual(answer ? "Connected" : "Ended", client.GetCall(id).State);
        Assert.AreEqual(answer ? "CallStateConflict" : "NotFound", (await Done(h.App, Submit())).ErrorCode);
        Assert.AreEqual("NotFound", (await Done(h.App, client.RejectCall(Guid.NewGuid().ToString("D")))).ErrorCode);
        Assert.AreEqual(unchecked((int)0x80070057), Assert.Throws<COMException>(() => client.AnswerCall("invalid")).HResult);
        await h.SetIncomingPermissionAsync(false);
        Assert.AreEqual(unchecked((int)0x80070005), Assert.Throws<COMException>(() => Submit()).HResult);
        Assert.AreEqual(0, h.Presentation.Shown);
    }

    [TestMethod]
    public async Task IncomingControlReportsTerminalStateWhenUiRejectsBeforeAnswerReachesSip()
    {
        await using var h = await Harness.CreateAsync();
        await h.SetIncomingPermissionAsync(true);
        var incoming = RingingIncoming();
        await h.Fixture.Phone.PublishAsync(incoming);
        h.Fixture.Phone.BeforeAnswer = () => h.Fixture.Service.RejectAsync(incoming.Id);
        var id = incoming.Id.ToString("D");
        var client = (IApplicationV2)h.App;
        Assert.AreEqual("NotFound", (await Done(h.App, client.AnswerCall(id))).ErrorCode);
        Assert.AreEqual("Ended", client.GetCall(id).State);
    }

    private static WawiCallPro.Interfaces.Telephony.CallSnapshot RingingIncoming()
    {
        var now = DateTimeOffset.UtcNow;
        return new()
        {
            Id = Guid.NewGuid(), Revision = 1, Direction = CallDirection.Incoming, State = CallState.Ringing,
            StartedAtUtc = now, StateChangedAtUtc = now, LocalAddress = new(NumberPresentation.Unknown),
            RemoteAddress = new(NumberPresentation.Withheld)
        };
    }

    [TestMethod]
    public async Task TelephoneInitiationRequiresLocalOptInAndRevocationPreservesHangup()
    {
        Assert.IsFalse(new UserSettings().AllowComTelephony);
        await using var h = await Harness.CreateAsync();
        await h.SetTelephonyPermissionAsync(false);
        const int denied = unchecked((int)0x80070005);
        Assert.AreEqual(denied, Assert.Throws<COMException>(() => h.App.ConnectTelephony()).HResult);
        Assert.AreEqual(denied, Assert.Throws<COMException>(() => h.App.Dial("00123", h.Company, Guid.NewGuid().ToString("D"))).HResult);
        Assert.AreEqual(AutomationFailure.AccessDenied,
            (await Assert.ThrowsExactlyAsync<AutomationFault>(() => h.Adapter.ConnectAsync(default))).Failure);
        Assert.AreEqual(0, h.Fixture.Phone.Connects);
        Assert.AreEqual(0, h.Fixture.Phone.Attempts);

        await h.SetTelephonyPermissionAsync(true);
        Assert.AreEqual("Succeeded", (await Done(h.App, h.App.ConnectTelephony())).State);
        var dial = await Done(h.App, h.App.Dial("00123", h.Company, Guid.NewGuid().ToString("D")));
        Assert.AreEqual("Succeeded", dial.State);
        await h.SetTelephonyPermissionAsync(false);
        Assert.AreEqual(denied, Assert.Throws<COMException>(() => h.App.ConnectTelephony()).HResult);
        Assert.AreEqual("Dialing", h.App.GetCall(dial.CallId).State);
        Assert.AreEqual("Succeeded", (await Done(h.App, h.App.HangUp(dial.CallId))).State);
        Assert.AreEqual(1, h.Fixture.Phone.Attempts);
    }

    [TestMethod]
    public async Task SetupFailureAndRegistrationFailureAreObservedWithoutUiOrLeakedObservers()
    {
        await using var h = await Harness.CreateAsync();
        h.Fixture.Phone.ConnectFailure = new TelephonyException("AccountMissing");
        var failed = await Done(h.App, h.App.ConnectTelephony());
        Assert.AreEqual("NotReady", failed.ErrorCode); Assert.AreEqual("Failed", h.App.GetStatus().SipState);
        Assert.AreEqual(0, h.Fixture.Phone.RegistrationSubscribers); Assert.AreEqual(0, h.Presentation.Shown);
    }
    [TestMethod]
    public async Task ConnectDialGetCallAndHangupUseTheSharedRuntimeWithoutPresentation()
    {
        await using var h = await Harness.CreateAsync(); var app = h.App;
        Assert.AreEqual(0, h.Fixture.Phone.Connects, "Constructing COM must not register an account.");
        Assert.AreEqual("Succeeded", (await Done(app, app.ConnectTelephony())).State);
        Assert.AreEqual("Registered", app.GetStatus().SipState);
        var dial = await Done(app, app.Dial("00123", h.Company, Guid.NewGuid().ToString("D")));
        Assert.AreEqual("Succeeded", dial.State); Assert.AreNotEqual(dial.Id, dial.CallId);
        Assert.AreEqual("Dialing", app.GetCall(dial.CallId).State);
        var call = h.Fixture.Phone.GetCalls().Single();
        Assert.AreEqual(h.Fixture.A, call.Company); Assert.AreEqual("00123", call.RemoteAddress.OriginalValue);
        await h.Fixture.Phone.PublishAsync(call with { Revision = 2, State = CallState.Connected, AnsweredAtUtc = DateTimeOffset.UtcNow });
        Assert.AreEqual("Connected", app.GetCall(dial.CallId).State);
        Assert.AreEqual("Succeeded", (await Done(app, app.HangUp(dial.CallId))).State);
        Assert.AreEqual("Ended", app.GetCall(dial.CallId).State);
        Assert.AreEqual(0, h.Presentation.Shown);
        Assert.AreEqual(unchecked((int)0x8004A101), Assert.Throws<COMException>(() => app.GetCall(Guid.NewGuid().ToString("D"))).HResult);
    }
    [TestMethod]
    public async Task RegistrationWaitsForARealOutcomeAndReleasesItsObserver()
    {
        await using var h = await Harness.CreateAsync(); h.Fixture.Phone.RegisterOnConnect = false;
        var id = h.App.ConnectTelephony();
        await Until(() => h.Fixture.Phone.Connects == 1);
        Assert.AreEqual("Running", h.App.GetOperation(id).State);
        h.Fixture.Phone.Register(RegistrationState.Failed);
        var result = await Done(h.App, id); Assert.AreEqual("NotReady", result.ErrorCode);
        Assert.AreEqual(0, h.Fixture.Phone.RegistrationSubscribers); Assert.AreEqual(0, h.Fixture.Phone.Attempts);
    }
    [TestMethod]
    public async Task RegistrationTimeoutDoesNotInventSuccessOrLeaveAnObserver()
    {
        await using var h = await Harness.CreateAsync(TimeSpan.FromMilliseconds(150)); h.Fixture.Phone.RegisterOnConnect = false;
        var result = await Done(h.App, h.App.ConnectTelephony());
        Assert.AreEqual("Timeout", result.ErrorCode); Assert.AreEqual(0, h.Fixture.Phone.RegistrationSubscribers);
        Assert.AreEqual(0, h.Fixture.Phone.Attempts);
    }
    [TestMethod]
    public async Task GatesAndProviderFailuresHaveSafeOperationCodes()
    {
        await using var h = await Harness.CreateAsync();
        Assert.AreEqual("NotReady", (await Done(h.App, h.App.Dial("00123", h.Company, Guid.NewGuid().ToString("D")))).ErrorCode);
        await Done(h.App, h.App.ConnectTelephony());
        h.Fixture.License.Status = LicenseStatus.Revoked;
        Assert.AreEqual("AccessDenied", (await Done(h.App, h.App.Dial("00123", h.Company, Guid.NewGuid().ToString("D")))).ErrorCode);
        h.Fixture.License.Status = LicenseStatus.Valid;
        h.Fixture.Installation.State = new(false, false, false);
        Assert.AreEqual("AccessDenied", (await Done(h.App, h.App.Dial("00123", h.Company, Guid.NewGuid().ToString("D")))).ErrorCode);
        h.Fixture.Installation.State = new(true, true, false);
        h.Fixture.Phone.Failure = new IOException("private-provider-sentinel");
        var failure = await Done(h.App, h.App.Dial("00123", h.Company, Guid.NewGuid().ToString("D")));
        Assert.AreEqual("ProviderUnavailable", failure.ErrorCode); Assert.IsFalse(failure.Message.Contains("sentinel", StringComparison.Ordinal));
        h.Fixture.Phone.Failure = null;
        var dial = await Done(h.App, h.App.Dial("00123", h.Company, Guid.NewGuid().ToString("D")));
        Assert.AreEqual("Busy", (await Done(h.App, h.App.Dial("00456", h.Company, Guid.NewGuid().ToString("D")))).ErrorCode);
        h.Fixture.License.Status = LicenseStatus.Revoked; h.Fixture.Source.Available = false;
        h.State.Failed(new LicenseAccessException(LicenseStatus.Revoked));
        Assert.AreEqual("Dialing", h.App.GetCall(dial.CallId).State);
        Assert.AreEqual("NotReady", (await Done(h.App, h.App.Dial("00456", h.Company, Guid.NewGuid().ToString("D")))).ErrorCode);
        Assert.AreEqual("Succeeded", (await Done(h.App, h.App.HangUp(dial.CallId))).State);
    }

    internal static async Task<IOperationV1> Done(IApplicationV1 app, string id)
    {
        IOperationV1? result = null;
        await Until(() => { result = app.GetOperation(id); return result.State is "Succeeded" or "Failed" or "Canceled"; });
        return result!;
    }
    internal static async Task Until(Func<bool> condition)
    {
        var limit = DateTime.UtcNow.AddSeconds(8);
        while (!condition()) { if (DateTime.UtcNow >= limit) throw new TimeoutException("Synthetic phone operation did not finish."); await Task.Delay(10); }
    }
    internal sealed class Harness : IAsyncDisposable
    {
        internal readonly ComTelephonyFixture Fixture = new();
        internal readonly NoPresentation Presentation = new();
        internal AppAutomationState State = null!;
        internal AppAutomationTelephony Adapter = null!;
        internal readonly DirectoryInfo Profile = Directory.CreateTempSubdirectory("wcp-com-telephone-");
        internal ConfigurationStore Settings = null!;
        internal ApplicationConfigurationService Configuration = null!;
        internal ServiceProvider Services = null!;
        internal IApplicationV1 App = null!;
        internal string Company = "";
        internal IApplicationV1 NewClient() => new AppAutomationFactory(Services.GetRequiredService<IAutomationApplicationFactory>(), State).Create();
        internal static async Task<Harness> CreateAsync(TimeSpan? timeout = null, TimeProvider? clock = null)
        {
            var h = new Harness();
            h.Settings = new(new(h.Profile.FullName), new(new WindowsUserSecretProtector()));
            h.Configuration = new(h.Settings);
            await h.Configuration.StartAsync(default);
            await h.SetTelephonyPermissionAsync(true);
            h.State = new(h.Fixture.Application, clock ?? TimeProvider.System, h.Configuration) { Runtime = h.Fixture.Source };
            h.State.PublishCatalog([new(h.Fixture.A, "Firma A"), new(h.Fixture.B, "Firma B")], AppAutomationCatalog.BaseViews, h.Fixture.Source.ActivePluginId, true);
            h.Adapter = new(h.Fixture.Service, h.Fixture.Service, h.State);
            await h.Adapter.StartAsync(default); h.State.Ready();
            var services = new ServiceCollection(); services.AddSingleton<IAutomationEnvironment>(h.State);
            services.AddSingleton<IPartySearch, NoSearch>(); services.AddSingleton<IAutomationPresentation>(h.Presentation);
            services.AddSingleton<IAutomationTelephony>(h.Adapter); services.AddWawiAutomation(new() { CommandTimeout = timeout ?? TimeSpan.FromSeconds(3) });
            h.Services = services.BuildServiceProvider(); h.App = h.NewClient();
            using var catalog = System.Text.Json.JsonDocument.Parse(h.App.GetCompaniesJson());
            h.Company = catalog.RootElement.GetProperty("Items")[0].GetProperty("Key").GetString()!;
            return h;
        }
        internal async Task SetTelephonyPermissionAsync(bool allowed)
        {
            var saved = await Settings.LoadAsync();
            await Settings.SaveAsync(saved.Options with { User = saved.Options.User with { AllowComTelephony = allowed } }, saved);
        }
        internal async Task SetIncomingPermissionAsync(bool allowed)
        {
            var saved = await Settings.LoadAsync();
            await Settings.SaveAsync(saved.Options with { User = saved.Options.User with { AllowComIncomingCalls = allowed } }, saved);
        }
        public async ValueTask DisposeAsync()
        {
            await Services.DisposeAsync(); await Adapter.StopAsync(default); await Fixture.DisposeAsync();
            await Configuration.StopAsync(default);
            Profile.Delete(recursive: true);
        }
    }
    internal sealed class NoPresentation : IAutomationPresentation
    {
        internal int Shown;
        public Task ShowAsync(PresentationRequest request, CancellationToken token) { Shown++; throw new AssertFailedException("No UI expected."); }
    }
    private sealed class NoSearch : IPartySearch
    { public Task<PartySearchResult> SearchAsync(PartySearchQuery query, CancellationToken token = default) => throw new AssertFailedException("No party query expected."); }
}
