using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugins.Lexware.Pro;

/// <summary>Bounded cache owned by the directory session. Access is serialized by the directory.</summary>
internal sealed class ProPartyBusinessCache(TimeProvider clock)
{
    private const int Capacity = 256;
    private readonly Dictionary<(PartyKey Party, Type Type, DateOnly From, DateOnly Before), Entry> _entries = [];
    private long _resetVersion;
    private long _connectionRevision;

    internal async Task<T> ReadAsync<T>(PartyKey party, DateOnly from, DateOnly before, long revision,
        PartyBusinessCachePolicy policy, Func<Task<T>> read, Func<bool> isCurrent, CancellationToken token, Func<T, bool>? canCache)
    {
        if (policy.ResetVersion != _resetVersion || revision != _connectionRevision)
        {
            _entries.Clear();
            _resetVersion = policy.ResetVersion;
            _connectionRevision = revision;
        }
        if (policy.Minutes <= 0)
        {
            _entries.Clear();
            ProBusinessCacheDiagnostics.Log.Load<T>();
            return await read().ConfigureAwait(false);
        }

        var key = (party, typeof(T), from, before);
        var ageLimit = TimeSpan.FromMinutes(policy.Minutes);
        if (_entries.TryGetValue(key, out var existing) && clock.GetElapsedTime(existing.SavedAt) < ageLimit)
        {
            ProBusinessCacheDiagnostics.Log.Hit<T>();
            return (T)existing.Value;
        }

        _entries.Remove(key);
        ProBusinessCacheDiagnostics.Log.Load<T>();
        var value = await read().ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (value is not null && isCurrent() && canCache?.Invoke(value) != false)
        {
            if (_entries.Count == Capacity) _entries.Remove(_entries.MinBy(entry => entry.Value.SavedAt).Key);
            _entries.Add(key, new(clock.GetTimestamp(), value));
        }
        return value!;
    }

    internal void Clear() => _entries.Clear();

    internal void Invalidate(PartyKey party)
    {
        foreach (var key in _entries.Keys.Where(key => key.Party == party).ToArray())
            _entries.Remove(key);
    }

    private sealed record Entry(long SavedAt, object Value);
}
