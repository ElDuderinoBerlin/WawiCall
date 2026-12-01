using System.Collections.Immutable;
using Inputs = Quantarix.Lexware.APIService.Models.Inputs;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

internal sealed class ProPartyPurchases(IProApiSession session, ProPartyDirectory parties) : IPartyPurchaseSource
{
    public async Task<PartyBusinessList<PartyPurchase>> ReadPurchasesAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (party.Kind == PartyKind.Customer)
            return new([], "Für Kunden bietet Lexware Pro keine eindeutige Zuordnung zu Einkaufsbelegen.");
        if (party.Kind != PartyKind.Supplier) throw new ProAdapterException(ProFailure.ForeignCompany);
        if (from >= before) throw new ArgumentOutOfRangeException(nameof(from));
        var supplier = await parties.GetPartyAsync(party, token).ConfigureAwait(false);
        if (supplier?.Key != party || string.IsNullOrWhiteSpace(supplier.Number))
            throw new ProAdapterException(ProFailure.InvalidResponse);
        var filter = new Inputs.OrderDataFilterInput
        {
            SupplierNumber = new() { Eq = supplier.Number },
            OrderType = new() { In = [Inputs.OrderType.BESTELLUNG, Inputs.OrderType.WARENEINGANG, Inputs.OrderType.EINGANGSRECHNUNG] },
            EntryDate = new() { Gte = from.ToDateTime(TimeOnly.MinValue), Lt = before.ToDateTime(TimeOnly.MinValue) }
        };
        var result = ImmutableArray.CreateBuilder<PartyPurchase>();
        var seen = new HashSet<int>();
        for (var skip = 0; ; )
        {
            const int pageSize = 25;
            var page = await session.ReadCompanyAsync(party.Company,
                (client, apiToken, ct) => client.GetOrdersPageAsync(apiToken, skip, pageSize, filter,
                    [new Inputs.OrderDataSortInput { EntryDate = Inputs.SortEnumType.DESC }], ct), token).ConfigureAwait(false);
            if (page is not { PageInfo: { } info, Items: { } items } || items.Count > pageSize || (info.HasNextPage && items.Count == 0))
                throw new ProAdapterException(ProFailure.InvalidResponse);
            foreach (var order in items)
            {
                token.ThrowIfCancellationRequested();
                if (order is null || order.Id <= 0 || !seen.Add(order.Id) || order.SupplierNumber != supplier.Number || order.EntryDate is not { } entry)
                    throw new ProAdapterException(ProFailure.InvalidResponse);
                var date = DateOnly.FromDateTime(entry);
                if (date < from || date >= before) throw new ProAdapterException(ProFailure.InvalidResponse);
                var kind = order.OrderType switch
                {
                    "BESTELLUNG" => PartyPurchaseKind.Order,
                    "WARENEINGANG" => PartyPurchaseKind.GoodsReceipt,
                    "EINGANGSRECHNUNG" => PartyPurchaseKind.Invoice,
                    _ => throw new ProAdapterException(ProFailure.InvalidResponse)
                };
                if (order.StateCanceled is null or 0) result.Add(new(order.OrderNumber, date, kind, order.ProjectNumber));
            }
            if (!info.HasNextPage) return new(result.ToImmutable());
            skip = checked(skip + items.Count);
        }
    }
}
