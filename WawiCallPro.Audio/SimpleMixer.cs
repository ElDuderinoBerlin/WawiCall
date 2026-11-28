using CSCore;

namespace WawiCallPro.Audio;

/// <summary>Mixes aligned samples using the legacy SimpleMixer's additive playback path.</summary>
internal sealed class SimpleMixer(ISampleSource first, ISampleSource second) : ISampleSource
{
    private float[] _mix = [];
    private bool _disposed;

    internal bool DisposeBaseSources { get; init; } = true;
    public WaveFormat WaveFormat => first.WaveFormat;
    public bool CanSeek => false;
    public long Position { get => 0; set => throw new NotSupportedException(); }
    public long Length => Math.Max(first.Length, second.Length);

    public int Read(float[] buffer, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_mix.Length < count) _mix = new float[count];

        var firstCount = first.Read(buffer, offset, count);
        var secondCount = second.Read(_mix, 0, count);
        for (var index = 0; index < secondCount; index++)
            buffer[offset + index] = index < firstCount ? buffer[offset + index] + _mix[index] : _mix[index];
        return Math.Max(firstCount, secondCount);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!DisposeBaseSources) return;
        try { first.Dispose(); }
        finally { second.Dispose(); }
    }
}
