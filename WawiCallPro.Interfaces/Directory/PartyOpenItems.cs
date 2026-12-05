using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

/// <summary>Reads currently open customer receivables for the supplied party. The date is used to evaluate aging.</summary>
public interface IPartyOpenItemSource
{
    Task<PartyBusinessList<PartyOpenItem>> ReadOpenItemsAsync(PartyKey party, DateOnly today, CancellationToken token);
}

public enum PartyReceivableState { Open, PartiallyPaid }

public sealed record PartyOpenItem(string Number, string DocumentType, DateOnly DocumentDate, DateOnly? DueDate,
    bool IsDueDateCalculated, int? CurrencyNumber, decimal? RemainingAmount, PartyReceivableState State);
