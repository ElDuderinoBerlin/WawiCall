using System.Diagnostics.Tracing;

namespace WawiCallPro.App.Hosting;

/// <summary>Copies the optional Pro cache events into the desktop log, independently of a tracing client.</summary>
internal sealed class AppBusinessCacheTrace : EventListener
{
    private const string Provider = "WawiCallPro-LexwarePro-BusinessCache";
    private readonly ILogWindowService? _log;
    private int _conversationCount;

    internal AppBusinessCacheTrace(ILogWindowService log)
    {
        _log = log;
        log.LogNormal("Fachbereiche-Cache-Diagnose aktiv.");
    }

    internal int NextConversation() => Interlocked.Increment(ref _conversationCount);

    internal void ReportView(int conversation, string id, BusinessViewTraceState state)
    {
        var view = id switch
        {
            "orders" => "Aufträge",
            "purchases" => "Einkäufe",
            "top-items" => "Top-Artikel",
            "projects" => "Projekte",
            "documents" => "Dokumente",
            "master-data" => "Stammdaten",
            "master-data-cache" => "Stammdaten aus Telefon-Cache",
            _ => null
        };
        if (view is null) return;
        var status = state switch
        {
            BusinessViewTraceState.Requested => "angefordert",
            BusinessViewTraceState.Displayed => "angezeigt",
            BusinessViewTraceState.Cancelled => "abgebrochen",
            _ => "fehlgeschlagen"
        };
        _log?.LogNormal($"Fachbereiche-Cache · Gespräch {conversation} · {view} · {status}");
    }

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == Provider) EnableEvents(source, EventLevel.Informational);
    }

    protected override void OnEventWritten(EventWrittenEventArgs args)
    {
        if (args.EventSource.Name != Provider || args.Payload is not [string dataType]) return;
        var outcome = args.EventName switch
        {
            "CacheHit" => "Cache-Treffer",
            "SourceLoad" => "Lexware-Abruf",
            _ => null
        };
        if (outcome is null) return;
        var data = dataType switch
        {
            _ when dataType.Contains("PartyPurchase", StringComparison.Ordinal) => "Einkäufe",
            _ when dataType.Contains("PartyProject", StringComparison.Ordinal) => "Projekte",
            _ when dataType.Contains("PartyOpenItem", StringComparison.Ordinal) => "Offene Posten",
            _ when dataType.Contains("PartyPaymentDocument", StringComparison.Ordinal) => "Zahlungsverhalten",
            _ when dataType.Contains("PartyRevenueTrend", StringComparison.Ordinal) => "Umsatzentwicklung",
            _ when dataType.Contains("PartyOrder", StringComparison.Ordinal) => "Aufträge / Top-Artikel",
            _ => null
        };
        if (data is not null) _log?.LogNormal($"Fachbereiche-Cache · {outcome} · {data}");
    }
}

internal enum BusinessViewTraceState { Requested, Displayed, Cancelled, Failed }
