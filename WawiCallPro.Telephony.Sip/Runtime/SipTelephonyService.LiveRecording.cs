using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Telephony.Sip;

public sealed partial class SipTelephonyService : ILiveCallRecordingService
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, LiveRecordingSnapshot> _recordingStates = new();
    public event EventHandler<LiveRecordingChangedEventArgs>? RecordingChanged;
    public LiveRecordingSnapshot GetRecording(Guid callId) => _recordingStates.GetValueOrDefault(callId)
        ?? new(callId, null, LiveRecordingState.Idle);

    private ISipMediaSession CreateCallMedia(ConversationAudioSnapshot? audio = null) =>
        _media.Create(_account!, _devices with
        {
            RecordingReceiveSource = _configuration.ConversationDevices.RecordingReceiveSource,
            SaveRecordingOnCallEnd = _configuration.SaveRecordingOnCallEnd,
            MicrophoneMuted = audio?.MicrophoneMuted ?? _devices.MicrophoneMuted,
            MicrophoneVolumePercent = audio?.MicrophoneVolumePercent ?? _devices.MicrophoneVolumePercent,
            PlaybackVolumePercent = audio?.PlaybackVolumePercent ?? _devices.PlaybackVolumePercent
        });

    public async Task StartLiveRecordingAsync(Guid callId, CancellationToken cancellationToken = default)
    {
        OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.RecordingRequested, callId, default,
            (CallMediaField.Automatic, 0));
        Task? start = null;
        // Only the state check runs under the command lock and in the SIP event loop. Waiting for both PCM inputs
        // must neither hold back BYE, hold or DTMF of the remote party nor other commands, like the automatic start.
        await CommandAsync(callId, agent => EnqueueAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_stopping || !ReferenceEquals(_agent, agent) || agent.State?.Current.State != CallState.Connected)
                throw new TelephonyException("CallNotConnected");
            if (IsConferenceActive(callId)) throw new TelephonyException("ConferenceRecordingUnavailable");
            if (agent.AutomaticRecordingStart is { IsCompleted: false } || agent.ManualRecordingStart is { IsCompleted: false })
                throw new TelephonyException("RecordingAlreadyActive");
            start = agent.ManualRecordingStart = Task.Run(() => StartRecordingOnMediaAsync(agent, cancellationToken), CancellationToken.None);
            return Task.CompletedTask;
        }), cancellationToken).ConfigureAwait(false);
        await start!.ConfigureAwait(false);
    }

    private async Task CompleteMediaConnectionAsync(Agent agent)
    {
        await ChangeAsync(agent, CallState.Connected).ConfigureAwait(false);
        if (!_stopping && agent.State?.Current.State == CallState.Connected)
            Track(() => StartAutomaticRecordingAsync(agent));
    }

    private async Task StartAutomaticRecordingAsync(Agent agent)
    {
        var stopping = agent.Stopping.Token;
        try
        {
            var saved = await _settings.LoadAsync(stopping).ConfigureAwait(false);
            if (!saved.Options.Devices.RecordConnectedCallsAutomatically) return;

            await EnqueueAsync(() =>
            {
                if (!_stopping && !_joiningConference && !_startingConsultation && ReferenceEquals(_agent, agent)
                    && agent.State?.Current.State == CallState.Connected && !IsConferenceActive(agent.Id)
                    && agent.AutomaticRecordingStart is null && agent.ManualRecordingStart is not { IsCompleted: false } && GetRecording(agent.Id).State == LiveRecordingState.Idle)
                {
                    // Waiting for both PCM inputs must not occupy the SIP event queue.
                    OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.RecordingRequested, agent.Id, default,
                        (CallMediaField.Automatic, 1));
                    agent.AutomaticRecordingStart = Task.Run(() => StartRecordingOnMediaAsync(agent, stopping), stopping);
                }
                return Task.CompletedTask;
            }).ConfigureAwait(false);
            if (agent.AutomaticRecordingStart is { } start) await start.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested || agent.AutomaticRecordingStart is not null) { }
        catch (Exception)
        {
            if (!stopping.IsCancellationRequested && GetRecording(agent.Id).State == LiveRecordingState.Idle)
                LiveRecording_Changed(this, new(new(agent.Id, null, LiveRecordingState.Failed) { Failure = LiveRecordingFailure.Unexpected }));
        }
    }

    private async Task StartRecordingOnMediaAsync(Agent agent, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (agent.Media is not ISipLiveRecordingMediaSession media)
        {
            LiveRecording_Changed(this, new(new(agent.Id, null, LiveRecordingState.Failed) { Failure = LiveRecordingFailure.Unavailable }));
            throw new TelephonyException("RecordingUnavailable");
        }
        media.RecordingChanged -= LiveRecording_Changed;
        media.RecordingChanged += LiveRecording_Changed;
        await media.StartLiveAsync(agent.Id, token).ConfigureAwait(false);
    }

    public async Task StopLiveRecordingAsync(Guid callId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (GetRecording(callId).State == LiveRecordingState.Starting) CancelRecordingStartup(callId);
        await _commands.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (GetRecording(callId).State is LiveRecordingState.Completed or LiveRecordingState.Idle or LiveRecordingState.NotSaved) return;
            if (_calls.TryGetValue(callId, out var call) && call.State is CallState.Ended or CallState.Failed
                && GetRecording(callId).State == LiveRecordingState.Failed) return;
            var agent = GetAgent(callId);
            await EnqueueAsync(async () =>
            {
                if (GetRecording(callId) is { State: LiveRecordingState.Completed or LiveRecordingState.NotSaved } or
                    { State: LiveRecordingState.Failed, Failure: LiveRecordingFailure.Cancelled }) return;
                cancellationToken.ThrowIfCancellationRequested();
                if (agent.Media is not ISipLiveRecordingMediaSession media) throw new TelephonyException("RecordingUnavailable");
                await media.StopLiveAsync(cancellationToken).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        finally { _commands.Release(); }
    }
    private void CancelRecordingStartup(Guid callId)
    {
        ISipLiveRecordingMediaSession? media;
        lock (_gate) media = _agent?.Id == callId ? _agent.Media as ISipLiveRecordingMediaSession : null;
        media?.CancelPendingStart();
    }
    private void LiveRecording_Changed(object? sender, LiveRecordingChangedEventArgs e)
    {
        if (e.Snapshot.CallId == Guid.Empty) return;
        OperationEvents.WriteCallMediaTrace(_log, CallMediaStep.RecordingStateChanged, e.Snapshot.CallId,
            e.Snapshot.RecordingId.GetValueOrDefault(), (CallMediaField.State, (int)e.Snapshot.State),
            (CallMediaField.RecordingFailure, (int?)e.Snapshot.Failure ?? -1));
        _recordingStates[e.Snapshot.CallId] = e.Snapshot;
        foreach (var old in _recordingStates.Keys.Where(id => !_calls.ContainsKey(id) && id != e.Snapshot.CallId))
            _recordingStates.TryRemove(old, out _);
        if (e.Snapshot.State == LiveRecordingState.Failed && e.Snapshot.Failure != LiveRecordingFailure.Cancelled)
        {
            var operation = e.Snapshot.Failure switch
            {
                LiveRecordingFailure.SignalMissing => OperationEvent.LiveRecordingSignalMissing,
                LiveRecordingFailure.InputFailed => OperationEvent.LiveRecordingInputFailed,
                LiveRecordingFailure.StorageFailed => OperationEvent.LiveRecordingStorageFailed,
                LiveRecordingFailure.Unavailable => OperationEvent.LiveRecordingUnavailable,
                _ => OperationEvent.LiveRecordingFailed
            };
            OperationEvents.Write(_log, operation);
        }
        Publish(RecordingChanged, e);
    }
}
