namespace WawiCallPro.Plugin.Windows;

/// <summary>Fields supplied by the active product plugin for one record section.</summary>
public sealed record PartyRecordField(string Caption, string Value, bool CanWrite = true, bool Multiline = false,
    IReadOnlyList<string>? Choices = null, bool Boolean = false)
{
    public int? SourceId { get; init; }
    public IReadOnlyDictionary<string, int>? ChoiceIds { get; init; }
}

public sealed record PartyRecordSection(
    string Caption, IReadOnlyList<PartyRecordField> Fields,
    Func<IReadOnlyList<string>, CancellationToken, Task>? Save = null,
    string? ContactId = null)
{
    public bool IsAdditional { get; init; }
    public Func<IReadOnlyList<PartyRecordField>>? SavedFields { get; init; }
    public PartyRecordTags? Tags { get; init; }
}

public sealed record PartyRecordTag(int Id, string Name, string? Color);
public sealed record PartyRecordTagColor(int Id, string Color);

public sealed record PartyRecordTags(
    IReadOnlyList<PartyRecordTag> Catalog,
    IReadOnlySet<int> Assigned,
    IReadOnlyList<PartyRecordTagColor> Colors,
    Func<IReadOnlySet<int>, CancellationToken, Task> Save,
    Func<string, int, CancellationToken, Task<PartyRecordTag>> Create);
