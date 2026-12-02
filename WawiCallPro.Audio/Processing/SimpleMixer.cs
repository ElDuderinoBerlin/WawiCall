using CSCore;

namespace WawiCallPro.Audio;

/// <summary>Mixes aligned samples using the legacy SimpleMixer's additive playback path.</summary>
internal sealed class SimpleMixer(IReadOnlyList<ISampleSource> sources) : ISampleSource
{
    private float[] _mix = [];
    private bool _disposed;

    internal SimpleMixer(ISampleSource first, ISampleSource second) : this([first, second]) { }

    internal bool DisposeBaseSources { get; init; } = true;
    public WaveFormat WaveFormat => sources[0].WaveFormat;
    public bool CanSeek => false;
    public long Position { get => 0; set => throw new NotSupportedException(); }
    public long Length => sources.Max(source => source.Length);

    public int Read(float[] buffer, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_mix.Length < count) _mix = new float[count];

        var stored = 0;
        foreach (var source in sources)
        {
            var read = source.Read(_mix, 0, count);
            for (var index = 0; index < read; index++)
                buffer[offset + index] = index < stored ? buffer[offset + index] + _mix[index] : _mix[index];
            stored = Math.Max(stored, read);
        }
        return stored;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!DisposeBaseSources) return;
        foreach (var source in sources) source.Dispose();
    }
}
