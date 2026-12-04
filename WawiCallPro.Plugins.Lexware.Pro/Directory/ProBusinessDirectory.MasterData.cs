using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

public sealed partial class ProBusinessDirectory
{
    public async Task<PartyMasterData?> GetMasterDataAsync(PartyKey key, CancellationToken cancellationToken)
    {
        if (key.Kind is not (PartyKind.Customer or PartyKind.Supplier)) return null;
        var party = await parties.GetPartyAsync(key, cancellationToken).ConfigureAwait(false);
        var field = key.Kind == PartyKind.Customer ? "invoiceAddress" : "orderAddress";
        var address = party?.Addresses.SingleOrDefault(value => value.Source?.FieldName == field);
        return party is not null && address is not null ? new PartyMasterData(party, address) : null;
    }

    public async Task<PartyMasterData> SaveMasterDataAsync(PartyMasterData original, PartyMasterFields changes, CancellationToken cancellationToken)
    {
        var key = original.Party.Key;
        var current = await GetMasterDataAsync(key, cancellationToken).ConfigureAwait(false);
        if (current is null || current.Fields != original.Fields || current.Address.ExternalId != original.Address.ExternalId)
            throw new PartyMasterDataConflictException();
        if (current.Fields == changes) return current;

        var id = int.Parse(key.ExternalId, NumberStyles.None, CultureInfo.InvariantCulture);
        var fields = current.Fields;
        var input = new List<string>();
        foreach (var (name, previous, value) in new[]
        {
            ("company", fields.Company, changes.Company), ("firstName", fields.FirstName, changes.FirstName),
            ("lastName", fields.LastName, changes.LastName), ("street", fields.Street, changes.Street),
            ("postalcode", fields.PostalCode, changes.PostalCode), ("city", fields.City, changes.City),
            ("email", fields.Email, changes.Email), ("telephone", fields.Telephone, changes.Telephone)
        })
        {
            if (previous != value) input.Add(name + ": " + JsonSerializer.Serialize(value));
        }
        var (mutation, entity, address) = key.Kind == PartyKind.Customer
            ? ("updateCustomerInvoiceAddress", "customer", "invoiceAddress")
            : ("updateSupplierOrderAddress", "supplier", "orderAddress");
        var document = $"mutation {{ updated: {mutation}(input: {{ data: {{ {entity}Id: {id.ToString(CultureInfo.InvariantCulture)}, "
            + $"{address}: {{ {string.Join(", ", input)} }} }} }}) {{ party: {entity} {{ id }} errors {{ __typename }} }} }}";
        var result = await session.WriteCompanyAsync(key.Company, (client, token, ct) =>
            client.CallApiWithTokenAsync<GqlResponse<MasterDataMutation>>(token, document, ct), cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess || result.Data?.Updated is not { Party.Id: var savedId, Errors: null or { Length: 0 } }
            || savedId != id)
            throw new ProAdapterException(ProFailure.InvalidResponse);

        var saved = await GetMasterDataAsync(key, cancellationToken).ConfigureAwait(false);
        return saved?.Fields == changes ? saved : throw new ProAdapterException(ProFailure.InvalidResponse);
    }

    private sealed class MasterDataMutation
    {
        [JsonPropertyName("updated")] public MasterDataPayload? Updated { get; set; }
    }

    private sealed class MasterDataPayload
    {
        [JsonPropertyName("party")] public MasterDataIdentity? Party { get; set; }
        [JsonPropertyName("errors")] public JsonElement[]? Errors { get; set; }
    }

    private sealed class MasterDataIdentity
    {
        [JsonPropertyName("id")] public int Id { get; set; }
    }
}
