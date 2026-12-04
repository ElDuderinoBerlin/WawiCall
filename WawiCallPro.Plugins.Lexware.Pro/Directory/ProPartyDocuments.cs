using System.Collections.Immutable;
using System.Text.Json;
using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

/// <summary>Reads document metadata through orders with a verified business partner number.</summary>
internal sealed class ProPartyDocuments(IProApiSession session)
{
    internal async Task<PartyBusinessList<PartyDocument>> GetAsync(PartyKey owner, string? number, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(number))
            return new([], "Für den Geschäftspartner fehlt eine Belegnummern-Zuordnung.") { IsComplete = false };
        var field = owner.Kind switch
        {
            PartyKind.Customer => "customerNumber",
            PartyKind.Supplier => "supplierNumber",
            _ => throw new ProAdapterException(ProFailure.ForeignCompany)
        };
        var records = ImmutableArray.CreateBuilder<PartyDocument>();
        var seenOrders = new HashSet<int>();
        const int pageSize = 25;
        var escapedNumber = JsonSerializer.Serialize(number);
        for (var skip = 0; ; skip = checked(skip + pageSize))
        {
            var query = $$"""
                query PartyDocuments {
                    ordersWithOffsetPaging(skip: {{skip}}, take: {{pageSize}},
                        where: { {{field}}: { eq: {{escapedNumber}} } }, order: [{ id: ASC }]) {
                        items {
                            id orderNumber {{field}}
                            documents { documentName orderDocumentName description contactDate createdDate }
                        }
                        pageInfo { hasNextPage }
                    }
                }
                """;
            var result = await session.ReadCompanyAsync<GqlResponse<OrdersOffsetPageData>>(owner.Company,
                (client, apiToken, ct) => client.CallApiWithTokenAsync<GqlResponse<OrdersOffsetPageData>>(apiToken, query, ct), token)
                .ConfigureAwait(false);
            if (result is not { IsSuccess: true, Data.OrdersWithOffsetPaging: { PageInfo: { } info, Items: { } orders } }
                || orders.Count > pageSize || info.HasNextPage && orders.Count != pageSize)
                throw new ProAdapterException(ProFailure.InvalidResponse);
            foreach (var order in orders)
            {
                token.ThrowIfCancellationRequested();
                if (order.Id <= 0 || !seenOrders.Add(order.Id)
                    || (owner.Kind == PartyKind.Customer ? order.CustomerNumber : order.SupplierNumber) != number)
                    throw new ProAdapterException(ProFailure.InvalidResponse);
                foreach (var document in order.Documents ?? [])
                    records.Add(new(document.DocumentName ?? document.OrderDocumentName, document.Description,
                        order.OrderNumber, document.ContactDate ?? document.CreatedDate));
            }
            if (!info.HasNextPage)
                return new(records.ToImmutable(), "Dokumente aus zugeordneten Lexware-Vorgängen");
        }
    }
}
