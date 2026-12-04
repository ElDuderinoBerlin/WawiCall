using System.Diagnostics.Tracing;

namespace WawiCallPro.Plugins.Lexware.Pro;

/// <summary>Opt-in cache diagnostics. Events contain the result type only.</summary>
[EventSource(Name = "WawiCallPro-LexwarePro-BusinessCache")]
internal sealed class ProBusinessCacheDiagnostics : EventSource
{
    internal static ProBusinessCacheDiagnostics Log { get; } = new();

    [NonEvent]
    internal void Hit<T>()
    {
        if (IsEnabled()) CacheHit(typeof(T).ToString());
    }

    [NonEvent]
    internal void Load<T>()
    {
        if (IsEnabled()) SourceLoad(typeof(T).ToString());
    }

    [Event(1, Level = EventLevel.Informational)]
    public void CacheHit(string dataType) => WriteEvent(1, dataType);

    [Event(2, Level = EventLevel.Informational)]
    public void SourceLoad(string dataType) => WriteEvent(2, dataType);
}
