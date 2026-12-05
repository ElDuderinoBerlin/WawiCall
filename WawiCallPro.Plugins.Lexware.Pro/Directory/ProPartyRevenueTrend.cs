using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

internal sealed class ProPartyRevenueTrend(IProApiSession session, ProPartyDirectory parties, IPartyOpenItemSource openItems)
    : IPartyRevenueTrendSource
{
    private const int PageSize = 25;

    public async Task<PartyRevenueTrend> ReadRevenueTrendAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token)
    {
        if (party.Kind != PartyKind.Customer) throw new ProAdapterException(ProFailure.ForeignCompany);
        if (from >= before) throw new ArgumentOutOfRangeException(nameof(from));
        var customer = await parties.GetPartyAsync(party, token).ConfigureAwait(false);
        if (customer?.Key != party || string.IsNullOrWhiteSpace(customer.Number))
            throw new ProAdapterException(ProFailure.InvalidResponse);
        var documents = await ReadDocumentsAsync(party, customer.Number, from, before, token).ConfigureAwait(false);
        var today = DateOnly.FromDateTime(DateTime.Today);
        PartyBusinessList<PartyOpenItem> balances;
        try { balances = await openItems.ReadOpenItemsAsync(party, today, token).ConfigureAwait(false); }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable or ProFailure.PermissionDenied)
        {
            return new(documents, today) { HasOpenBalances = false, Message = "Aktuelle Belegreste sind in Lexware nicht verfügbar." };
        }
        return new(documents.AddRange(balances.Items.Where(row => row.DocumentDate >= from && row.DocumentDate < before)
            .Select(row => new PartyRevenueTrendDocument(row.Number, row.DocumentType, row.DocumentDate, row.CurrencyNumber,
                PartyRevenueSeries.OpenBalances, null, row.RemainingAmount))), today) { HasOpenBalances = balances.IsComplete, Message = balances.Message };
    }

    private async Task<ImmutableArray<PartyRevenueTrendDocument>> ReadDocumentsAsync(PartyKey party, string number,
        DateOnly from, DateOnly before, CancellationToken token)
    {
        var customer = JsonSerializer.Serialize(number);
        var firstDate = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var lastDate = before.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var documents = ImmutableArray.CreateBuilder<PartyRevenueTrendDocument>();
        var ids = new HashSet<int>();
        for (var skip = 0; ; )
        {
            var query = $$"""
                query PartyRevenueTrend {
                    ordersWithOffsetPaging(skip: {{skip}}, take: {{PageSize}},
                        where: { customerNumber: { eq: {{customer}} },
                            orderType: { in: [RECHNUNG, SAMMELRECHNUNG, TEILRECHNUNG, SCHLUSSRECHNUNG, GUTSCHRIFT, STORNO, AUFTRAGSBESTAETIGUNG] },
                            entryDate: { gte: "{{firstDate}}T00:00:00.0000000", lt: "{{lastDate}}T00:00:00.0000000" } },
                        order: [{ entryDate: DESC }, { id: ASC }]) {
                        items {
                            id orderNumber orderType customerNumber supplierNumber entryDate currency sumGrossTotal sumTaxTotal
                            stateAccounted statePrinted statePayed stateCanceled stateCanceledOrgAccounted linkCarriedOnFrom linkCarriedOnTo
                            predecessor { id customerNumber orderType currency stateAccounted statePrinted statePayed stateCanceled linkCarriedOnTo }
                            successor { id customerNumber orderType currency stateAccounted statePrinted statePayed stateCanceled
                                stateCanceledOrgAccounted linkCarriedOnFrom }
                        }
                        pageInfo { hasNextPage }
                    }
                }
                """;
            var response = await session.ReadCompanyAsync<GqlResponse<TrendData>>(party.Company,
                (client, apiToken, ct) => client.CallApiWithTokenAsync<GqlResponse<TrendData>>(apiToken, query, ct), token)
                .ConfigureAwait(false);
            if (response is not { IsSuccess: true, Data.OrdersWithOffsetPaging: { PageInfo: { } info, Items: { } rows } }
                || rows.Count > PageSize || (info.HasNextPage && rows.Count == 0))
                throw new ProAdapterException(ProFailure.InvalidResponse);
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                if (row is null || row.Id <= 0 || !ids.Add(row.Id) || row.CustomerNumber != number
                    || !string.IsNullOrWhiteSpace(row.SupplierNumber) || string.IsNullOrWhiteSpace(row.OrderNumber)
                    || row.EntryDate is not { } entry || DateOnly.FromDateTime(entry) < from || DateOnly.FromDateTime(entry) >= before
                    || DocumentKind(row.OrderType) is not { } kind)
                    throw new ProAdapterException(ProFailure.InvalidResponse);

                var series = row.OrderType == "AUFTRAGSBESTAETIGUNG" ? PartyRevenueSeries.Orders : PartyRevenueSeries.Sales;
                var sign = series == PartyRevenueSeries.Orders
                    ? (row.StateCanceled.GetValueOrDefault() == 0 ? 1 : 0) : GetRevenueSign(row);
                if (sign == 0) continue;

                var gross = row.GrossAmount;
                var net = gross - row.TaxAmount;
                if (row.OrderType is "GUTSCHRIFT" or "STORNO")
                {
                    gross = gross.HasValue ? Math.Abs(gross.Value) * sign : null;
                    net = net.HasValue ? Math.Abs(net.Value) * sign : null;
                }
                documents.Add(new(row.OrderNumber, kind, DateOnly.FromDateTime(entry), row.Currency is > 0 ? row.Currency : null,
                    series, net, gross));
            }
            if (!info.HasNextPage) return documents.ToImmutable();
            skip = checked(skip + rows.Count);
        }
    }

    private static int GetRevenueSign(TrendOrder row)
    {
        if (row.OrderType == "STORNO")
            return row.Predecessor is { } original && IsMatchingReversal(original, row)
                ? original.OrderType == "GUTSCHRIFT" ? 1 : -1 : 0;

        if (!IsIssued(row)) return 0;
        // Keep an issued original only with a verified counterpart, even when the cancellation falls in a different period.
        if (row.StateCanceled is not null and not 0 && !(row.Successor is { } reversal && IsMatchingReversal(row, reversal)))
            return 0;
        return row.OrderType == "GUTSCHRIFT" ? -1 : 1;
    }

    private static bool IsMatchingReversal(DocumentLink original, DocumentLink reversal) =>
        original is { Id: > 0, StateCanceled: not null and not 0 }
        && reversal is { Id: > 0, OrderType: "STORNO", StateCanceled: null or 0 }
        && original.Id == reversal.LinkCarriedOnFrom && original.LinkCarriedOnTo == reversal.Id
        && original.CustomerNumber == reversal.CustomerNumber && original.Currency == reversal.Currency
        && IsInvoiceOrCredit(original.OrderType) && IsIssued(original)
        && (IsIssued(reversal) || reversal.StateCanceledOrgAccounted.GetValueOrDefault() != 0);

    private static bool IsIssued(DocumentLink row) => row.StateAccounted.GetValueOrDefault() != 0
        || row.StatePrinted.GetValueOrDefault() != 0 || row.StatePayed.GetValueOrDefault() != 0;

    private static bool IsInvoiceOrCredit(string? type) =>
        type is "RECHNUNG" or "SAMMELRECHNUNG" or "TEILRECHNUNG" or "SCHLUSSRECHNUNG" or "GUTSCHRIFT";

    private static string? DocumentKind(string? type) => type switch
    {
        "RECHNUNG" => "Rechnung", "SAMMELRECHNUNG" => "Sammelrechnung", "TEILRECHNUNG" => "Teilrechnung",
        "SCHLUSSRECHNUNG" => "Schlussrechnung", "GUTSCHRIFT" => "Gutschrift", "STORNO" => "Storno",
        "AUFTRAGSBESTAETIGUNG" => "Auftragsbestätigung", _ => null
    };

    private sealed record TrendData([property: JsonPropertyName("ordersWithOffsetPaging")] TrendPage? OrdersWithOffsetPaging);
    private sealed record TrendPage([property: JsonPropertyName("items")] List<TrendOrder?>? Items,
        [property: JsonPropertyName("pageInfo")] PageInfo? PageInfo);
    private sealed record PageInfo([property: JsonPropertyName("hasNextPage"), JsonRequired] bool HasNextPage);

    private class DocumentLink
    {
        [JsonPropertyName("id")] public int Id { get; init; }
        [JsonPropertyName("orderType")] public string? OrderType { get; init; }
        [JsonPropertyName("customerNumber")] public string? CustomerNumber { get; init; }
        [JsonPropertyName("currency")] public int? Currency { get; init; }
        [JsonPropertyName("stateAccounted")] public int? StateAccounted { get; init; }
        [JsonPropertyName("statePrinted")] public int? StatePrinted { get; init; }
        [JsonPropertyName("statePayed")] public int? StatePayed { get; init; }
        [JsonPropertyName("stateCanceled")] public int? StateCanceled { get; init; }
        [JsonPropertyName("stateCanceledOrgAccounted")] public int? StateCanceledOrgAccounted { get; init; }
        [JsonPropertyName("linkCarriedOnFrom")] public int? LinkCarriedOnFrom { get; init; }
        [JsonPropertyName("linkCarriedOnTo")] public int? LinkCarriedOnTo { get; init; }
    }

    private sealed class TrendOrder : DocumentLink
    {
        [JsonPropertyName("orderNumber")] public string? OrderNumber { get; init; }
        [JsonPropertyName("supplierNumber")] public string? SupplierNumber { get; init; }
        [JsonPropertyName("entryDate")] public DateTime? EntryDate { get; init; }
        [JsonPropertyName("sumGrossTotal")] public decimal? GrossAmount { get; init; }
        [JsonPropertyName("sumTaxTotal")] public decimal? TaxAmount { get; init; }
        [JsonPropertyName("predecessor")] public DocumentLink? Predecessor { get; init; }
        [JsonPropertyName("successor")] public DocumentLink? Successor { get; init; }
    }
}
