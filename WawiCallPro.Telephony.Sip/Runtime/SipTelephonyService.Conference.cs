using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.Telephony.Sip;

public sealed partial class SipTelephonyService : ICallConferenceService
{
    private volatile Conference? _conference;
    private volatile bool _joiningConference;

    public bool SupportsConference => _media is ISipConferenceMediaFactory;

    public bool IsConferenceActive(Guid callId) => _conference?.Includes(callId) == true;

    public Task MergeConsultationAsync(Guid callId, CancellationToken cancellationToken = default) =>
        CommandAsync(callId, async primary =>
        {
            if (_media is not ISipConferenceMediaFactory factory) throw new TelephonyException("ConferenceAudioUnavailable");
            if (!ReferenceEquals(_agent, primary) || primary.State?.Current.State != CallState.Held
                || _consultation is not { State.Current.State: CallState.Connected } second)
                throw new TelephonyException("ConferenceNotReady");

            var resumeAttempted = false;
            _joiningConference = true;
            try
            {
                await FinalizeBeforeConferenceAsync(primary, cancellationToken).ConfigureAwait(false);
                await FinalizeBeforeConferenceAsync(second, cancellationToken).ConfigureAwait(false);
                resumeAttempted = true;
                await SetDialogHoldAsync(primary, false, cancellationToken).ConfigureAwait(false);

                await EnqueueAsync(async () =>
                {
                    if (!ReferenceEquals(_consultation, second) || primary.Stopping.IsCancellationRequested
                        || second.State?.Current.State != CallState.Connected
                        || primary.Media is not { } firstMedia || second.Media is not { } secondMedia)
                        throw new TelephonyException("ConferenceNotReady");

                    _conference = new(primary.Id, second.Id, await factory.JoinAsync(firstMedia, secondMedia).ConfigureAwait(false));
                }).ConfigureAwait(false);
            }
            catch
            {
                if (resumeAttempted && ReferenceEquals(_consultation, second) && !primary.Stopping.IsCancellationRequested)
                {
                    try
                    {
                        await PauseConsultationAudioAsync(primary).ConfigureAwait(false);
                        await SetDialogHoldAsync(primary, true, primary.Stopping.Token).ConfigureAwait(false);
                    }
                    catch (Exception) when (primary.Stopping.IsCancellationRequested) { }
                    catch (Exception) { Failure("ConferenceRestoreFailed"); }
                }
                throw;
            }
            finally { _joiningConference = false; }
        }, cancellationToken);

    private static Task FinalizeBeforeConferenceAsync(Agent agent, CancellationToken token) =>
        agent.Media is ISipLiveRecordingMediaSession recording ? recording.PrepareConferenceAsync(token) : Task.CompletedTask;

    // Called on the event queue before either call's media and PCM sources are disposed.
    private async Task StopConferenceAsync(Guid callId)
    {
        if (_conference is not { } conference || !conference.Includes(callId)) return;
        _conference = null;
        try { await conference.Media.DisposeAsync().ConfigureAwait(false); }
        catch (Exception) { Failure("ConferenceAudioCleanupFailed"); }
    }

    private sealed record Conference(Guid Primary, Guid Consultation, IAsyncDisposable Media)
    {
        internal bool Includes(Guid callId) => Primary == callId || Consultation == callId;
    }
}
