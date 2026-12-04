using System.Collections.Immutable;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

/// <summary>Rows for one partner; a source limitation is distinct from a successful empty read.</summary>
public sealed record PartyBusinessList<T>(ImmutableArray<T> Items, string? Message = null)
{
    public bool IsComplete { get; init; } = true;
}

public enum PartyPurchaseKind { Order, GoodsReceipt, Invoice }

public sealed record PartyPurchase(string Number, DateOnly Date, PartyPurchaseKind Kind, string? ProjectReference);

public interface IPartyPurchaseSource
{
    Task<PartyBusinessList<PartyPurchase>> ReadPurchasesAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token);
}
