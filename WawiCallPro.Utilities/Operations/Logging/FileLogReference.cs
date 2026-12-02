using System.Text.Json;

namespace WawiCallPro.Utilities.Operations;

/// <summary>Points to one complete structured record in a local log, even if another event shares its timestamp.</summary>
public sealed class FileLogReference
{
    private readonly string _path;
    private readonly long _offset;
    private readonly int _length;
    private readonly Guid _run;
    private readonly long _sequence;
    private readonly (string Path, long Offset)? _textLocation;

    internal FileLogReference(string path, long offset, int length, Guid run, long sequence,
        (string Path, long Offset)? textLocation)
        => (_path, _offset, _length, _run, _sequence, _textLocation) = (path, offset, length, run, sequence, textLocation);

    public string? ReadDetails()
    {
        try
        {
            using var record = ReadRecord();
            return record is not null && record.RootElement.TryGetProperty(nameof(OperationLogRecord.Details), out var details)
                ? details.GetString() : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Resolves the current log file and one-based line for this record.</summary>
    public (string Path, int Line)? Locate()
    {
        try
        {
            using var record = ReadRecord();
            if (record is null) return null;
            if (_textLocation is { } text && FindLine(text.Path, text.Offset) is { } textLine)
                return (text.Path, textLine);
            return FindLine(_path, _offset) is { } structuredLine ? (_path, structuredLine) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private JsonDocument? ReadRecord()
    {
        using var stream = OpenRead(_path);
        if (stream.Length < _offset + _length) return null;
        stream.Position = _offset;
        var bytes = new byte[_length];
        stream.ReadExactly(bytes);
        var record = JsonDocument.Parse(bytes);
        try
        {
            var root = record.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty(nameof(OperationLogRecord.RunId), out var run) && run.GetGuid() == _run
                && root.TryGetProperty(nameof(OperationLogRecord.Sequence), out var sequence) && sequence.GetInt64() == _sequence)
                return record;
        }
        catch
        {
            record.Dispose();
            throw;
        }
        record.Dispose();
        return null;
    }

    private static int? FindLine(string path, long offset)
    {
        try
        {
            using var stream = OpenRead(path);
            if (stream.Length <= offset) return null;
            Span<byte> buffer = stackalloc byte[4096];
            var line = 1;
            while (offset > 0)
            {
                var chunk = buffer[..(int)Math.Min(offset, buffer.Length)];
                stream.ReadExactly(chunk);
                line += chunk.Count((byte)'\n');
                offset -= chunk.Length;
            }
            return line;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}
