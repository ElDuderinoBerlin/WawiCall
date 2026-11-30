using System.Collections.Immutable;
using WawiCallPro.Interfaces.Common;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Interfaces.PhoneNumbers;

namespace WawiCallPro.Interfaces.History;

/// <summary>A matched participant with the name/number at call time, independent of subsequent cache changes.</summary>
public sealed record CallPartySnapshot(PartyKey Party, string DisplayName, string? Number, bool IsSelected)
{
    /// <summary>Null for legacy records whose historical company name was not captured.</summary>
    public string? CompanyDisplayName { get; init; }
    public PhoneNumberMatchEvidence? Match { get; init; }
}

/// <summary>Note IDs remain stable when text is edited. Timestamps are UTC.</summary>
public sealed record CallNote(Guid Id, Guid CallId, string Text, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);

/// <summary>Sequence orders events within a call; Code is a stable technical code, not a localized message.</summary>
public sealed record CallEvent(Guid Id, Guid CallId, long Sequence, DateTimeOffset OccurredAtUtc, string Code, CallState State);

public enum RecordingAvailability
{
    Pending = 0,
    Available = 1,
    Missing = 2,
    Failed = 3
}

/// <summary>RelativePath is relative to the configured recordings root, never a source-machine absolute path.</summary>
public sealed record Recording(
    Guid Id,
    Guid CallId,
    string RelativePath,
    string Format,
    TimeSpan? Duration,
    RecordingAvailability Availability);

/// <summary>Detached history including all candidates, not just the selected participant.</summary>
public sealed record CallHistory
{
    public required CallSnapshot Call { get; init; }
    public CallHistoryStorage? Storage { get; init; }
    public ImmutableArray<CallPartySnapshot> Parties { get; init; } = [];
    public ImmutableArray<CallNote> Notes { get; init; } = [];
    public ImmutableArray<CallEvent> Events { get; init; } = [];
    public ImmutableArray<Recording> Recordings { get; init; } = [];
    public CallerLookupSnapshot? Lookup { get; init; }
}

/// <summary>Database identifiers and optimistic write version for a persisted history entry.</summary>
public sealed record CallHistoryStorage(Guid? CompanyId, long WriteVersion);

/// <summary>History list projection without notes, events or recordings.</summary>
public sealed record CallHistoryEntry(CallSnapshot Call, CallHistoryStorage? Storage = null);

/// <summary>The last entry in a history page ordered by descending start time and ascending call ID.</summary>
public sealed record CallHistoryCursor(DateTimeOffset StartedAtUtc, Guid CallId);

/// <summary>
/// Company=null includes all companies and unassigned calls. Date bounds are UTC, from inclusive/to exclusive.
/// A party filter uses its full source identity. Results are ordered by start descending, then call ID.
/// Unfinished-only queries group those results by state for indexed recovery.
/// </summary>
public sealed record CallHistoryQuery(
    PageRequest Page,
    CompanyKey? Company = null,
    PartyKey? Party = null,
    DateTimeOffset? StartedFromUtc = null,
    DateTimeOffset? StartedToUtc = null)
{
    public Guid? WorkstationId { get; init; }
    public bool OnlyUnfinished { get; init; }
    public string? MachineName { get; init; }
    public string? WindowsUserName { get; init; }
    /// <summary>Continues an ordinary history query after this entry. Requires offset zero and the same filters.</summary>
    public CallHistoryCursor? After { get; init; }
}
