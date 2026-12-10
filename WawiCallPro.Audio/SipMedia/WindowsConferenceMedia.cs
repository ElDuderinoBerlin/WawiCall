using Microsoft.Extensions.Logging;
using SIPSorcery.Media;
using SIPSorceryMedia.Abstractions;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Telephony.Sip;

namespace WawiCallPro.Audio;

internal sealed class WindowsConferenceMedia : IAsyncDisposable
{
    private readonly Leg _first;
    private readonly Leg _second;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;
    private readonly ConferencePcmMixer _mixer = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();
    private IConversationPcmSubscription? _firstInput;
    private IConversationPcmSubscription? _secondInput;
    private Task _worker = Task.CompletedTask;
    private Task? _dispose;

    private WindowsConferenceMedia(Leg first, Leg second, TimeProvider clock, ILogger log)
    {
        _first = first;
        _second = second;
        _clock = clock;
        _log = log;
    }

    internal static async Task<IAsyncDisposable> JoinAsync(ISipMediaSession first, ISipMediaSession second,
        TimeProvider clock, ILogger log)
    {
        var link = new WindowsConferenceMedia(Leg.From(first), Leg.From(second), clock, log);
        try
        {
            // The first endpoint already owns the selected devices. Release the second before opening the mix.
            link._second.Audio.SetConferenceRoute(ConferenceAudioRoute.RemoteOnly);
            link._first.Audio.SetConferenceRoute(ConferenceAudioRoute.Local);
            link._firstInput = link._first.Audio.ConferencePcmSource.Subscribe(new Input(link._mixer, 1, useMicrophone: true));
            link._secondInput = link._second.Audio.ConferencePcmSource.Subscribe(new Input(link._mixer, 2, useMicrophone: false));
            await link._first.Audio.ResumeAudioSink().ConfigureAwait(false);
            await link._first.Audio.ResumeAudio().ConfigureAwait(false);
            link._worker = Task.Run(link.RunAsync);
            return link;
        }
        catch
        {
            await link.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task RunAsync()
    {
        var local = new short[ConferencePcmMixer.FrameSamples];
        var first = new short[ConferencePcmMixer.FrameSamples];
        var second = new short[ConferencePcmMixer.FrameSamples];
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(ConferencePcmMixer.FrameMilliseconds), _clock);
        try
        {
            while (await timer.WaitForNextTickAsync(_stopping.Token).ConfigureAwait(false))
            {
                _mixer.Read(local, first, second, _first.Audio.ConferenceMicrophoneEnabled);
                _first.Output.Write(_first, first, static (leg, samples) => leg.Send(samples), _log);
                _second.Output.Write(_second, second, static (leg, samples) => leg.Send(samples), _log);
                _first.Playback.Write(_first, local, static (leg, samples) => leg.Audio.PlayConferencePcm(samples), _log);
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { }
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate) return new(_dispose ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        try
        {
            await _worker.ConfigureAwait(false);
            if (_firstInput is not null) await _firstInput.DisposeAsync().ConfigureAwait(false);
            if (_secondInput is not null) await _secondInput.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            // The first endpoint owns the local controls throughout the conference.
            var localSettings = _first.Audio.GetAudio();
            _second.Audio.SetMicrophoneMuted(localSettings.MicrophoneMuted);
            _second.Audio.SetMicrophoneVolume(localSettings.MicrophoneVolumePercent);
            _second.Audio.SetPlaybackVolume(localSettings.PlaybackVolumePercent);
            _second.Audio.SetConferenceRoute(ConferenceAudioRoute.Normal);
            _first.Audio.SetConferenceRoute(ConferenceAudioRoute.Normal);
            _second.Dispose();
            _first.Dispose();
            _stopping.Dispose();
        }
    }

    private sealed class Input(ConferencePcmMixer mixer, int remote, bool useMicrophone) : IConversationPcmObserver
    {
        public bool TryObserve(ConversationAudioSide side, int sampleRate, int channels, ReadOnlySpan<short> samples)
        {
            if (side == ConversationAudioSide.Received) mixer.Write(remote, sampleRate, channels, samples);
            else if (side == ConversationAudioSide.Sent && useMicrophone) mixer.Write(0, sampleRate, channels, samples);
            return true;
        }
    }

    private sealed class Leg(VoIPMediaSession session, RecoveringConversationAudio audio) : IDisposable
    {
        private readonly short[] _narrowband = new short[ConferencePcmMixer.FrameSamples / 2];
        private AudioEncoder? _encoder;
        internal RecoveringConversationAudio Audio { get; } = audio;
        internal OutputGuard Output { get; } = new("SIP-Audio");
        internal OutputGuard Playback { get; } = new("Lautsprecher");

        internal static Leg From(ISipMediaSession owner)
        {
            if (owner.Session is not VoIPMediaSession session || session.Media.AudioSource is not RecoveringConversationAudio endpoint
                || endpoint.ConferenceSendFormat is null)
                throw new TelephonyException("ConferenceAudioUnavailable");
            return new(session, endpoint);
        }

        internal void Send(short[] samples)
        {
            if (session.IsClosed || Audio.ConferenceSendFormat is not { ChannelCount: 1 } format) return;
            if (format.ClockRate == 8000)
            {
                for (var i = 0; i < _narrowband.Length; i++)
                    _narrowband[i] = (short)((samples[2 * i] + samples[2 * i + 1]) / 2);
                samples = _narrowband;
            }
            else if (format.ClockRate != ConferencePcmMixer.SampleRate) return;
            var duration = (uint)(format.RtpClockRate * ConferencePcmMixer.FrameMilliseconds / 1000);
            var payload = (_encoder ??= new()).EncodeAudio(samples, format);
            if (session is ConversationVoipMediaSession conversation)
                conversation.SendConferenceAudio(duration, payload);
            else
                session.SendAudio(duration, payload);
        }

        public void Dispose() => _encoder?.Dispose();
    }

    private sealed class OutputGuard(string label)
    {
        private bool _failed;

        internal void Write(Leg leg, short[] samples, Action<Leg, short[]> write, ILogger log)
        {
            try { write(leg, samples); _failed = false; }
            catch (Exception)
            {
                if (!_failed) log.LogWarning("Konferenzausgabe {Output} ist vorübergehend nicht verfügbar.", label);
                _failed = true;
            }
        }
    }
}
