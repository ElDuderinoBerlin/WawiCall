using System.Collections.Immutable;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.Automation;

public enum AutomationAccess { Presentation, Business, Telephony, TelephonyInitiation, IncomingCallControl }
public sealed record AutomationStatus(LexwareProductLine ProductLine, string State, bool IsVisible, string SipState, string ErrorCode = "");
public sealed record AutomationView(string Id, string Caption)
{
    public string Context { get; init; } = "";
}
public sealed record AutomationCall(Guid Id, string State);
public sealed record AutomationCurrentCall(Guid Id, CallDirection Direction, CallState State);
public sealed record AutomationSipReadiness(RegistrationState State, SipReadinessReason Reason);

public enum SipReadinessReason
{
    Ready, HostNotReady, Stopping, AccountMissing, DatabaseNotReady, NotRegistered, Registering,
    Reconnecting, RegistrationFailed, AccountInUse, CallStorageUnavailable, TlsHandshakeFailed, ConnectionFailed
}
public sealed record PresentationRequest(string ViewId, CompanyKey? Company = null, PartyKey? Party = null, string? Number = null, string ContextJson = "")
{
    public bool ActivateOnly { get; init; }
}

/// <summary>Host-owned detached catalogs and gates. Reads use already loaded snapshots, never synchronous source IO.</summary>
public interface IAutomationEnvironment
{
    AutomationStatus GetStatus();
    ImmutableArray<Company> GetCompanies();
    ImmutableArray<AutomationView> GetViews();
    void RequireAccess(AutomationAccess access, CompanyKey? company = null);
}

/// <summary>Host-specific asynchronous authorization before source reads and immediately before presentation.</summary>
public interface IAutomationBusinessAccess
{
    Task RequireAsync(CompanyKey company, CancellationToken cancellationToken);
}

internal sealed class EnvironmentBusinessAccess(IAutomationEnvironment environment) : IAutomationBusinessAccess
{
    public Task RequireAsync(CompanyKey company, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        environment.RequireAccess(AutomationAccess.Business, company);
        return Task.CompletedTask;
    }
}

/// <summary>Presentation adapter supplied by the UI host. It must preserve ownership, modal dialogs and dirty drafts.</summary>
public interface IAutomationPresentation
{
    Task ShowAsync(PresentationRequest request, CancellationToken cancellationToken);
}

/// <summary>Telephony adapter supplied by the host; applies the same readiness and single-call rules as its UI.</summary>
public interface IAutomationTelephony
{
    Task ConnectAsync(CancellationToken cancellationToken);
    Task DisconnectAsync(CancellationToken cancellationToken) => throw new AutomationFault(AutomationFailure.NotSupported);
    AutomationSipReadiness GetSipReadiness() => throw new AutomationFault(AutomationFailure.NotSupported);
    Task<Guid> DialAsync(CompanyKey company, string destination, CancellationToken cancellationToken);
    Task HangUpAsync(Guid callId, CancellationToken cancellationToken);
    AutomationCall GetCall(Guid callId);
    ImmutableArray<AutomationCurrentCall> GetCurrentCalls() => throw new AutomationFault(AutomationFailure.NotSupported);
    Task AnswerAsync(Guid callId, CancellationToken token) => throw new AutomationFault(AutomationFailure.NotSupported);
    Task RejectAsync(Guid callId, CancellationToken token) => throw new AutomationFault(AutomationFailure.NotSupported);
    Task SendDtmfAsync(Guid callId, char digit, CancellationToken token) => throw new AutomationFault(AutomationFailure.NotSupported);
    Task SetMicrophoneMutedAsync(Guid callId, bool muted, CancellationToken token) => throw new AutomationFault(AutomationFailure.NotSupported);
    Task HoldAsync(Guid callId, CancellationToken token) => throw new AutomationFault(AutomationFailure.NotSupported);
    Task ResumeAsync(Guid callId, CancellationToken token) => throw new AutomationFault(AutomationFailure.NotSupported);
    Task TransferAsync(Guid callId, string destination, CancellationToken token) => throw new AutomationFault(AutomationFailure.NotSupported);
}

/// <summary>Bounded in-memory requests. Completed entries and their deduplication keys remain until Retention expires.</summary>
public sealed record AutomationOptions
{
    public int MaximumOperations { get; init; } = 128;
    public TimeSpan Retention { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(30);
    internal void Validate()
    {
        if (MaximumOperations is < 1 or > 4096 || Retention <= TimeSpan.Zero || Retention > TimeSpan.FromDays(1)
            || CommandTimeout <= TimeSpan.Zero || CommandTimeout > TimeSpan.FromMinutes(5)) throw new ArgumentOutOfRangeException(nameof(AutomationOptions));
    }
}

public enum AutomationFailure
{
    InvalidArgument = 0, NotFound = 1, Ambiguous = 2, AccessDenied = 3, NotReady = 4, NotSupported = 5,
    Conflict = 6, Busy = 7, ProviderUnavailable = 8, Timeout = 9, Stopping = 10, CallStateConflict = 11, PeerRejected = 12
}

/// <summary>Only fixed safe messages cross the automation boundary. Provider exceptions are never sent to clients.</summary>
public sealed class AutomationFault(AutomationFailure failure) : Exception(MessageFor(failure))
{
    public AutomationFailure Failure { get; } = failure;
    public static string MessageFor(AutomationFailure failure) => failure switch
    {
        AutomationFailure.InvalidArgument => "Ungültige Automationsparameter.",
        AutomationFailure.NotFound => "Datensatz oder Auftrag nicht gefunden.",
        AutomationFailure.Ambiguous => "Die Datensatznummer ist im Mandanten nicht eindeutig.",
        AutomationFailure.AccessDenied => "Zugriff auf diese Funktion oder diesen Mandanten ist gesperrt.",
        AutomationFailure.NotReady => "Die Anwendung oder Verbindung ist noch nicht bereit.",
        AutomationFailure.NotSupported => "Diese Ansicht oder Funktion wird nicht angeboten.",
        AutomationFailure.Conflict => "Die Request-ID gehört zu einem anderen Auftrag.",
        AutomationFailure.Busy => "Die Aktion ist derzeit belegt. Laufende Vorgänge oder Gespräche prüfen.",
        AutomationFailure.Timeout => "Die Bearbeitungsfrist ist abgelaufen. Den vorhandenen Auftrag prüfen, bevor erneut gewählt wird.",
        AutomationFailure.Stopping => "Die Anwendung wird beendet.",
        AutomationFailure.CallStateConflict => "Der aktuelle Gesprächszustand lässt diese Aktion nicht zu.",
        AutomationFailure.PeerRejected => "Die SIP-Gegenstelle hat die Aktion abgelehnt.",
        _ => "Die Datenquelle oder Funktion ist derzeit nicht verfügbar."
    };
}
