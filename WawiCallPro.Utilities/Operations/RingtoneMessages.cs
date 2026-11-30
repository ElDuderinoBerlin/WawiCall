namespace WawiCallPro.Utilities.Operations;

public static class RingtoneMessages
{
    public static string? Get(OperationEvent operation) => operation switch
    {
        OperationEvent.RingtoneSettingsUnavailable => "Der Klingelton bleibt aus, weil die gespeicherten Audioeinstellungen nicht geladen werden konnten.",
        OperationEvent.RingtonePlaybackFailed => "Der Klingelton konnte auf der gewählten Klingelausgabe nicht abgespielt werden.",
        OperationEvent.AudioDeviceFallbackActive => "Ein bevorzugtes Audiogerät fehlt. Für diese Audiowiedergabe oder das Mikrofon steht ein früher gewähltes Ersatzgerät bereit.",
        OperationEvent.AudioDeviceUnavailable => "Ein bevorzugtes Audiogerät fehlt und für dieselbe Funktion ist kein früher gewähltes Gerät verfügbar.",
        OperationEvent.AudioDevicePreferredAvailable => "Die bevorzugten Audiogeräte sind wieder verfügbar.",
        _ => null
    };
}
