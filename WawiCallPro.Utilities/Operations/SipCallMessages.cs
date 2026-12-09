using Microsoft.Extensions.Logging;

namespace WawiCallPro.Utilities.Operations;

/// <summary>Call diagnostics built from protocol codes without copying the peer's reason text.</summary>
public static class SipCallMessages
{
    /// <summary>Reports that the peer ended an incoming call shortly after it was answered.</summary>
    public static void WriteEarlyRemoteBye(ILogger logger, TimeSpan elapsed, int? sipStatus, int? q850Cause)
    {
        var codes = new List<string>(2);
        if (sipStatus is >= 100 and <= 699) codes.Add($"SIP {sipStatus}");
        if (q850Cause is >= 0 and <= 127) codes.Add($"Q.850 {q850Cause}");
        var reason = codes.Count > 0 ? string.Join(", ", codes) : "kein numerischer Grundcode";
        var record = new OperationEvents.SafeOperationRecord(OperationEvent.SipIncomingCallEndedImmediately)
        {
            SipCallSummary = $"Die SIP-Gegenstelle hat den eingehenden Anruf {elapsed.TotalMilliseconds:0} ms nach Annahme beendet ({reason})."
        };
        OperationEvents.Write(logger, record);
    }

    /// <summary>Returns the display-safe summary from the closed SIP call event.</summary>
    public static string? Get(OperationEvent operation, object? state) =>
        operation == OperationEvent.SipIncomingCallEndedImmediately
            ? (state as OperationEvents.SafeOperationRecord)?.SipCallSummary : null;
}
