using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.App.Views;

public partial class CallControlPanel
{
    private bool _refreshingAudio;
    private int? _pendingVolume;
    private int? _pendingMicrophoneVolume;
    private Guid? AudioCallId => ConferenceActive ? _call?.Id : ConsultationCallId ?? _call?.Id;

    private bool CanControlAudio => !_disposed && _stopTask is null && !_lifetime.IsCancellationRequested
        && _call?.State is CallState.Connected or CallState.Held && _telephony is IConversationAudioService;

    private void AudioTimer_Tick(object? sender, EventArgs e) => UpdateAudio();

    private void UpdateAudio()
    {
        if (_disposed) return;
        var canControlAudio = CanControlAudio;
        audioTimer.Enabled = canControlAudio && Visible;
        var audio = canControlAudio && AudioCallId is { } id ? ((IConversationAudioService)_telephony!).GetAudio(id) : null;
        conversationVolume.Enabled = microphoneVolume.Enabled = audio is not null;
        if (audio is null || ConsultationCallId is null && _call?.State != CallState.Connected)
        {
            microphonePeak.Clear();
            playbackPeak.Clear();
        }
        else
        {
            microphonePeak.Position = audio.MicrophonePeakPercent;
            playbackPeak.Position = audio.PlaybackPeakPercent;
            microphonePeak.SetSpectrum(audio.MicrophoneSpectrum.AsSpan());
            playbackPeak.SetSpectrum(audio.PlaybackSpectrum.AsSpan());
        }
        if (audio is null)
        {
            muteMicrophone.Enabled = false;
            return;
        }

        _refreshingAudio = true;
        try
        {
            if (!_audioOperation.IsRunning)
            {
                conversationVolume.Value = audio.PlaybackVolumePercent;
                microphoneVolume.Value = audio.MicrophoneVolumePercent;
            }
            var text = audio.MicrophoneMuted ? "Stumm aufheben" : "Stummschalten";
            var description = audio.MicrophoneMuted ? "Mikrofon einschalten" : "Mikrofon stummschalten";
            muteMicrophone.ToolTip = muteMicrophone.AccessibleName = description;
            if (muteMicrophone.Text != text) muteMicrophone.Text = text;
            muteMicrophone.Enabled = !_audioOperation.IsRunning;
        }
        finally { _refreshingAudio = false; }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (audioTimer is not null && _audioOperation is not null) UpdateAudio();
    }

    private async void ConversationVolume_EditValueChanged(object? sender, EventArgs e)
    {
        if (_refreshingAudio || !CanControlAudio) return;
        _pendingVolume = Math.Clamp(conversationVolume.Value, 0, 100);
        if (!_audioOperation.IsRunning) await ApplyAudioAsync(null);
    }

    private async void MicrophoneVolume_EditValueChanged(object? sender, EventArgs e)
    {
        if (_refreshingAudio || !CanControlAudio) return;
        _pendingMicrophoneVolume = Math.Clamp(microphoneVolume.Value, 0, 100);
        if (!_audioOperation.IsRunning) await ApplyAudioAsync(null);
    }

    private async void MuteMicrophone_Click(object? sender, EventArgs e) => await ToggleMicrophoneMuteAsync();

    internal async Task ToggleMicrophoneMuteAsync()
    {
        if (!CanControlAudio || _audioOperation.IsRunning || AudioCallId is not { } callId) return;
        var audio = ((IConversationAudioService)_telephony!).GetAudio(callId);
        if (audio is not null) await ApplyAudioAsync(!audio.MicrophoneMuted);
    }

    private async Task ApplyAudioAsync(bool? muted)
    {
        var audio = (IConversationAudioService)_telephony!;
        if (AudioCallId is not { } callId) return;
        await _audioOperation.RunAsync(async token =>
        {
            muteMicrophone.Enabled = false;
            if (muted is { } value) await audio.SetMicrophoneMutedAsync(callId, value, token);
            while (CanControlAudio && AudioCallId == callId && (_pendingVolume.HasValue || _pendingMicrophoneVolume.HasValue))
            {
                var playback = _pendingVolume;
                var microphone = _pendingMicrophoneVolume;
                _pendingVolume = null;
                _pendingMicrophoneVolume = null;
                if (playback is { } volume) await audio.SetPlaybackVolumeAsync(callId, volume, token);
                if (microphone is { } strength) await audio.SetMicrophoneVolumeAsync(callId, strength, token);
            }
            if (!_disposed && !_lifetime.IsCancellationRequested) ShowStatus();
        });
        _pendingVolume = null;
        _pendingMicrophoneVolume = null;
        UpdateAudio();
    }
}
