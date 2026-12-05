using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

/// <summary>Reads customer invoices and their payment evidence through the supplied date.</summary>
public interface IPartyPaymentBehaviorSource
{
    Task<PartyBusinessList<PartyPaymentDocument>> ReadPaymentBehaviorAsync(PartyKey party, DateOnly today, CancellationToken token);
}

public enum PartyPaymentState { Open, PartiallyPaid, Paid }

public sealed record PartyPaymentDocument(string Number, string DocumentType, DateOnly DocumentDate, DateOnly? DueDate,
    bool IsDueDateCalculated, DateOnly? PaidOn, PartyPaymentState State, decimal? GrossAmount, int? CurrencyNumber)
{
    /// <summary>Signed calendar-day difference for a completed payment with a known due date.</summary>
    public int? DeviationDays => State == PartyPaymentState.Paid ? PaidOn?.DayNumber - DueDate?.DayNumber : null;
}
