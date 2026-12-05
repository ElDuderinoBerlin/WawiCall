using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

internal sealed class ProPartyInvoices(IProApiSession session, ProPartyDirectory parties) : IPartyOpenItemSource, IPartyPaymentBehaviorSource
{
    private const int PageSize = 25;

    public async Task<PartyBusinessList<PartyOpenItem>> ReadOpenItemsAsync(PartyKey party, DateOnly today, CancellationToken token)
    {
        var invoices = await ReadInvoiceRowsAsync(party, today, token, includePaid: false).ConfigureAwait(false);
        var rows = invoices.Select(invoice => new PartyOpenItem(invoice.Number, invoice.Type, invoice.Date, invoice.DueDate,
            invoice.DueDate.HasValue, invoice.Currency, invoice.RemainingAmount,
            invoice.State == PartyPaymentState.PartiallyPaid ? PartyReceivableState.PartiallyPaid : PartyReceivableState.Open))
            .ToImmutableArray();
        var incomplete = rows.Any(row => row.RemainingAmount is null || row.CurrencyNumber is null);
        return new(rows, incomplete ? "Bei einzelnen Belegen fehlen Restbetrag oder Währung." : null) { IsComplete = !incomplete };
    }

    public async Task<PartyBusinessList<PartyPaymentDocument>> ReadPaymentBehaviorAsync(PartyKey party, DateOnly today, CancellationToken token)
    {
        var invoices = await ReadInvoiceRowsAsync(party, today, token, includePaid: true).ConfigureAwait(false);
        return new(invoices.Select(invoice => new PartyPaymentDocument(invoice.Number, invoice.Type, invoice.Date, invoice.DueDate,
            invoice.DueDate.HasValue, invoice.PaidOn, invoice.State, invoice.GrossAmount, invoice.Currency)).ToImmutableArray());
    }

    private async Task<ImmutableArray<InvoiceRow>> ReadInvoiceRowsAsync(PartyKey party, DateOnly today,
        CancellationToken token, bool includePaid)
    {
        if (party.Kind != PartyKind.Customer) throw new ProAdapterException(ProFailure.ForeignCompany);
        var customer = await parties.GetPartyAsync(party, token).ConfigureAwait(false);
        if (customer?.Key != party || string.IsNullOrWhiteSpace(customer.Number))
            throw new ProAdapterException(ProFailure.InvalidResponse);
        var number = JsonSerializer.Serialize(customer.Number);
        var lastDay = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        IReadOnlyDictionary<string, PaymentCondition>? terms = null;
        var invoices = ImmutableArray.CreateBuilder<InvoiceRow>();
        var ids = new HashSet<int>();
        var queryName = includePaid ? "PartyPaymentBehavior" : "PartyOpenItems";
        var stateFilter = includePaid ? "" : ", or: [{ statePayed: { eq: 0 } }, { statePayed: { eq: null } }]";
        var paymentFields = includePaid ? "paymentDate sumGrossTotal" : "";
        for (var skip = 0; ; )
        {
            var query = $$"""
                query {{queryName}} {
                    ordersWithOffsetPaging(skip: {{skip}}, take: {{PageSize}},
                        where: { customerNumber: { eq: {{number}} },
                            orderType: { in: [RECHNUNG, SAMMELRECHNUNG, ABSCHLAGSRECHNUNG, TEILRECHNUNG, SCHLUSSRECHNUNG] },
                            entryDate: { lte: "{{lastDay}}T23:59:59.9999999" }{{stateFilter}} },
                        order: [{ entryDate: DESC }, { id: ASC }]) {
                        items {
                            id orderNumber orderType customerNumber supplierNumber entryDate currency
                            statePayed stateCanceled stateAccounted statePrinted
                            sumPartPaymentReceivable sumPartPaymentReceived
                            {{paymentFields}}
                            fixedDueDate paymentTermName paymentTermDaysOfGrace customer { number paymentTermName }
                        }
                        pageInfo { hasNextPage }
                    }
                }
                """;
            var response = await session.ReadCompanyAsync<GqlResponse<OpenOrdersData>>(party.Company,
                (client, apiToken, ct) => client.CallApiWithTokenAsync<GqlResponse<OpenOrdersData>>(apiToken, query, ct), token)
                .ConfigureAwait(false);
            if (response is not { IsSuccess: true, Data.OrdersWithOffsetPaging: { PageInfo: { } info, Items: { } rows } }
                || rows.Count > PageSize || (info.HasNextPage && rows.Count == 0))
                throw new ProAdapterException(ProFailure.InvalidResponse);
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                if (row is null || row.Id <= 0 || !ids.Add(row.Id) || row.CustomerNumber != customer.Number
                    || !string.IsNullOrWhiteSpace(row.SupplierNumber) || string.IsNullOrWhiteSpace(row.OrderNumber)
                    || row.EntryDate is not { } entry || DateOnly.FromDateTime(entry) > today
                    || DocumentType(row.OrderType) is not { } type
                    || (row.Customer is { } owner && owner.Number != customer.Number))
                    throw new ProAdapterException(ProFailure.InvalidResponse);
                var paid = row.StatePayed is not null and not 0;
                if (row.StateCanceled is not null and not 0 || (paid && !includePaid)) continue;
                if (!paid && ((row.StatePrinted is null or 0 && row.StateAccounted is null or 0) || row.RemainingAmount is <= 0))
                    continue;

                var day = DateOnly.FromDateTime(entry);
                DateOnly? due = null;
                if (row.FixedDueDate is null or 0)
                {
                    var days = row.PaymentTermDaysOfGrace;
                    var name = string.IsNullOrWhiteSpace(row.PaymentTermName) ? row.Customer?.PaymentTermName : row.PaymentTermName;
                    if (days is null && !string.IsNullOrWhiteSpace(name))
                    {
                        terms ??= await ReadPaymentTermsAsync(party, token).ConfigureAwait(false);
                        if (terms.TryGetValue(name, out var term) && term.FixedDueDate is null or 0)
                            days = term.DaysOfGrace;
                    }
                    if (days >= 0 && days <= DateOnly.MaxValue.DayNumber - day.DayNumber) due = day.AddDays(days.Value);
                }

                // This is the receivable stored on the sales document. Credit totals and the bookkeeper's OP ledger
                // are independent sources, so neither the original invoice total nor an assumed credit allocation is a fallback.
                var currency = row.Currency is > 0 ? row.Currency : null;
                var state = paid ? PartyPaymentState.Paid
                    : row.PaymentsReceived is > 0 ? PartyPaymentState.PartiallyPaid : PartyPaymentState.Open;
                // A date on a still open invoice does not establish completed payment.
                DateOnly? paidOn = paid && row.PaymentDate is { } date && DateOnly.FromDateTime(date) <= today
                    ? DateOnly.FromDateTime(date) : null;
                invoices.Add(new(row.OrderNumber, type, day, due, paidOn, state, row.GrossAmount, currency, row.RemainingAmount));
            }
            if (!info.HasNextPage) break;
            skip = checked(skip + rows.Count);
        }
        return invoices.ToImmutable();
    }

    private async Task<IReadOnlyDictionary<string, PaymentCondition>> ReadPaymentTermsAsync(PartyKey party, CancellationToken token)
    {
        const string query = "query PartyOpenItemTerms { paymentTerms { name daysOfGrace fixedDueDate } }";
        try
        {
            var reply = await session.ReadCompanyAsync<GqlResponse<PaymentConditionsData>>(party.Company,
                (client, apiToken, ct) => client.CallApiWithTokenAsync<GqlResponse<PaymentConditionsData>>(apiToken, query, ct), token)
                .ConfigureAwait(false);
            if (reply is { IsSuccess: true, Data.PaymentTerms: { } rows })
                return rows.OfType<PaymentCondition>().Where(term => !string.IsNullOrWhiteSpace(term.Name))
                    .GroupBy(term => term.Name!, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() == 1)
                    .ToDictionary(group => group.Key, group => group.Single(), StringComparer.OrdinalIgnoreCase);
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            // Due dates remain unknown when the terms catalog is unavailable. The verified amounts are still usable.
        }
        return new Dictionary<string, PaymentCondition>();
    }

    private static string? DocumentType(string? type) => type switch
    {
        "RECHNUNG" => "Rechnung", "SAMMELRECHNUNG" => "Sammelrechnung", "ABSCHLAGSRECHNUNG" => "Abschlagsrechnung",
        "TEILRECHNUNG" => "Teilrechnung", "SCHLUSSRECHNUNG" => "Schlussrechnung", _ => null
    };

    private sealed record OpenOrdersData([property: JsonPropertyName("ordersWithOffsetPaging")] OpenOrdersPage? OrdersWithOffsetPaging);
    private sealed record OpenOrdersPage([property: JsonPropertyName("items")] List<OpenOrder?>? Items,
        [property: JsonPropertyName("pageInfo")] PageInfo? PageInfo);
    private sealed record PageInfo([property: JsonPropertyName("hasNextPage"), JsonRequired] bool HasNextPage);
    private sealed record InvoiceRow(string Number, string Type, DateOnly Date, DateOnly? DueDate, DateOnly? PaidOn,
        PartyPaymentState State, decimal? GrossAmount, int? Currency, decimal? RemainingAmount);
    private sealed record OpenOrder(
        [property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("orderNumber")] string? OrderNumber,
        [property: JsonPropertyName("orderType")] string? OrderType,
        [property: JsonPropertyName("customerNumber")] string? CustomerNumber,
        [property: JsonPropertyName("supplierNumber")] string? SupplierNumber,
        [property: JsonPropertyName("entryDate")] DateTime? EntryDate,
        [property: JsonPropertyName("currency")] int? Currency,
        [property: JsonPropertyName("statePayed")] int? StatePayed,
        [property: JsonPropertyName("stateCanceled")] int? StateCanceled,
        [property: JsonPropertyName("stateAccounted")] int? StateAccounted,
        [property: JsonPropertyName("statePrinted")] int? StatePrinted,
        [property: JsonPropertyName("paymentDate")] DateTime? PaymentDate,
        [property: JsonPropertyName("sumGrossTotal")] decimal? GrossAmount,
        [property: JsonPropertyName("sumPartPaymentReceivable")] decimal? RemainingAmount,
        [property: JsonPropertyName("sumPartPaymentReceived")] decimal? PaymentsReceived,
        [property: JsonPropertyName("fixedDueDate")] int? FixedDueDate,
        [property: JsonPropertyName("paymentTermName")] string? PaymentTermName,
        [property: JsonPropertyName("paymentTermDaysOfGrace")] int? PaymentTermDaysOfGrace,
        [property: JsonPropertyName("customer")] OrderCustomer? Customer);
    private sealed record OrderCustomer([property: JsonPropertyName("number")] string? Number,
        [property: JsonPropertyName("paymentTermName")] string? PaymentTermName);
    private sealed record PaymentConditionsData([property: JsonPropertyName("paymentTerms")] List<PaymentCondition?>? PaymentTerms);
    private sealed record PaymentCondition([property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("daysOfGrace")] int? DaysOfGrace,
        [property: JsonPropertyName("fixedDueDate")] int? FixedDueDate);
}
