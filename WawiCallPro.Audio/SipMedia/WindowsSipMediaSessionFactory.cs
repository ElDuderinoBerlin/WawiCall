using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SIPSorcery.Media;
using SIPSorcery.Net;
using SIPSorcery.SIP.App;
using SIPSorcery.Sys;
using SIPSorceryMedia.Abstractions;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Telephony.Sip;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.Audio;

/// <summary>Creates one SIP media session with independently recoverable CSCore capture and playback.</summary>
public sealed class WindowsSipMediaSessionFactory(ISipRtpPcmBridgeFactory bridges) : ISipMediaSessionFactory, ISipConferenceMediaFactory
{
    private readonly IConversationAudioHardware? _hardware;
    private readonly ApplicationConfigurationService? _configuration;
    private readonly TimeProvider _clock = TimeProvider.System;
    private readonly ILogger _log = NullLogger.Instance;
    private readonly IHistoryRecordingOutput? _feedbackOutput;

    public WindowsSipMediaSessionFactory(ISipRtpPcmBridgeFactory bridges, ApplicationConfigurationService configuration,
        TimeProvider clock, ILogger<WindowsSipMediaSessionFactory> log) : this(bridges)
    {
        _configuration = configuration;
        _clock = clock;
        _log = log;
    }

    public WindowsSipMediaSessionFactory(ISipRtpPcmBridgeFactory bridges, ApplicationConfigurationService configuration,
        TimeProvider clock, ILogger<WindowsSipMediaSessionFactory> log, IHistoryRecordingOutput feedbackOutput)
        : this(bridges, configuration, clock, log) => _feedbackOutput = feedbackOutput;

    internal WindowsSipMediaSessionFactory(ISipRtpPcmBridgeFactory bridges, IConversationAudioHardware hardware,
        ApplicationConfigurationService configuration, TimeProvider clock, ILogger log) : this(bridges)
    {
        _hardware = hardware;
        _configuration = configuration;
        _clock = clock;
        _log = log;
    }

    public ISipMediaSession Create(SipAccountOptions account, AudioDeviceSettings devices)
    {
        var connection = account.Connection;
        if (connection.RequireSrtp && account.Transport != SipTransport.Tls)
            throw new TelephonyException("SrtpRequiresTls");
        var start = new ConversationDeviceSelection(devices.CaptureDeviceId, devices.PlaybackDeviceId)
        {
            CaptureName = devices.CaptureDeviceName,
            PlaybackName = devices.PlaybackDeviceName,
            CaptureHistory = devices.CaptureDeviceHistory,
            PlaybackHistory = devices.PlaybackDeviceHistory
        };
        var pcm = new PcmObservingAudioEncoder(new AudioEncoder());
        var committed = _configuration?.ConversationDevices;
        var hardware = _hardware ?? new ConversationAudioHardware(
            committed?.CaptureBufferMilliseconds ?? devices.CaptureBufferMilliseconds,
            committed?.PlaybackBufferMilliseconds ?? devices.PlaybackBufferMilliseconds);
        var audio = new RecoveringConversationAudio(hardware, () => _configuration?.ConversationDevices ?? start, pcm,
            devices, connection.EnableG722 || connection.CodecOrder is not null, _clock, _log);
        VoIPMediaSession? media = null;
        IAsyncDisposable? receive = null;
        try
        {
            if (connection.CodecOrder is { } order) audio.SetCodecOrder(order);
            media = new ConversationVoipMediaSession(CreateMediaConfig(connection, new MediaEndPoints { AudioSource = audio, AudioSink = audio }))
                { AcceptRtpFromAny = connection.AcceptRtpFromAny };
            receive = bridges.CreateForPlayback(media, audio, pcm);
            return new RecordingInputMediaSession(new PcmSipMediaSession(new AudioSession(audio, media, _feedbackOutput, _log), pcm, receive),
                devices, audio.ReadPlaybackBindingForRecording);
        }
        catch
        {
            try { if (receive is not null) receive.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            finally
            {
                try { pcm.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
                finally
                {
                    try { media?.Close("Media setup failed"); }
                    finally { audio.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
                }
            }
            throw;
        }
    }

    internal static VoIPMediaSessionConfig CreateMediaConfig(SipConnectionOptions connection, MediaEndPoints endpoints)
    {
        if (!connection.IsRtpPortRangeValid())
            throw new TelephonyException("InvalidRtpPortRange");

        var bindAddress = IPAddress.Parse(connection.BindAddress);
        return new()
        {
            MediaEndPoint = endpoints,
            // Let the SDK choose a usable address for SDP when the profile binds all interfaces.
            BindAddress = bindAddress.Equals(IPAddress.Any) || bindAddress.Equals(IPAddress.IPv6Any) ? null : bindAddress,
            RtpPortRange = connection.RtpPortFrom == 0 ? null : new PortRange(connection.RtpPortFrom, connection.RtpPortTo),
            RtpSecureMediaOption = connection.RequireSrtp ? RtpSecureMediaOptionEnum.SdpCryptoNegotiation : RtpSecureMediaOptionEnum.None
        };
    }

    public Task<IAsyncDisposable> JoinAsync(ISipMediaSession first, ISipMediaSession second) =>
        WindowsConferenceMedia.JoinAsync(first, second, _clock, _log);

    private sealed class AudioSession(RecoveringConversationAudio audio, VoIPMediaSession media,
        IHistoryRecordingOutput? feedbackOutput, ILogger log) : ISipMediaSession, ISipConversationAudio
    {
        public IMediaSession Session => media;
        public ISipConversationAudio ConversationAudio => this;
        public ConversationAudioSnapshot GetAudio() => audio.GetAudio();
        public void SetPlaybackVolume(int percent) => audio.SetPlaybackVolume(percent);
        public void SetMicrophoneVolume(int percent) => audio.SetMicrophoneVolume(percent);
        public void SetMicrophoneMuted(bool muted) => audio.SetMicrophoneMuted(muted);

        public async Task PlayDtmfFeedbackAsync(char digit, CancellationToken token)
        {
            if (feedbackOutput is null || token.IsCancellationRequested) return;
            var volume = audio.GetAudio().PlaybackVolumePercent;
            if (volume == 0) return;
            try
            {
                var playback = audio.ReadPlaybackBinding();
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, playback.Changed);
                await Task.Run(() =>
                {
                    using var tone = DtmfToneGenerator.CreateTone(digit);
                    feedbackOutput.Play(tone, new AudioDeviceSettings
                    {
                        PlaybackDeviceId = playback.DeviceId,
                        PlaybackVolumePercent = volume
                    }, linked.Token);
                }, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception) { log.LogDebug("Der lokale Tonwahlton konnte nicht wiedergegeben werden."); }
        }
        public void ApplyPlaybackSettings()
        {
            if (media.AudioStream is { } stream) audio.EnableNegotiatedAudio(stream.NegotiatedFormat.ToAudioFormat());
        }
        public async ValueTask DisposeAsync()
        {
            try { media.Close("Call ended"); }
            finally { await audio.DisposeAsync().ConfigureAwait(false); }
        }
    }
}
