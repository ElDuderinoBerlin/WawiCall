using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using SIPSorcery.Media;
using SIPSorceryMedia.Abstractions;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.Audio;

/// <summary>Creates per-call RTP/PCM bindings without opening devices or starting media.</summary>
public sealed class SipRtpPcmBridgeFactory(IRtpAudioPacketBufferFactory buffers, TimeProvider clock,
    ILogger<SipRtpPcmBridgeFactory> logger) : ISipRtpPcmBridgeFactory
{
    private static readonly object Gate = new();
    private static readonly ConditionalWeakTable<VoIPMediaSession, object> Bindings = new();

    public TimeSpan? InitialPlayoutDelay { get; init; }
    public IRtpAudioReceiveDiagnostics? ReceiveDiagnostics { get; init; }

    public IAsyncDisposable Create(VoIPMediaSession media, IAudioSink sink, PcmObservingAudioEncoder encoder) =>
        Create(media, sink, encoder, pacePlayback: false);

    public IAsyncDisposable CreateForPlayback(VoIPMediaSession media, IAudioSink sink, PcmObservingAudioEncoder encoder) =>
        Create(media, sink, encoder, pacePlayback: true);

    private IAsyncDisposable Create(VoIPMediaSession media, IAudioSink sink, PcmObservingAudioEncoder encoder, bool pacePlayback)
    {
        ArgumentNullException.ThrowIfNull(media); ArgumentNullException.ThrowIfNull(sink); ArgumentNullException.ThrowIfNull(encoder);
        if (media.IsClosed || !ReferenceEquals(media.Media.AudioSink, sink))
            throw new ArgumentException("Die RTP-/PCM-Bindung benötigt den eigenen Audio-Sink einer offenen Mediensitzung.");
        lock (Gate)
        {
            if (Bindings.TryGetValue(media, out _)) throw new InvalidOperationException("Diese Mediensitzung besitzt bereits eine RTP-/PCM-Bindung.");
            Bindings.Add(media, new object());
            try
            {
                var receiver = new SipRtpAudioReceiver(buffers, clock, sink, encoder, logger)
                {
                    PacePlayback = pacePlayback,
                    InitialPlayoutDelay = InitialPlayoutDelay,
                    Diagnostics = pacePlayback ? ReceiveDiagnostics : null
                };
                var bridge = new SipRtpPcmBridge(media, sink, encoder, receiver, () => { lock (Gate) Bindings.Remove(media); });
                if (pacePlayback) encoder.WaitForReceivedPlayback = receiver.WaitForPlaybackThroughAsync;
                return bridge;
            }
            catch { Bindings.Remove(media); throw; }
        }
    }
}
