using CSCore;
using CSCore.CoreAudioAPI;
using CSCore.SoundOut;

namespace WawiCallPro.Audio;

/// <summary>WawiCallPro's legacy wave player adapted to the current CSCore/WASAPI endpoint.</summary>
internal sealed class WaveSourcePlayer : IDisposable
{
    private readonly WasapiOut _output;
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The caller owns the device and source, including across a seek or endpoint retry.
    internal WaveSourcePlayer(IWaveSource source, MMDevice device, int bufferMilliseconds)
        : this(source, device, bufferMilliseconds, null) { }

    internal WaveSourcePlayer(IWaveSource source, MMDevice device, int bufferMilliseconds, StreamRoutingOptions? routing)
    {
        _output = new WasapiOut(bufferMilliseconds == 0, AudioClientShareMode.Shared,
            bufferMilliseconds == 0 ? 100 : bufferMilliseconds) { Device = device };
        if (routing is { } options) _output.StreamRoutingOptions = options;
        _output.Stopped += (_, args) =>
        {
            if (args.Exception is { } error) _completion.TrySetException(error);
            else _completion.TrySetResult();
        };
        try { _output.Initialize(new BorrowedSource(source) { DisposeBaseSource = false }); }
        catch
        {
            _output.Dispose();
            throw;
        }
    }

    internal Task Completion => _completion.Task;
    internal WaveFormat OutputFormat => _output.OutputFormat;
    internal TimeSpan BufferDuration => _output.BufferDuration!.Value;
    internal float Volume { set => _output.Volume = value; }

    internal void Play() => _output.Play();
    internal void Pause() => _output.Pause();
    internal void Resume() => _output.Resume();
    internal void Stop() => _output.Stop();
    public void Dispose() => _output.Dispose();

    private sealed class BorrowedSource(IWaveSource source) : WaveAggregatorBase(source);
}
