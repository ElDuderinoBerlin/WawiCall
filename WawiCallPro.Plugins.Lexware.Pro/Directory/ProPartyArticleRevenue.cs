using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LexwareApiTokenClient.Enums;
using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

internal sealed class ProPartyArticleRevenue(IProApiSession session, ProPartyDirectory parties) : IPartyArticleRevenueSource
{
    private const int PageSize = 25;

    public async Task<PartyBusinessList<PartyArticleRevenue>> ReadArticleRevenueAsync(PartyKey party, DateOnly from,
        DateOnly before, CancellationToken cancellationToken)
    {
        if (party.Kind != PartyKind.Customer) throw new ProAdapterException(ProFailure.ForeignCompany);
        if (from >= before) throw new ArgumentOutOfRangeException(nameof(from));
        var customer = await parties.GetPartyAsync(party, cancellationToken).ConfigureAwait(false);
        if (customer?.Key != party || string.IsNullOrWhiteSpace(customer.Number))
            throw new ProAdapterException(ProFailure.InvalidResponse);
        var number = JsonSerializer.Serialize(customer.Number);
        var fromDate = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var beforeDate = before.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var ids = new HashSet<int>();
        var lines = new List<RevenueLine>();
        var incomplete = false;
        for (var skip = 0; ; )
        {
            var query = $$"""
                query PartyArticleRevenue {
                    ordersWithOffsetPaging(skip: {{skip}}, take: {{PageSize}},
                        where: { customerNumber: { eq: {{number}} },
                            orderType: { in: [RECHNUNG, SAMMELRECHNUNG, TEILRECHNUNG, SCHLUSSRECHNUNG, GUTSCHRIFT, STORNO] },
                            entryDate: { gte: "{{fromDate}}T00:00:00.0000000", lt: "{{beforeDate}}T00:00:00.0000000" } },
                        order: [{ entryDate: DESC }, { id: ASC }]) {
                        items {
                            id orderNumber customerNumber supplierNumber entryDate orderType currency sumGrossTotal
                            stateAccounted statePrinted statePayed stateCanceledOrgType stateCanceledOrgAccounted
                            positions { itemId itemNumber itemName orderLineType quantity balanceQuantityInvoiced
                                sumNetAfterDiscount sumGrossAfterDiscount }
                        }
                        pageInfo { hasNextPage }
                    }
                }
                """;
            var response = await session.ReadCompanyAsync<GqlResponse<RevenueData>>(party.Company,
                (client, token, ct) => client.CallApiWithTokenAsync<GqlResponse<RevenueData>>(token, query, ct),
                cancellationToken).ConfigureAwait(false);
            if (response is not { IsSuccess: true, Data.OrdersWithOffsetPaging: { PageInfo: { } info, Items: { } items } }
                || items.Count > PageSize || (info.HasNextPage && items.Count == 0))
                throw new ProAdapterException(ProFailure.InvalidResponse);
            foreach (var order in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (order is null || order.Id <= 0 || !ids.Add(order.Id) || order.CustomerNumber != customer.Number
                    || !string.IsNullOrWhiteSpace(order.SupplierNumber) || string.IsNullOrWhiteSpace(order.OrderNumber)
                    || order.EntryDate is not { } entry || DateOnly.FromDateTime(entry) < from || DateOnly.FromDateTime(entry) >= before
                    || order.Positions is null || order.Positions.Any(position => position is null))
                    throw new ProAdapterException(ProFailure.InvalidResponse);
                var kind = DocumentKind(order.OrderType);
                if (kind is null) throw new ProAdapterException(ProFailure.InvalidResponse);
                if (!IsIssued(order)) continue;
                var direction = RevenueDirection(order);
                if (direction == 0) continue;

                foreach (var position in order.Positions.Where(position => position.OrderLineType == "STAMM"))
                {
                    if (position.Quantity == 0) continue;
                    if (order.Currency is not > 0 || position.Quantity is null || position.SumNetAfterDiscount is null
                        || (position.ItemId is not > 0 && string.IsNullOrWhiteSpace(position.ItemNumber)))
                    {
                        incomplete = true;
                        continue;
                    }
                    // The Lexware position balance removes amounts that were billed again by a later invoice.
                    var share = order.OrderType is "GUTSCHRIFT" or "STORNO" ? 1m
                        : (position.Quantity.Value - position.BalanceQuantityInvoiced.GetValueOrDefault()) / position.Quantity.Value;
                    if (share is < 0 or > 1) { incomplete = true; continue; }
                    if (share == 0) continue;
                    lines.Add(new(order.Id, order.OrderNumber, DateOnly.FromDateTime(entry), kind, order.Currency.Value,
                        position.ItemId, position.ItemNumber?.Trim(), position.ItemName,
                        position.SumNetAfterDiscount.Value * share * direction, position.SumGrossAfterDiscount * share * direction));
                }
            }
            if (!info.HasNextPage) break;
            skip = checked(skip + items.Count);
        }

        var rows = lines.GroupBy(line => (line.Currency, Id: line.ArticleId is > 0 ? line.ArticleId : null,
                Number: line.ArticleId is > 0 ? null : line.ArticleNumber))
            .Select(article =>
            {
                var documents = article.GroupBy(line => line.DocumentId)
                    .Select(group => new PartyArticleRevenueDocument(group.First().Number, group.First().Date, group.First().Kind,
                        group.Sum(line => line.Net), SumGross(group.Select(line => line.Gross))))
                    .OrderByDescending(document => document.Date).ThenBy(document => document.Number, StringComparer.Ordinal).ToImmutableArray();
                return new PartyArticleRevenue(article.Select(line => line.ArticleNumber).FirstOrDefault(number => !string.IsNullOrWhiteSpace(number)),
                    article.Select(line => line.Description).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)),
                    article.Key.Currency, documents.Sum(document => document.NetAmount),
                    SumGross(documents.Select(document => document.GrossAmount)), null, documents);
            });
        var ranking = rows.GroupBy(row => row.CurrencyNumber).OrderBy(currency => currency.Key)
            .SelectMany(currency =>
            {
                var total = currency.Sum(row => row.NetAmount);
                return currency.OrderByDescending(row => row.NetAmount).ThenBy(row => row.ArticleNumber, StringComparer.Ordinal)
                    .Select(row => row with { SharePercent = total > 0 && !incomplete ? row.NetAmount / total * 100 : null });
            }).ToImmutableArray();
        cancellationToken.ThrowIfCancellationRequested();
        return new(ranking, incomplete ? "Einzelne Artikelpositionen fehlen wegen unvollständiger Belegdaten." : null)
            { IsComplete = !incomplete };
    }

    private static bool IsIssued(RevenueOrder order) => order.StateAccounted is not null and not 0
        || order.StatePrinted is not null and not 0 || order.StatePayed is not null and not 0
        || (order.OrderType == "STORNO" && order.StateCanceledOrgAccounted is not null and not 0);

    private static int RevenueDirection(RevenueOrder order)
    {
        // Keep the issued original and its dated reversal as separate contributions, even if the original is marked canceled.
        if (order.OrderType == "STORNO" && order.StateCanceledOrgType is not ((int)OrderType.Rechnung or (int)OrderType.Sammelrechnung
            or (int)OrderType.Teilrechnung or (int)OrderType.Schlussrechnung or (int)OrderType.Gutschrift)) return 0;
        var expectedSign = order.OrderType switch
        {
            "STORNO" when order.StateCanceledOrgType == (int)OrderType.Gutschrift => 1,
            "STORNO" or "GUTSCHRIFT" => -1,
            _ => 0
        };
        if (expectedSign == 0) return 1;
        var rawTotal = order.SumGrossTotal ?? order.Positions!.Sum(position => position.SumNetAfterDiscount.GetValueOrDefault());
        return rawTotal == 0 ? (order.OrderType == "GUTSCHRIFT" ? -1 : 1) : expectedSign * Math.Sign(rawTotal);
    }

    private static string? DocumentKind(string? type) => type switch
    {
        "RECHNUNG" => "Rechnung", "SAMMELRECHNUNG" => "Sammelrechnung", "TEILRECHNUNG" => "Teilrechnung",
        "SCHLUSSRECHNUNG" => "Schlussrechnung", "GUTSCHRIFT" => "Gutschrift", "STORNO" => "Storno", _ => null
    };

    private static decimal? SumGross(IEnumerable<decimal?> values)
    {
        var total = 0m;
        foreach (var value in values)
        {
            if (!value.HasValue) return null;
            total += value.Value;
        }
        return total;
    }

    private sealed record RevenueData([property: JsonPropertyName("ordersWithOffsetPaging")] RevenuePage? OrdersWithOffsetPaging);
    private sealed record RevenuePage([property: JsonPropertyName("items")] List<RevenueOrder>? Items,
        [property: JsonPropertyName("pageInfo")] RevenuePageInfo? PageInfo);
    private sealed record RevenuePageInfo([property: JsonPropertyName("hasNextPage"), JsonRequired] bool HasNextPage);
    private sealed record RevenueOrder(
        [property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("orderNumber")] string? OrderNumber,
        [property: JsonPropertyName("customerNumber")] string? CustomerNumber,
        [property: JsonPropertyName("supplierNumber")] string? SupplierNumber,
        [property: JsonPropertyName("entryDate")] DateTime? EntryDate,
        [property: JsonPropertyName("orderType")] string? OrderType,
        [property: JsonPropertyName("currency")] int? Currency,
        [property: JsonPropertyName("sumGrossTotal")] decimal? SumGrossTotal,
        [property: JsonPropertyName("stateAccounted")] int? StateAccounted,
        [property: JsonPropertyName("statePrinted")] int? StatePrinted,
        [property: JsonPropertyName("statePayed")] int? StatePayed,
        [property: JsonPropertyName("stateCanceledOrgType")] int? StateCanceledOrgType,
        [property: JsonPropertyName("stateCanceledOrgAccounted")] int? StateCanceledOrgAccounted,
        [property: JsonPropertyName("positions")] List<RevenuePosition>? Positions);
    private sealed record RevenuePosition(
        [property: JsonPropertyName("itemId")] int? ItemId,
        [property: JsonPropertyName("itemNumber")] string? ItemNumber,
        [property: JsonPropertyName("itemName")] string? ItemName,
        [property: JsonPropertyName("orderLineType")] string? OrderLineType,
        [property: JsonPropertyName("quantity")] decimal? Quantity,
        [property: JsonPropertyName("balanceQuantityInvoiced")] decimal? BalanceQuantityInvoiced,
        [property: JsonPropertyName("sumNetAfterDiscount")] decimal? SumNetAfterDiscount,
        [property: JsonPropertyName("sumGrossAfterDiscount")] decimal? SumGrossAfterDiscount);
    private sealed record RevenueLine(int DocumentId, string Number, DateOnly Date, string Kind, int Currency, int? ArticleId,
        string? ArticleNumber, string? Description, decimal Net, decimal? Gross);
}
