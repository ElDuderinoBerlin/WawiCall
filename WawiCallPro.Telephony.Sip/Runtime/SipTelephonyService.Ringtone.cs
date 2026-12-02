using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Telephony.Sip;

public sealed partial class SipTelephonyService
{
    // The call event loop owns both start and stop. The sound device runs independently of SIP.
    private void StartRingtone(Agent agent)
    {
        if (_ringtone is not { } player || agent.ShutdownRequested) return;

        var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var playback = Task.Run(async () =>
        {
            try
            {
                var settings = (await _settings.LoadAsync(token).ConfigureAwait(false)).Options.Devices;
                if (settings.RingVolumePercent > 0) await player.PlayAsync(settings, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (ConfigurationException error) { OperationEvents.Write(_log, OperationEvent.RingtoneSettingsUnavailable, error); }
            catch (Exception error) { OperationEvents.Write(_log, OperationEvent.RingtonePlaybackFailed, error); }
        }, token);
        agent.Ringtone = (cancellation, playback);
    }

    private static async Task StopRingtoneAsync(Agent agent)
    {
        if (agent.Ringtone is not { } ringtone) return;
        agent.Ringtone = null;

        using var cancellation = ringtone.Cancellation;
        await cancellation.CancelAsync().ConfigureAwait(false);
        try { await ringtone.Playback.ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }
}
