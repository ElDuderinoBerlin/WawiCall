using System.Collections.Immutable;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

/// <summary>Reads article revenue for one customer and a half-open document date range.</summary>
public interface IPartyArticleRevenueSource
{
    Task<PartyBusinessList<PartyArticleRevenue>> ReadArticleRevenueAsync(PartyKey party, DateOnly from, DateOnly before,
        CancellationToken cancellationToken);
}

public sealed record PartyArticleRevenue(string? ArticleNumber, string? Description, int CurrencyNumber, decimal NetAmount,
    decimal? GrossAmount, decimal? SharePercent, ImmutableArray<PartyArticleRevenueDocument> Documents);

public sealed record PartyArticleRevenueDocument(string Number, DateOnly Date, string Kind, decimal NetAmount, decimal? GrossAmount);
