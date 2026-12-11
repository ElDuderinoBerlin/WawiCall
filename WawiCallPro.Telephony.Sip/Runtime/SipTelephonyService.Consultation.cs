using System.Collections.Concurrent;
using SIPSorcery.Media;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.Telephony.Sip;

public sealed partial class SipTelephonyService : ICallConsultationService
{
    private readonly ConcurrentDictionary<Guid, Guid> _consultationParents = new();
    private volatile Agent? _consultation;
    private volatile bool _startingConsultation;

    public Guid? GetConsultationCallId(Guid callId)
    {
        lock (_gate) return _agent?.Id == callId ? _consultation?.Id : null;
    }

    public bool IsConsultationCall(Guid callId) => _consultationParents.ContainsKey(callId);

    // Both agent slots are read or changed under the same gate as the registration transport.
    private Agent? FindAgent(Guid id) => _agent?.Id == id ? _agent : _consultation?.Id == id ? _consultation : null;

    public async Task<Guid> StartConsultationAsync(Guid callId, string destination, CancellationToken cancellationToken = default)
    {
        var target = Destination(destination);
        await _commands.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Agent primary;
            lock (_gate)
            {
                primary = RequireReadyAgent();
                if (primary.Id != callId || primary.State?.Current.State != CallState.Connected)
                    throw new TelephonyException("NotConnected");
                if (_consultation is not null) throw new TelephonyException("Busy");
            }

            Agent? second = null;
            _startingConsultation = true;
            try
            {
                // Pausing playback can invalidate the WASAPI loopback timeline of an active recording.
                await FinalizeBeforeConferenceAsync(primary, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                await PauseConsultationAudioAsync(primary).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                await SetDialogHoldAsync(primary, true, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                var audio = primary.Media?.ConversationAudio?.GetAudio();
                await EnqueueAsync(async () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    lock (_gate)
                    {
                        if (!ReferenceEquals(_agent, primary) || primary.Stopping.IsCancellationRequested
                            || primary.State?.Current.State != CallState.Held)
                            throw new TelephonyException("CallNotActive");

                        second = CreateAgent();
                        second.ConsultationAudioSettings = audio;
                        Begin(second, CallDirection.Outgoing, destination, primary.State.Current.Company);
                        _consultationParents[second.Id] = primary.Id;
                        _consultation = second;
                    }
                    await PublishAsync(second).ConfigureAwait(false);
                    await ChangeAsync(second, CallState.Dialing).ConfigureAwait(false);
                }).ConfigureAwait(false);
                var outgoing = second!;
                Track(() => PlaceCallAsync(outgoing, target));
                return outgoing.Id;
            }
            catch
            {
                if (second is not null) await EnqueueAsync(() => EndConsultationAsync(second)).ConfigureAwait(false);
                await TryReturnToPrimaryAsync(primary).ConfigureAwait(false);
                throw;
            }
            finally { _startingConsultation = false; }
        }
        finally { _commands.Release(); }
    }

    public Task CancelConsultationAsync(Guid callId, CancellationToken cancellationToken = default) =>
        CommandAsync(callId, async primary =>
        {
            if (!ReferenceEquals(_agent, primary)) throw new TelephonyException("CallNotActive");
            if (_consultation is { } second)
                await EnqueueAsync(() => EndConsultationAsync(second)).ConfigureAwait(false);
            await ReturnToPrimaryAsync(primary).ConfigureAwait(false);
        }, cancellationToken);

    private async Task EndConsultationAsync(Agent second, bool shutdown = false)
    {
        if (second.State?.Current.State is null or CallState.Ended or CallState.Failed) return;
        second.ShutdownRequested = shutdown;
        second.LocalHangupRequested = true;
        try
        {
            lock (_gate)
            {
                if (second.UserAgent.IsCallActive) second.UserAgent.Hangup();
                else second.UserAgent.Cancel();
            }
        }
        finally
        {
            await ChangeAsync(second, shutdown ? CallState.Failed : CallState.Ended,
                shutdown ? CallEndReason.Interrupted : LocalHangupReason(second.State.Current)).ConfigureAwait(false);
        }
    }

    private Task EndConsultationForShutdownAsync(Agent second) =>
        EnqueueAsync(() => EndConsultationAsync(second, shutdown: true));

    private async Task RetireCallAgentAsync(Agent agent)
    {
        Agent? primary = null;
        Agent? second = null;
        var wasPrimary = false;
        lock (_gate)
        {
            if (ReferenceEquals(_consultation, agent))
            {
                _consultation = null;
                if (!_stopping) primary = _agent;
            }
            else if (ReferenceEquals(_agent, agent))
            {
                wasPrimary = true;
                _agent = null;
                second = _consultation;
            }
            else if (!_conferenceSuccessors.ContainsKey(agent.Id)) return;

        }
        try { agent.UserAgent.Dispose(); }
        catch { Failure("CallCleanupFailed"); }

        if (primary is not null) Track(() => ReturnAfterConsultationAsync(primary));
        if (!wasPrimary) return;

        try
        {
            if (second is not null) await EndConsultationAsync(second, shutdown: _stopping).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
                if (!_stopping && ReferenceEquals(_transport, agent.Transport)) _agent = CreateAgent();
        }
    }

    private async Task ReturnAfterConsultationAsync(Agent primary)
    {
        try { await _commands.WaitAsync(primary.Stopping.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        try { await TryReturnToPrimaryAsync(primary).ConfigureAwait(false); }
        finally { _commands.Release(); }
    }

    private async Task TryReturnToPrimaryAsync(Agent primary)
    {
        try { await ReturnToPrimaryAsync(primary).ConfigureAwait(false); }
        catch (Exception) when (primary.Stopping.IsCancellationRequested || _stopping) { }
        catch (Exception) { Failure("ConsultationResumeFailed"); }
    }

    private async Task ReturnToPrimaryAsync(Agent primary)
    {
        if (_stopping || !ReferenceEquals(_agent, primary) || primary.Stopping.IsCancellationRequested || _consultation is not null)
            return;
        if (primary.State?.Current.State == CallState.Held || primary.UserAgent.IsOnLocalHold)
            await SetDialogHoldAsync(primary, false, primary.Stopping.Token).ConfigureAwait(false);
        await RestoreConsultationAudioAsync(primary).ConfigureAwait(false);
    }

    private static async Task PauseConsultationAudioAsync(Agent primary)
    {
        if (primary.Media?.Session is not VoIPMediaSession session) return;
        primary.ConsultationAudioPaused = true;
        if (session.Media.AudioSource is { } source) await source.PauseAudio().ConfigureAwait(false);
        if (session.Media.AudioSink is { } sink) await sink.PauseAudioSink().ConfigureAwait(false);
    }

    private static async Task RestoreConsultationAudioAsync(Agent primary)
    {
        if (!primary.ConsultationAudioPaused || primary.Media?.Session is not VoIPMediaSession session) return;
        if (session.Media.AudioSink is { } sink) await sink.ResumeAudioSink().ConfigureAwait(false);
        if (session.Media.AudioSource is { } source) await source.ResumeAudio().ConfigureAwait(false);
        primary.ConsultationAudioPaused = false;
    }
}
