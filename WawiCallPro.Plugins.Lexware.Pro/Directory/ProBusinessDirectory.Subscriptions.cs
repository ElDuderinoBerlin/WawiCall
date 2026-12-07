using System.Globalization;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using Inputs = Quantarix.Lexware.APIService.Models.Inputs;

namespace WawiCallPro.Plugins.Lexware.Pro;

public sealed partial class ProBusinessDirectory : IPartySubscriptionTemplateSource
{
    public async Task<PartyBusinessList<PartySubscriptionTemplate>> ReadSubscriptionTemplatesAsync(PartyKey party, CancellationToken token)
    {
        if (party.Kind is not (PartyKind.Customer or PartyKind.Supplier)
            || !int.TryParse(party.ExternalId, NumberStyles.None, CultureInfo.InvariantCulture, out var ownerId) || ownerId <= 0)
            throw new ProAdapterException(ProFailure.ForeignCompany);

        var owner = await parties.GetPartyAsync(party, token).ConfigureAwait(false);
        if (owner?.Key != party || string.IsNullOrWhiteSpace(owner.Number))
            return new([], "Für diesen Geschäftspartner fehlt eine eindeutige Nummer zur Abo-Zuordnung.") { IsComplete = false };
        var numberFilter = new Inputs.StringOperationFilterInput { Eq = owner.Number };
        var isCustomer = party.Kind == PartyKind.Customer;
        var filter = isCustomer ? new Inputs.SubscriptionTemplateDataFilterInput { CustomerNumber = numberFilter }
            : new Inputs.SubscriptionTemplateDataFilterInput { SupplierNumber = numberFilter };
        var rows = await session.ReadCompanyAsync(party.Company,
            (client, apiToken, ct) => client.GetSubscriptionTemplatesAsync(apiToken, filter, cancellationToken: ct), token).ConfigureAwait(false);
        if (rows.Any(row => row is null || row.Id <= 0 || (isCustomer
                ? row.Customer?.Id != ownerId || row.CustomerNumber != owner.Number
                : row.Supplier?.Id != ownerId || row.SupplierNumber != owner.Number))
            || rows.Select(row => row.Id).Distinct().Count() != rows.Count)
            throw new ProAdapterException(ProFailure.InvalidResponse);

        return new([.. rows.OrderByDescending(row => row.SubscriptionBegin)
            .ThenBy(row => row.OrderNumber, StringComparer.Ordinal).ThenBy(row => row.Id)
            .Select(row => new PartySubscriptionTemplate(row.OrderNumber, row.SubscriptionBegin, row.SubscriptionEnd,
                row.SubscriptionClosed is { } closed ? closed != 0 : null, row.SumGrossTotal, row.Currency,
                [.. (row.Positions ?? []).OfType<Quantarix.Lexware.APIService.Models.SubscriptionTemplatePositionData>()
                    .Select(position => new PartyOrderPosition(position.OrderLinePositionNumber, position.ItemId, position.ItemNumber,
                        position.ItemName ?? position.OrderLineText, position.ItemUnit, position.Quantity)
                    {
                        UnitPrice = position.ItemPriceNet,
                        NetLineTotal = position.SumNetAfterDiscount
                    })]))]);
    }
}
