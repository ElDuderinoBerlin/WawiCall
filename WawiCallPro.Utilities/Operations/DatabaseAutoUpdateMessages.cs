namespace WawiCallPro.Utilities.Operations;

public static class DatabaseAutoUpdateMessages
{
    public static string? Get(OperationEvent operation) => operation switch
    {
        OperationEvent.DatabaseAutoUpdateStarted => "Ein Schema-Update für die Kommunikationsdatenbank wird automatisch vorbereitet.",
        OperationEvent.DatabaseAutoUpdateSucceeded => "Die Kommunikationsdatenbank wurde automatisch aktualisiert.",
        OperationEvent.DatabaseAutoUpdateCheckFailed => "Die automatische Schemaprüfung ist fehlgeschlagen. Prüfen Sie die Kommunikationsdatenbank unter „Datenbank → Datenbank einrichten“.",
        OperationEvent.DatabaseAutoUpdateBackupFailed => "Die Sicherung der Kommunikationsdatenbank ist fehlgeschlagen. Prüfen Sie Speicherplatz und Schreibrechte im WawiCallPro-Profil.",
        OperationEvent.DatabaseAutoUpdateMigrationFailed => "Das automatische Schema-Update ist fehlgeschlagen. Prüfen Sie den Schemastatus und die Datenbankrechte unter „Datenbank → Datenbank einrichten“.",
        _ => null
    };
}
