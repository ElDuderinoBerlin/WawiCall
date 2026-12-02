using Microsoft.Extensions.Logging;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.Telephony.Sip;

public sealed partial class SipTelephonyService
{
    private async Task TryAutoAnswerAsync(Agent agent)
    {
        var incoming = agent.State?.Current;
        var ringTimeout = _account?.Connection.RingTimeoutSeconds ?? 0;
        if (_phoneNumbers is null || incoming is not { State: CallState.Ringing,
                RemoteAddress: { Presentation: NumberPresentation.Available, OriginalValue: { } number } }
            || number.Any(character => !char.IsAsciiDigit(character) && character is not ('+' or ' ' or '-' or '(' or ')'))) return;
        var stopping = agent.Stopping.Token;
        try
        {
            var rule = (await _settings.LoadAsync(stopping).ConfigureAwait(false)).Options.IncomingCalls;
            var waitSeconds = rule.RingsBeforeAnswer * IncomingCallSettings.SecondsPerRing;
            if (rule.RingsBeforeAnswer <= 0 || rule.CallerPatterns.IsDefaultOrEmpty || waitSeconds >= ringTimeout) return;
            var e164 = _phoneNumbers.Parse(number, rule.DefaultRegion).E164;
            if (e164 is null || !rule.MatchesCaller(e164)) return;
            var remaining = incoming.StateChangedAtUtc + TimeSpan.FromSeconds(waitSeconds) - _clock.GetUtcNow();
            if (remaining > TimeSpan.Zero) await Task.Delay(remaining, _clock, stopping).ConfigureAwait(false);
            var current = (await _settings.LoadAsync(stopping).ConfigureAwait(false)).Options.IncomingCalls;
            if (stopping.IsCancellationRequested || agent.State?.Current.State != CallState.Ringing
                || current.RingsBeforeAnswer != rule.RingsBeforeAnswer || current.DefaultRegion != rule.DefaultRegion
                || !current.MatchesCaller(e164)) return;
            await AnswerAsync(agent.Id, stopping).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        catch (TelephonyException) when (stopping.IsCancellationRequested || agent.State?.Current.State != CallState.Ringing) { }
        catch (Exception) { _log.LogWarning("Die automatische Anrufannahme ist fehlgeschlagen."); }
    }
}
