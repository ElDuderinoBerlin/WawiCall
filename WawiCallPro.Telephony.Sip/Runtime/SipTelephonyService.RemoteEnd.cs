using System.Globalization;
using Microsoft.Extensions.Logging;
using SIPSorcery.SIP;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Telephony.Sip;

public sealed partial class SipTelephonyService
{
    private void CaptureEarlyRemoteBye(SIPTransport transport, SIPRequest request)
    {
        Agent? agent;
        lock (_gate) agent = ReferenceEquals(transport, _transport)
            ? FindDialogAgent(request.Header.CallId) : null;
        if (agent?.State?.Current is not { Direction: CallDirection.Incoming, State: CallState.Connected or CallState.Held,
                AnsweredAtUtc: { } answered }
            || agent.UserAgent.Dialogue is not { } dialog || request.Header.CallId != dialog.CallId
            || request.Header.To?.ToTag != dialog.LocalTag || request.Header.From?.FromTag != dialog.RemoteTag)
            return;

        var elapsed = _clock.GetUtcNow() - answered;
        if (elapsed < TimeSpan.Zero || elapsed > TimeSpan.FromSeconds(3)) return;
        var reason = request.Header.Reason ?? request.Header.GetUnknownHeaderValue("Reason");
        int? sipStatus = null, q850Cause = null;
        if (reason is { Length: > 0 and <= 1024 } && reason.IndexOf(';') is var separator && separator > 0)
        {
            var protocol = reason.AsSpan(0, separator).Trim();
            var cause = new SIPParameters(reason[separator..], ';').Get("cause");
            if (int.TryParse(cause, NumberStyles.None, CultureInfo.InvariantCulture, out var code))
            {
                if (protocol.Equals("SIP", StringComparison.OrdinalIgnoreCase) && code is >= 100 and <= 699) sipStatus = code;
                if (protocol.Equals("Q.850", StringComparison.OrdinalIgnoreCase) && code is >= 0 and <= 127) q850Cause = code;
            }
        }
        Interlocked.CompareExchange(ref agent.EarlyBye, new(request.Header.CSeq, elapsed, sipStatus, q850Cause), null);
    }

    private void ObserveByeResponse(SIPTransport transport, SIPResponse response)
    {
        if (response.Status != SIPResponseStatusCodesEnum.Ok || response.Header.CSeqMethod != SIPMethodsEnum.BYE)
            return;

        Agent? agent;
        lock (_gate) agent = ReferenceEquals(transport, _transport)
            ? FindDialogAgent(response.Header.CallId) : null;
        if (agent?.UserAgent.Dialogue is not { DialogueState: SIPDialogueStateEnum.Terminated } dialog
            || response.Header.CallId != dialog.CallId || response.Header.To?.ToTag != dialog.LocalTag
            || response.Header.From?.FromTag != dialog.RemoteTag)
            return;

        // The stack has accepted the remote BYE. Its hangup event normally follows, but a media
        // cleanup failure can prevent that callback. Both observations converge on one terminal state.
        LogEarlyRemoteBye(agent, response.Header.CSeq);
        _log.LogDebug("SIP-BYE der Gegenstelle bestätigt.");
        agent.Stopping.Cancel();
        (agent.Media as ISipLiveRecordingMediaSession)?.CancelPendingStart();
        Queue(() => ChangeAsync(agent, agent.ShutdownRequested ? CallState.Failed : CallState.Ended,
            agent.ShutdownRequested ? CallEndReason.Interrupted : agent.TransferAccepted ? CallEndReason.Transferred : CallEndReason.RemoteHangup));
    }

    private void LogEarlyRemoteBye(Agent agent, int? sequence = null)
    {
        if (Interlocked.Exchange(ref agent.EarlyBye, null) is { } bye && (sequence is null || bye.Sequence == sequence))
            SipCallMessages.WriteEarlyRemoteBye(_log, bye.Elapsed, bye.SipStatus, bye.Q850Cause);
    }

    private Agent? FindDialogAgent(string callId) =>
        _agent?.UserAgent.Dialogue?.CallId == callId ? _agent
        : _consultation?.UserAgent.Dialogue?.CallId == callId ? _consultation : null;

    private sealed record EarlyRemoteBye(int Sequence, TimeSpan Elapsed, int? SipStatus, int? Q850Cause);
}
