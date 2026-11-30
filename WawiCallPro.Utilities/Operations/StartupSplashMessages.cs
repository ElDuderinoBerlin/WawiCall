namespace WawiCallPro.Utilities.Operations;

public static class StartupSplashMessages
{
    public static string? Get(OperationEvent operation, Exception? exception)
    {
        var summary = operation switch
        {
            OperationEvent.StartupSplashOpenFailed when exception is TimeoutException =>
                "Die Startanzeige war innerhalb von 10 Sekunden nicht bereit.",
            OperationEvent.StartupSplashOpenFailed => "Die Startanzeige konnte nicht geöffnet werden.",
            OperationEvent.StartupSplashLoopFailed => "Der UI-Thread der Startanzeige wurde mit einem Fehler beendet.",
            OperationEvent.StartupSplashCloseTimedOut => "Die Startanzeige wurde nach der Schließanforderung nicht innerhalb von 10 Sekunden beendet.",
            OperationEvent.StartupSplashCloseFailed => "Die Startanzeige konnte nicht regulär geschlossen werden.",
            _ => null
        };
        return summary is null || exception is null
            ? summary
            : $"{summary} {exception.GetType().Name} (0x{exception.HResult:X8})";
    }
}
