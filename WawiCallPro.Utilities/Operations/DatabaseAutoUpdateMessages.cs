namespace WawiCallPro.Utilities.Operations;

public static class DatabaseAutoUpdateMessages
{
    public static string? Get(OperationEvent operation) => operation switch
    {
        OperationEvent.DatabaseAutoUpdateStarted => "Die Kommunikationsdatenbank wird gesichert und automatisch aktualisiert.",
        OperationEvent.DatabaseAutoUpdateSucceeded => "Die Kommunikationsdatenbank ist aktuell. Die Sicherung liegt im Ordner „backups“ des WawiCallPro-Profils.",
        OperationEvent.DatabaseAutoUpdateCheckFailed => "Die automatische Schemaprüfung ist fehlgeschlagen. Prüfen Sie die Kommunikationsdatenbank unter „Datenbank → Datenbank einrichten“.",
        OperationEvent.DatabaseAutoUpdateBackupFailed => "Die Sicherung der Kommunikationsdatenbank ist fehlgeschlagen. Prüfen Sie Speicherplatz und Schreibrechte im WawiCallPro-Profil.",
        OperationEvent.DatabaseAutoUpdateMigrationFailed => "Das automatische Schema-Update ist fehlgeschlagen. Die Sicherung liegt im Ordner „backups“. Prüfen Sie den Schemastatus unter „Datenbank → Datenbank einrichten“.",
        _ => null
    };
}
