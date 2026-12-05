using System.Collections.Immutable;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

public enum PartyRevenueSeries { Sales, Orders, OpenBalances }

public sealed record PartyRevenueTrendDocument(string Number, string DocumentType, DateOnly DocumentDate,
    int? CurrencyNumber, PartyRevenueSeries Series, decimal? NetAmount, decimal? GrossAmount);

public sealed record PartyRevenueTrend(ImmutableArray<PartyRevenueTrendDocument> Documents, DateOnly BalanceDate)
{
    public bool HasSalesAndOrders { get; init; } = true;
    public bool HasOpenBalances { get; init; } = true;
    public string? Message { get; init; }
}

public interface IPartyRevenueTrendSource
{
    /// <summary>Reads dated sales and order documents in [from, before), with the current open-balance snapshot in that range.</summary>
    Task<PartyRevenueTrend> ReadRevenueTrendAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token);
}
