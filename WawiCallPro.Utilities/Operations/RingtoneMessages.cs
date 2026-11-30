namespace WawiCallPro.Utilities.Operations;

public static class RingtoneMessages
{
    public static string? Get(OperationEvent operation) => operation switch
    {
        OperationEvent.RingtoneSettingsUnavailable => "Der Klingelton bleibt aus, weil die gespeicherten Audioeinstellungen nicht geladen werden konnten.",
        OperationEvent.RingtonePlaybackFailed => "Der Klingelton konnte auf der gewählten Klingelausgabe nicht abgespielt werden.",
        _ => null
    };
}
