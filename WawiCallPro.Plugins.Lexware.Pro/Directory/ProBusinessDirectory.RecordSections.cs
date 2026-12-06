using System.Globalization;
using System.Text.Json;
using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

public sealed partial class ProBusinessDirectory
{
    private static readonly (string Key, string Caption)[] ContactFields =
    [
        ("salutation", "Anrede"), ("title", "Titel"), ("firstName", "Vorname"), ("lastName", "Nachname"),
        ("position", "Position"), ("department", "Abteilung"), ("email1", "E-Mail 1"), ("email2", "E-Mail 2"),
        ("phone1", "Telefon 1"), ("phone2", "Telefon 2"), ("mobil", "Mobil"), ("fax", "Fax"), ("comment", "Bemerkung")
    ];

    internal async Task<Dictionary<int, string[]>> ReadContactFieldsAsync(PartyKey owner, CancellationToken token)
    {
        var fields = "contactPersons { id " + string.Join(" ", ContactFields.Select(field => field.Key)) + " }";
        var record = await ReadRecordSectionAsync(owner, fields, token).ConfigureAwait(false);
        if (record.GetProperty("contactPersons") is not { ValueKind: JsonValueKind.Array } contacts)
            throw new ProAdapterException(ProFailure.InvalidResponse);
        return contacts.EnumerateArray().ToDictionary(contact => contact.GetProperty("id").GetInt32(),
            contact => ContactFields.Select(field => TextValue(contact, field.Key)).ToArray());
    }

    internal async Task SaveContactFieldsAsync(PartyKey owner, int contactId, string[] original, string[] changes, CancellationToken token)
    {
        var current = await ReadContactFieldsAsync(owner, token).ConfigureAwait(false);
        if (!current.TryGetValue(contactId, out var fields) || !fields.SequenceEqual(original))
            throw new PartyMasterDataConflictException();
        var fieldNames = ContactFields.Select(field => field.Key).ToArray();
        var values = ChangedFields(fieldNames, original, changes);
        if (values.Length == 0) return;

        var entity = RecordEntity(owner);
        await WriteRecordSectionAsync(owner, "update" + EntityTitle(entity) + "ContactPerson",
            $"contactPerson: {{ id: {contactId.ToString(CultureInfo.InvariantCulture)}, {values} }}",
            token, identityField: "id").ConfigureAwait(false);
        var saved = await ReadContactFieldsAsync(owner, token).ConfigureAwait(false);
        if (!saved.TryGetValue(contactId, out var result) || !result.SequenceEqual(changes))
            throw new ProAdapterException(ProFailure.InvalidResponse);
    }

    internal static IReadOnlyList<WawiCallPro.Plugin.Windows.PartyRecordField> DescribeContactFields(string[] values) =>
        ContactFields.Select((field, index) => new WawiCallPro.Plugin.Windows.PartyRecordField(
            field.Caption, values[index], Multiline: field.Key == "comment")).ToArray();

    private async Task<JsonElement> ReadRecordSectionAsync(PartyKey owner, string fields, CancellationToken token)
    {
        var entity = RecordEntity(owner);
        var id = RecordId(owner);
        var query = $"query {{ party: {entity}(id: {owner.ExternalId}) {{ id {fields} }} }}";
        var result = await session.ReadCompanyAsync(owner.Company, (client, apiToken, ct) =>
            client.CallApiWithTokenAsync<GqlResponse<JsonElement>>(apiToken, query, ct), token).ConfigureAwait(false);
        if (!result.IsSuccess || result.Data.ValueKind != JsonValueKind.Object
            || !result.Data.TryGetProperty("party", out var party) || party.ValueKind != JsonValueKind.Object
            || party.GetProperty("id").GetInt32() != id)
            throw new ProAdapterException(ProFailure.InvalidResponse);
        return party;
    }

    private async Task WriteRecordSectionAsync(PartyKey owner, string mutation, string input, CancellationToken token,
        string? identityField = null)
    {
        var entity = RecordEntity(owner);
        var id = RecordId(owner);
        identityField ??= entity + "Id";
        var query = $"mutation {{ updated: {mutation}(input: {{ data: {{ {identityField}: {owner.ExternalId}, {input} }} }}) "
            + $"{{ party: {entity} {{ id }} errors {{ __typename }} }} }}";
        var result = await session.WriteCompanyAsync(owner.Company, (client, apiToken, ct) =>
            client.CallApiWithTokenAsync<GqlResponse<MasterDataMutation>>(apiToken, query, ct), token).ConfigureAwait(false);
        if (!result.IsSuccess || result.Data?.Updated is not { Party.Id: var saved, Errors: null or { Length: 0 } } || saved != id)
            throw new ProAdapterException(ProFailure.InvalidResponse);
    }

    private static string ChangedFields(string[] names, string[] original, string[] changes)
    {
        if (changes.Length != names.Length || changes.Any(value => value.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'))))
            throw new PartyMasterDataValidationException("Ungültige Eingabe.");
        return string.Join(", ", names.Select((name, index) => (name, index))
            .Where(field => original[field.index] != changes[field.index])
            .Select(field => field.name + ": " + JsonSerializer.Serialize(changes[field.index])));
    }

    private static string TextValue(JsonElement record, string name) => record.GetProperty(name).GetString() ?? "";
    private static string EntityTitle(string entity) => char.ToUpperInvariant(entity[0]) + entity[1..];
    private static string RecordEntity(PartyKey owner) => owner.Kind switch
    {
        PartyKind.Customer when owner.OwnerExternalId is null => "customer",
        PartyKind.Supplier when owner.OwnerExternalId is null => "supplier",
        _ => throw new ProAdapterException(ProFailure.InvalidResponse)
    };

    private static int RecordId(PartyKey owner) =>
        int.TryParse(owner.ExternalId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
        && id > 0 && id.ToString(CultureInfo.InvariantCulture) == owner.ExternalId
            ? id : throw new ProAdapterException(ProFailure.InvalidResponse);
}
