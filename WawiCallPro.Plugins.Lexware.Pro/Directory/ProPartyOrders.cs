using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

internal sealed class ProPartyOrders(IProApiSession session, ProPartyDirectory parties) : IPartyOrderSource
{
    private const int PageSize = 25;

    public async Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken)
    {
        var (numberField, orderType) = party.Kind switch
        {
            PartyKind.Customer => ("customerNumber", "AUFTRAGSBESTAETIGUNG"),
            PartyKind.Supplier => ("supplierNumber", "BESTELLUNG"),
            _ => throw new ProAdapterException(ProFailure.ForeignCompany)
        };
        if (from >= before) throw new ArgumentOutOfRangeException(nameof(from));
        var record = await parties.GetPartyAsync(party, cancellationToken).ConfigureAwait(false);
        if (record?.Key != party || string.IsNullOrWhiteSpace(record.Number))
            throw new ProAdapterException(ProFailure.InvalidResponse);
        var escapedNumber = JsonSerializer.Serialize(record.Number);
        var firstDate = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var lastDate = before.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var orders = ImmutableArray.CreateBuilder<PartyOrder>();
        var ids = new HashSet<int>();
        for (var skip = 0; ; )
        {
            var query = $$"""
                query PartyOrders {
                    ordersWithOffsetPaging(skip: {{skip}}, take: {{PageSize}},
                        where: { {{numberField}}: { eq: {{escapedNumber}} }, orderType: { eq: {{orderType}} },
                            entryDate: { gte: "{{firstDate}}T00:00:00.0000000", lt: "{{lastDate}}T00:00:00.0000000" } },
                        order: [{ entryDate: DESC }, { id: ASC }]) {
                        items {
                            id orderNumber orderType {{numberField}} entryDate stateCanceled stateDelivered stateCarriedOn sumGrossTotal currency
                            positions { orderLinePositionNumber itemId itemNumber itemName orderLineText itemUnit quantity sumPrice sumNet }
                        }
                        pageInfo { hasNextPage }
                    }
                }
                """;
            var response = await session.ReadCompanyAsync<GqlResponse<OrdersOffsetPageData>>(party.Company,
                (client, token, ct) => client.CallApiWithTokenAsync<GqlResponse<OrdersOffsetPageData>>(token, query, ct),
                cancellationToken).ConfigureAwait(false);
            if (response is not { IsSuccess: true, Data.OrdersWithOffsetPaging: { PageInfo: { } info, Items: { } items } }
                || items.Count > PageSize || (info.HasNextPage && items.Count == 0))
                throw new ProAdapterException(ProFailure.InvalidResponse);
            foreach (var order in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (order is null || order.Id <= 0 || !ids.Add(order.Id) || order.OrderType != orderType
                    || (party.Kind == PartyKind.Customer ? order.CustomerNumber : order.SupplierNumber) != record.Number
                    || order.EntryDate is not { } entry || DateOnly.FromDateTime(entry) < from || DateOnly.FromDateTime(entry) >= before
                    || order.Positions is null || order.Positions.Any(position => position is null))
                    throw new ProAdapterException(ProFailure.InvalidResponse);
                if (order.StateCanceled is not null and not 0) continue;
                orders.Add(new(order.Id, order.OrderNumber, DateOnly.FromDateTime(entry), order.Positions.Select(position =>
                    new PartyOrderPosition(position.OrderLinePositionNumber, position.ItemId, position.ItemNumber,
                        string.IsNullOrWhiteSpace(position.ItemName) ? position.OrderLineText : position.ItemName,
                        position.ItemUnit, position.Quantity) { UnitPrice = position.SumPrice, NetLineTotal = position.SumNet }).ToImmutableArray())
                {
                    Status = order.StateCarriedOn == 1 ? "Weitergeführt" : order.StateDelivered == 1 ? "Geliefert" : null,
                    GrossTotal = order.SumGrossTotal,
                    CurrencyNumber = order.Currency
                });
            }
            if (!info.HasNextPage) return orders.ToImmutable();
            skip = checked(skip + items.Count);
        }
    }
}
