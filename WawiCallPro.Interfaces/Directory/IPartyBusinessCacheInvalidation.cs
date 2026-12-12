using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

/// <summary>Clears cached business reads for a single party before an explicit refresh.</summary>
public interface IPartyBusinessCacheInvalidation
{
    Task InvalidateBusinessCacheAsync(PartyKey party, CancellationToken cancellationToken);
}
