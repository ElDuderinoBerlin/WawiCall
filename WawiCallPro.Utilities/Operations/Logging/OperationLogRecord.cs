namespace WawiCallPro.Utilities.Operations;

/// <summary>Field contract for one structured operations log line.</summary>
public sealed class OperationLogRecord
{
    public const int MaximumFileBytes = 4 * 1024 * 1024;

    public required DateTimeOffset TimestampUtc { get; init; }
    public required long Sequence { get; init; }
    public required Guid RunId { get; init; }
    public required int ProcessId { get; init; }
    public required string Level { get; init; }
    public required string Event { get; init; }
    public required int EventId { get; init; }
    public required string? ExceptionType { get; init; }
    public required string? Details { get; init; }
}
