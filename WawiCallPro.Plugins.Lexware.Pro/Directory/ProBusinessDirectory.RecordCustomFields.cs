using System.Text.Json;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

public sealed partial class ProBusinessDirectory
{
    internal sealed record CustomField(int Number, string Caption, string Value, bool CanWrite);

    internal async Task<CustomField[]> ReadRecordCustomFieldsAsync(PartyKey owner, CancellationToken token)
    {
        var type = RecordEntity(owner).ToUpperInvariant();
        var record = await ReadRecordSectionAsync(owner,
            "userDefinedFields { number name type value } userDefined1 userDefined2 userDefined3 userDefined4 userDefined5 userDefined6",
            token).ConfigureAwait(false);
        var catalog = await session.ReadCompanyAsync(owner.Company,
            (client, apiToken, ct) => client.GetUserDefinedFieldsAsync(apiToken, ct), token).ConfigureAwait(false);
        var configured = catalog.Where(field => string.Equals(field.Type, type, StringComparison.OrdinalIgnoreCase)
            && field.Number is > 0 && !string.IsNullOrWhiteSpace(field.Name))
            .ToDictionary(field => field.Number!.Value, field => field.Name!);
        var values = record.GetProperty("userDefinedFields");
        var embedded = values.ValueKind == JsonValueKind.Null ? new Dictionary<int, JsonElement>()
            : values.EnumerateArray().Where(field => TextValue(field, "type") == type)
                .ToDictionary(field => field.GetProperty("number").GetInt32());
        var result = new List<CustomField>();
        foreach (var number in configured.Keys.Union(embedded.Keys).Union(Enumerable.Range(1, 6)).Order())
        {
            var entry = embedded.GetValueOrDefault(number);
            var hasEntry = entry.ValueKind == JsonValueKind.Object;
            var caption = configured.GetValueOrDefault(number) ?? (hasEntry ? TextValue(entry, "name") : "");
            var fixedSlot = number is >= 1 and <= 6;
            var value = fixedSlot ? TextValue(record, $"userDefined{number}") : hasEntry ? TextValue(entry, "value") : "";
            if (string.IsNullOrWhiteSpace(caption) && value.Length == 0) continue;
            var canWrite = fixedSlot && !string.IsNullOrWhiteSpace(caption);
            result.Add(new(number, string.IsNullOrWhiteSpace(caption) ? $"Freifeld {number}" : caption, value, canWrite));
        }
        return result.ToArray();
    }

    internal async Task<CustomField[]> SaveRecordCustomFieldsAsync(PartyKey owner, CustomField[] original, string[] changes,
        CancellationToken token)
    {
        var current = await ReadRecordCustomFieldsAsync(owner, token).ConfigureAwait(false);
        if (!current.SequenceEqual(original)) throw new PartyMasterDataConflictException();
        if (changes.Length != current.Length || current.Where((field, index) => !field.CanWrite && field.Value != changes[index]).Any())
            throw new PartyMasterDataValidationException("Dieses Freifeld ist schreibgeschützt.");
        var expected = current.Select((field, index) => field with { Value = changes[index] }).ToArray();
        var input = ChangedFields(current.Select(field => $"userDefined{field.Number}").ToArray(),
            current.Select(field => field.Value).ToArray(), changes);
        if (input.Length == 0) return current;
        await WriteRecordSectionAsync(owner, "update" + EntityTitle(RecordEntity(owner)) + "UserDefinedFields",
            $"userDefinedFields: {{ {input} }}", token).ConfigureAwait(false);
        var saved = await ReadRecordCustomFieldsAsync(owner, token).ConfigureAwait(false);
        return saved.SequenceEqual(expected) ? saved : throw new ProAdapterException(ProFailure.InvalidResponse);
    }
}
