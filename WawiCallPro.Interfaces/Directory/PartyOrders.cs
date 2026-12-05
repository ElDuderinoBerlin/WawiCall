using System.Collections.Immutable;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

/// <summary>Reads orders for an explicit company and party. Date bounds apply to the order's entry date.</summary>
public interface IPartyOrderSource
{
    Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken);
}

public sealed record PartyOrder(int Id, string Number, DateOnly EntryDate, ImmutableArray<PartyOrderPosition> Positions)
{
    public string? Status { get; init; }
    public decimal? GrossTotal { get; init; }
    public int? CurrencyNumber { get; init; }
}

public sealed record PartyOrderPosition(string? Number, int? ArticleId, string? ArticleNumber, string? Description,
    string? Unit, decimal? Quantity)
{
    /// <summary>False for structural or alternative lines that remain visible on the order.</summary>
    public bool CountsAsOrderedArticle { get; init; } = true;
    public decimal? UnitPrice { get; init; }
    public decimal? NetLineTotal { get; init; }
}
