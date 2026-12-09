using System.Globalization;
using Microsoft.Extensions.Logging;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.Utilities.Operations;

/// <summary>Allowlisted registration diagnostics without SIP headers or server response text.</summary>
public static class SipRegistrationMessages
{
    public static void WriteAccountStatus(ILogger logger, OperationEvent operation, RegistrationSnapshot registration)
    {
        if (operation is not (OperationEvent.SipRegistrationStarted or OperationEvent.SipRegistrationSucceeded))
            throw new ArgumentOutOfRangeException(nameof(operation));
        var record = new OperationEvents.SafeOperationRecord(operation) { SipTarget = AccountTarget(registration) };
        logger.Log(LogLevel.Information, new EventId((int)operation), record, null, static (state, _) => state.Event.ToString());
    }

    public static string? Get(OperationEvent operation, object? state) =>
        AppendTarget(Get(operation), (state as OperationEvents.SafeOperationRecord)?.SipTarget);

    public static string? WithAccount(string? message, RegistrationSnapshot? registration) =>
        AppendTarget(message, AccountTarget(registration));

    private static string? AppendTarget(string? message, string? target) =>
        message is not null && target is not null ? message + " · " + target : message;

    private static string? AccountTarget(RegistrationSnapshot? registration)
    {
        var profile = registration?.SipProfileName;
        if (profile is not { Length: > 0 and <= 80 } ||
            profile.Any(character => char.IsControl(character) || char.GetUnicodeCategory(character) == UnicodeCategory.Format ||
                character is '<' or '>')) profile = null;
        var host = registration?.SipHost;
        if (host is null || Uri.CheckHostName(host) == UriHostNameType.Unknown) host = null;
        return profile is not null && host is not null ? $"{profile} ({host})" : profile ?? host;
    }

    public static OperationEvent ForCode(string code) => code switch
    {
        "DatabaseNotReady" => OperationEvent.SipRegistrationDatabaseNotReady,
        "DatabaseMigrationRequired" => OperationEvent.SipRegistrationDatabaseMigrationRequired,
        "AccountMissing" => OperationEvent.SipRegistrationAccountMissing,
        "AccountInUse" => OperationEvent.SipRegistrationAccountInUse,
        "RegistrationRetry" => OperationEvent.SipRegistrationRetry,
        "RegistrationFailed" => OperationEvent.SipRegistrationFailed,
        "TlsHandshakeFailed" => OperationEvent.SipRegistrationTlsHandshakeFailed,
        _ => OperationEvent.SipRegistrationConnectionFailed
    };

    public static string? Get(OperationEvent operation) => operation switch
    {
        OperationEvent.SipRegistrationStarted => "SIP-Anmeldung läuft …",
        OperationEvent.SipRegistrationSucceeded => "SIP-Konto angemeldet.",
        OperationEvent.SipRegistrationStopped => "SIP-Konto nicht angemeldet.",
        OperationEvent.SipRegistrationDatabaseNotReady =>
            "Die SIP-Anmeldung wurde nicht gestartet. Prüfen Sie die Kommunikationsdatenbank und den Arbeitsplatz unter „Datenbank → Datenbank einrichten“.",
        OperationEvent.SipRegistrationDatabaseMigrationRequired =>
            "Die Kommunikationsdatenbank benötigt ein Schema-Update. Aktualisieren Sie sie unter „Datenbank → Datenbank einrichten“ und starten Sie die SIP-Anmeldung erneut.",
        OperationEvent.SipRegistrationAccountMissing =>
            "Für die SIP-Anmeldung fehlt ein Konto. Wählen und speichern Sie unter „Einstellungen → SIP-Konto“ ein gültiges Profil.",
        OperationEvent.SipRegistrationAccountInUse =>
            "Ein anderer lokaler Prozess verwendet dieses SIP-Konto bereits. Melden Sie das Konto dort ab und versuchen Sie es erneut.",
        OperationEvent.SipRegistrationRetry =>
            "Der SIP-Server hat die Anmeldung noch nicht bestätigt. WawiCallPro versucht es erneut.",
        OperationEvent.SipRegistrationFailed =>
            "Der SIP-Server hat die Anmeldung nicht bestätigt. Prüfen Sie Serveradresse, Transport und Kontodaten.",
        OperationEvent.SipRegistrationConnectionFailed =>
            "Die SIP-Verbindung konnte nicht aufgebaut werden. Prüfen Sie Serveradresse, Port, Transport und die lokale Netzverbindung.",
        OperationEvent.SipRegistrationTlsHandshakeFailed =>
            "Die SIP-Anmeldung über TLS ist fehlgeschlagen. Prüfen Sie, ob der Server am eingestellten Port SIP über TLS anbietet und sein Zertifikat für die Serveradresse gültig ist.",
        _ => null
    };
}
