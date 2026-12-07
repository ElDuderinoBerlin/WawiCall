using System.Collections.Immutable;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

/// <summary>Reads recurring-document templates for the explicit party and company.</summary>
public interface IPartySubscriptionTemplateSource
{
    Task<PartyBusinessList<PartySubscriptionTemplate>> ReadSubscriptionTemplatesAsync(PartyKey party, CancellationToken token);
}

public sealed record PartySubscriptionTemplate(string? Number, DateOnly? StartsOn, DateOnly? EndsOn, bool? Closed,
    decimal? GrossTotal, int? CurrencyNumber, ImmutableArray<PartyOrderPosition> Positions);
