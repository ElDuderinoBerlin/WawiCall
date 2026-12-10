using System.Collections.Concurrent;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.Telephony.Sip;

public sealed partial class SipTelephonyService : ICallConferenceService
{
    private volatile Conference? _conference;
    private volatile bool _joiningConference;
    private readonly ConcurrentDictionary<Guid, Guid> _conferenceSuccessors = new();

    public bool SupportsConference => _media is ISipConferenceMediaFactory;

    public bool IsConferenceActive(Guid callId) => _conference?.Includes(callId) == true;

    public Guid? GetConferenceSuccessor(Guid callId) =>
        _conferenceSuccessors.TryGetValue(callId, out var survivor) ? survivor : null;

    public Task SendConferenceDtmfAsync(Guid callId, Guid participantCallId, char digit, CancellationToken cancellationToken = default) =>
        SendDtmfAsync(participantCallId, digit, cancellationToken, callId);

    public Task RemoveConferenceParticipantAsync(Guid callId, Guid participantCallId, CancellationToken cancellationToken = default) =>
        CommandAsync(participantCallId, participant => EnqueueAsync(() =>
        {
            RequireConference(callId, participantCallId);
            return EndConsultationAsync(participant);
        }), cancellationToken);

    public Task EndConferenceAsync(Guid callId, CancellationToken cancellationToken = default) =>
        CommandAsync(callId, primary => EnqueueAsync(async () =>
        {
            var conference = RequireConference(callId, callId);
            if (_consultation is { } second && second.Id == conference.Consultation)
                await EndConsultationAsync(second).ConfigureAwait(false);
            await EndConsultationAsync(primary).ConfigureAwait(false);
        }), cancellationToken);

    private Conference RequireConference(Guid callId, Guid participantCallId)
    {
        if (_conference is { } conference && conference.Primary == callId && conference.Includes(participantCallId))
            return conference;
        throw new TelephonyException("ConferenceNotReady");
    }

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
        if (conference.Primary != callId) return;

        lock (_gate)
        {
            if (_stopping || _agent?.Id != callId || _consultation is not { } survivor
                || survivor.Id != conference.Consultation || survivor.Stopping.IsCancellationRequested
                || survivor.State?.Current.State is not (CallState.Connected or CallState.Held))
                return;
            _agent = survivor;
            _consultation = null;
            _conferenceSuccessors[callId] = survivor.Id;
        }
    }

    private sealed record Conference(Guid Primary, Guid Consultation, IAsyncDisposable Media)
    {
        internal bool Includes(Guid callId) => Primary == callId || Consultation == callId;
    }
}
