using SIPSorcery.Media;
using SIPSorceryMedia.Abstractions;

namespace WawiCallPro.Audio;

/// <summary>Owns replacement of VoIPMediaSession's immediate sink callback until the media session is closed.
/// The owner drains this binding before retiring PCM observers and releasing the native endpoint.</summary>
public interface ISipRtpPcmBridgeFactory
{
    IAsyncDisposable Create(VoIPMediaSession media, IAudioSink sink, PcmObservingAudioEncoder encoder);

    /// <summary>Creates a receive binding that releases audio on its local RTP playout timeline.</summary>
    IAsyncDisposable CreateForPlayback(VoIPMediaSession media, IAudioSink sink, PcmObservingAudioEncoder encoder) =>
        Create(media, sink, encoder);
}
