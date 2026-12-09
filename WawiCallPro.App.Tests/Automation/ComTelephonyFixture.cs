using System.Collections.Immutable;
using WawiCallPro.App.Hosting;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Interfaces.Plugins;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Hosting;
using WawiCallPro.Utilities.Licensing;
using WawiCallPro.Utilities.Operations;
using WawiCallPro.Utilities.Plugins;

namespace WawiCallPro.App.Tests;

/// <summary>Only synthetic identities and an in-memory telephone backend; never opens a SIP transport or audio device.</summary>
internal sealed class ComTelephonyFixture : IAsyncDisposable
{
    internal readonly ApplicationDescriptor Application = ApplicationDescriptor.FromAssembly(typeof(MainForm).Assembly);
    internal readonly LicenseProbe License = new();
    internal readonly InstallationProbe Installation = new();
    internal readonly Backend Phone = new();
    internal readonly RuntimeFailureState Failures = new();
    internal readonly Runtime Source;
    internal readonly CompanyStore Companies = new();
    internal readonly CompanyKey A, B;
    internal readonly AppTelephonyService Service;
    internal readonly AppTelephonyAccess Access;
    internal ComTelephonyFixture()
    {
        var line = Enum.Parse<LexwareProductLine>(Application.ProductLine);
        A = new(line, "installation-A", "1"); B = new(line, "installation-B", "1");
        Source = new(line, [new(A, "Firma A"), new(B, "Firma B")]);
        Access = new(License, new("fixture", Guid.NewGuid(), "1.0", true), Installation, Source, Application, Failures);
        Service = new(Phone, Phone, Access, Companies, TimeProvider.System);
    }
    public ValueTask DisposeAsync() => Service.DisposeAsync();
    internal sealed class CompanyStore : ICompanyRepository
    {
        internal ICompanyRepository? BackingRepository;
        private readonly Dictionary<CompanyKey, StoredCompany> _items = [];

        public Task<StoredCompany?> GetAsync(CompanyKey key, CancellationToken token = default) =>
            BackingRepository?.GetAsync(key, token) ?? Task.FromResult(_items.GetValueOrDefault(key));

        public Task<StoredCompany> WriteAsync(CompanyWrite write, CancellationToken token = default)
        {
            if (BackingRepository is { } repository) return repository.WriteAsync(write, token);
            token.ThrowIfCancellationRequested();
            var stored = new StoredCompany(write.Company, 1, write.ObservedAtUtc, write.ObservedAtUtc);
            if (!_items.TryAdd(write.Company.Key, stored))
                throw new RepositoryConflictException(RepositoryConflictKind.AlreadyExists);
            return Task.FromResult(stored);
        }

        public Task<WawiCallPro.Interfaces.Common.Page<StoredCompany>> GetPageAsync(CompanyRepositoryQuery query, CancellationToken token = default) =>
            throw new NotSupportedException();
    }

    internal sealed class LicenseProbe : IProductLicenseService
    {
        internal LicenseStatus Status = LicenseStatus.Valid;
        internal int Checks;
        public Task<ProductLicenseSnapshot> ValidateAsync(CancellationToken token) { token.ThrowIfCancellationRequested(); Checks++; return Task.FromResult(new ProductLicenseSnapshot(Status)); }
        public Task<ProductLicenseSnapshot> ActivateAsync(string key, CancellationToken token) => throw new AssertFailedException("No activation expected.");
        public Task<ProductLicenseSnapshot> RefreshAsync(CancellationToken token) => throw new AssertFailedException("No online request expected.");
        public string GetMachineId() => "synthetic";
        public Task<string?> GetStoredLicenseNumberAsync(Guid licenseId, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
        public Task<CrashAuthentication?> GetCrashAuthenticationAsync(CancellationToken token) => Task.FromResult<CrashAuthentication?>(null);
    }
    internal sealed class InstallationProbe : ILexwareInstallation
    {
        internal LexwareInstallationState State = new(true, true, false);
        internal int Checks;
        public LexwareInstallationState Current => State;
        public LexwareInstallationState Check() { Checks++; return State; }
        public void EnsureAvailable() { if (!Check().IsAvailable) throw new LexwareUnavailableException(); }
    }
    internal sealed class Runtime(LexwareProductLine line, ImmutableArray<Company> companies)
        : IProductPluginRuntime, IProductPluginSelection, IProductPluginAvailability, IBusinessDirectory, IWawiCallPlugin
    {
        private readonly SemaphoreSlim _gate = new(1);
        internal bool Available = true;
        internal Func<CancellationToken, Task<ImmutableArray<Company>>>? Catalog;
        public bool IsLoaded => true;
        public bool CanUseActivePlugin => Available;
        public bool CanActivate(string id) => Available;
        public string? ActivePluginId { get; private set; } = "Synthetic.Lexware";
        public IReadOnlyList<ProductPluginChoice> GetAvailablePlugins() => [];
        public async Task SwitchAsync(string id, CancellationToken token = default) { await _gate.WaitAsync(token); try { ActivePluginId = id; } finally { _gate.Release(); } }
        public async Task<T> UseAsync<T>(Func<IWawiCallPlugin, CancellationToken, Task<T>> action, CancellationToken token = default)
        { await _gate.WaitAsync(token); try { return await action(this, token); } finally { _gate.Release(); } }
        public string Name => "Synthetic telephone source";
        public Version Version { get; } = new(1, 0);
        public LexwareProductLine ProductLine => line;
        public IBusinessDirectory Directory => this;
        public void Initialize(Quantarix.Plugin.Abstractions.IPluginHost host) { }
        public void Configure(IWawiCallHostServices services) { }
        public void Execute() => throw new NotSupportedException();
        public void Shutdown() { }
        public Task<ImmutableArray<Company>> GetCompaniesAsync(CancellationToken token = default) => Catalog?.Invoke(token) ?? Task.FromResult(companies);
        public Task<CapabilitySet> GetCapabilitiesAsync(CompanyKey company, CancellationToken token = default) => throw new NotSupportedException();
        public Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken token = default) => throw new NotSupportedException();
        public Task<Party?> GetPartyAsync(PartyKey party, CancellationToken token = default) => throw new NotSupportedException();
    }
    internal sealed class Backend : ITelephonyService, ITelephonyConnection, IIdleTelephonyDisconnect, ICallLineContextProvider, IDtmfReceiver
    {
        private readonly object _gate = new();
        private ImmutableArray<CallSnapshot> _calls = [];
        internal int Attempts, Connects, Disconnects, Hangups;
        internal (Guid CallId, string Destination)? Transferred;
        internal bool RegisterOnConnect = true;
        internal Func<CancellationToken, Task>? BeforeDial;
        internal Func<Task>? BeforeAnswer;
        internal Func<CallSnapshot, Task>? Persist = null;
        internal Exception? Failure = null;
        internal Exception? ConnectFailure = null;
        internal PhoneLineContext? Line = null;
        internal CancellationToken LastDialToken;
        public RegistrationSnapshot Registration { get; private set; } = new(RegistrationState.Stopped, DateTimeOffset.UtcNow);
        public string? LastFailureCode => null;
        public event EventHandler<RegistrationChangedEventArgs>? RegistrationChanged;
        public event EventHandler<CallChangedEventArgs>? CallChanged;
        public event EventHandler<DtmfReceivedEventArgs>? DtmfReceived;
        internal void EmitDtmf(char digit) => DtmfReceived?.Invoke(this, new(Guid.NewGuid(), digit, 160));
        internal int RegistrationSubscribers => RegistrationChanged?.GetInvocationList().Length ?? 0;
        internal int CallSubscribers => CallChanged?.GetInvocationList().Length ?? 0;
        public PhoneLineContext? GetLineContext(Guid id) => Line;
        public ImmutableArray<CallSnapshot> GetCalls() { lock (_gate) return _calls; }
        internal void Register(RegistrationState state) { Registration = new(state, DateTimeOffset.UtcNow); RegistrationChanged?.Invoke(this, new(Registration)); }
        internal void Register(RegistrationSnapshot registration)
        {
            Registration = registration;
            RegistrationChanged?.Invoke(this, new(registration));
        }
        public Task ConnectAsync(CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested(); Connects++;
            if (ConnectFailure is { } failure)
            {
                Registration = new(RegistrationState.Failed, DateTimeOffset.UtcNow, (failure as TelephonyException)?.Code);
                RegistrationChanged?.Invoke(this, new(Registration));
                return Task.FromException(failure);
            }
            Register(RegisterOnConnect ? RegistrationState.Registered : RegistrationState.Registering); return Task.CompletedTask;
        }
        public Task DisconnectAsync(CancellationToken token = default) { Disconnects++; Register(RegistrationState.Stopped); return Task.CompletedTask; }
        public Task DisconnectWhenIdleAsync(CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            if (GetCalls().Any(AppTelephonyService.IsActive)) throw new TelephonyException("Busy");
            return DisconnectAsync(token);
        }
        internal async Task PublishAsync(CallSnapshot call)
        {
            if (Persist is not null) await Persist(call);
            lock (_gate) _calls = _calls.Where(old => old.Id != call.Id).Append(call).ToImmutableArray();
            CallChanged?.Invoke(this, new(call));
        }
        public async Task<Guid> DialAsync(CompanyKey company, string destination, CancellationToken token = default)
        {
            Attempts++; LastDialToken = token;
            if (BeforeDial is not null) await BeforeDial(token);
            if (Failure is not null) throw Failure;
            var now = DateTimeOffset.UtcNow;
            var call = new CallSnapshot { Id = Guid.NewGuid(), Revision = 1, Company = company, Direction = CallDirection.Outgoing,
                State = CallState.Dialing, LocalAddress = new(NumberPresentation.Unknown), RemoteAddress = new(NumberPresentation.Available, destination),
                StartedAtUtc = now, StateChangedAtUtc = now };
            await PublishAsync(call); return call.Id;
        }
        public async Task HangUpAsync(Guid id, CancellationToken token = default)
        {
            var call = GetCalls().SingleOrDefault(call => call.Id == id && AppTelephonyService.IsActive(call)) ?? throw new TelephonyException("CallNotActive");
            Hangups++;
            var ended = DateTimeOffset.UtcNow;
            await PublishAsync(call with { Revision = call.Revision + 1, State = CallState.Ended, StateChangedAtUtc = ended,
                EndedAtUtc = ended, EndReason = call.State is CallState.Connected or CallState.Held ? CallEndReason.Completed
                    : call.Direction == CallDirection.Incoming ? CallEndReason.Rejected : CallEndReason.Cancelled });
        }
        public async Task AnswerAsync(Guid id, CancellationToken token = default)
        {
            if (BeforeAnswer is not null) await BeforeAnswer();
            token.ThrowIfCancellationRequested();
            var call = RequireRingingIncoming(id);
            var answered = DateTimeOffset.UtcNow;
            await PublishAsync(call with { Revision = call.Revision + 1, State = CallState.Connected,
                StateChangedAtUtc = answered, AnsweredAtUtc = answered });
        }
        public Task RejectAsync(Guid id, CancellationToken token = default)
        {
            RequireRingingIncoming(id);
            return HangUpAsync(id, token);
        }
        private CallSnapshot RequireRingingIncoming(Guid id)
        {
            var call = GetCalls().SingleOrDefault(call => call.Id == id && AppTelephonyService.IsActive(call))
                ?? throw new TelephonyException("CallNotActive");
            if (call.Direction != CallDirection.Incoming || call.State != CallState.Ringing) throw new TelephonyException("InvalidState");
            return call;
        }
        public Task HoldAsync(Guid id, CancellationToken token = default) => Task.CompletedTask;
        public Task ResumeAsync(Guid id, CancellationToken token = default) => Task.CompletedTask;
        public Task TransferAsync(Guid id, string destination, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            Transferred = (id, destination);
            return Task.CompletedTask;
        }
        public Task SendDtmfAsync(Guid id, char digit, CancellationToken token = default) => Task.CompletedTask;
    }
}
