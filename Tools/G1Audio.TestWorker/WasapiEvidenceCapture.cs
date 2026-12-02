using System.Diagnostics;
using System.Runtime.InteropServices;
using CSCore;
using CSCore.CoreAudioAPI;
using WawiCallPro.Audio;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.G1Audio;

/// <summary>Measures individual WASAPI render packets on their native QPC clock.</summary>
internal sealed class WasapiEvidenceCapture(AudioEvidence evidence)
{
    private const AudioClientBufferFlags TimestampError = (AudioClientBufferFlags)0x4;

    internal Task RunAsync(string deviceId, CancellationToken token) =>
        Task.Factory.StartNew(() => Run(deviceId, token), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(string deviceId, CancellationToken token)
    {
        for (var attempt = 0; attempt < 4 && !token.IsCancellationRequested; attempt++)
        {
            try
            {
                Capture(deviceId, token);
                return;
            }
            catch (Exception error) when (error is PcmRecordingException or COMException)
            {
                evidence.OnWasapiFailure();
                if (token.WaitHandle.WaitOne(250)) return;
            }
        }
    }

    private void Capture(string deviceId, CancellationToken token)
    {
        using var endpoints = new MMDeviceEnumerator();
        using var endpoint = endpoints.GetDevice(deviceId);
        using var client = AudioClient.FromMMDevice(endpoint);
        var format = client.GetMixFormat();
        _ = PlaybackPacketPcm.GetEncoding(format);
        client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.StreamFlagsLoopback,
            2_000_000, 0, format, Guid.Empty);
        using var packets = AudioCaptureClient.FromAudioClient(client);
        client.Start();
        try
        {
            while (!token.IsCancellationRequested)
            {
                while (!token.IsCancellationRequested && packets.GetNextPacketSize() > 0) ReadPacket(packets, format);
                token.WaitHandle.WaitOne(5);
            }
        }
        finally { client.Stop(); }
    }

    private void ReadPacket(AudioCaptureClient packets, WaveFormat format)
    {
        var data = packets.GetBuffer(out var frames, out var flags, out var deviceFrame, out var qpc);
        var silent = (flags & AudioClientBufferFlags.Silent) != 0;
        byte[]? bytes = null;
        try
        {
            var now = (long)((Int128)Stopwatch.GetTimestamp() * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
            if ((flags & TimestampError) != 0 || qpc <= 0 || qpc > now + TimeSpan.TicksPerMillisecond * 100
                || now - qpc > TimeSpan.TicksPerSecond * 2 || deviceFrame < 0 || frames < 1 || frames > format.SampleRate / 2
                || !silent && data == IntPtr.Zero)
            {
                evidence.OnInvalidWasapiPacket();
                return;
            }
            if (!silent)
            {
                bytes = new byte[frames * format.BlockAlign];
                Marshal.Copy(data, bytes, 0, bytes.Length);
            }
        }
        finally { packets.ReleaseBuffer(frames); }
        var pcm = new short[frames];
        if (bytes is not null) PlaybackPacketPcm.Decode(bytes, format, pcm, false);
        evidence.ObserveRender(qpc, deviceFrame, format.SampleRate, pcm,
            (flags & AudioClientBufferFlags.DataDiscontinuity) != 0);
    }
}
