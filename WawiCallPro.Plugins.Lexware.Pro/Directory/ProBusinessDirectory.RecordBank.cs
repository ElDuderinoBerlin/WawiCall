using System.Text.Json;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.Plugins.Lexware.Pro;

public sealed partial class ProBusinessDirectory
{
    private static readonly (string Key, string Caption)[] BankFields =
        [("iban", "IBAN"), ("bic", "BIC"), ("bankName", "Bank"), ("accountOwner", "Kontoinhaber"), ("differentOwner", "Abweichender Kontoinhaber")];

    internal async Task<PartyRecordField[]> ReadBankSectionAsync(PartyKey owner, CancellationToken token)
    {
        var record = await ReadRecordSectionAsync(owner,
            "bankAccount { iban bic bankName accountOwner differentOwner accountNumber codeNumber }", token).ConfigureAwait(false);
        var bank = record.GetProperty("bankAccount");
        var fields = BankFields.Select((field, index) => new PartyRecordField(field.Caption,
            index == 4 ? (bank.ValueKind == JsonValueKind.Object && bank.GetProperty(field.Key).ValueKind == JsonValueKind.True ? "true" : "false")
                : bank.ValueKind == JsonValueKind.Object ? TextValue(bank, field.Key) : "",
            Boolean: index == 4)).ToList();
        var accountNumber = bank.ValueKind == JsonValueKind.Object ? TextValue(bank, "accountNumber") : "";
        fields.Add(new("Kontonummer", accountNumber.Length == 0 ? "–" : "•••• " + accountNumber[^Math.Min(4, accountNumber.Length)..], false));
        var bankCode = bank.ValueKind == JsonValueKind.Object ? bank.GetProperty("codeNumber") : default;
        var bankCodeText = bankCode.ValueKind switch
        {
            JsonValueKind.Number => bankCode.GetRawText(),
            JsonValueKind.String => bankCode.GetString() ?? "",
            _ => ""
        };
        fields.Add(new("Bankleitzahl", bankCodeText.Length == 0 ? "–" : bankCodeText, false));
        return fields.ToArray();
    }

    internal async Task<PartyRecordField[]> SaveBankSectionAsync(PartyKey owner, PartyRecordField[] baseline, string[] draft, CancellationToken token)
    {
        var current = await ReadBankSectionAsync(owner, token).ConfigureAwait(false);
        VerifySection(current, baseline, draft);
        if (draft[0] != current[0].Value && draft[0].Length != 0 && !ValidIban(draft[0]))
            throw new PartyMasterDataValidationException("Die IBAN ist ungültig. Bitte ohne Leerzeichen und in Großbuchstaben eingeben.");
        if (draft[4] is not ("true" or "false")) throw new PartyMasterDataValidationException("Ungültiger Kontoinhaberstatus.");
        var fields = BankFields.Select((field, index) => (field.Key, Index: index))
            .Where(item => current[item.Index].Value != draft[item.Index])
            .Select(item => item.Key + ": " + (item.Index == 4 ? draft[item.Index] : JsonSerializer.Serialize(draft[item.Index])));
        var input = string.Join(", ", fields);
        if (input.Length == 0) return current;
        await WriteRecordSectionAsync(owner, "update" + EntityTitle(RecordEntity(owner)) + "BankAccount",
            $"bankAccount: {{ {input} }}", token).ConfigureAwait(false);
        return ConfirmSection(await ReadBankSectionAsync(owner, token).ConfigureAwait(false), current, draft);
    }

    private static bool ValidIban(string value)
    {
        if (value.Length is < 15 or > 34 || !char.IsAsciiLetterUpper(value[0]) || !char.IsAsciiLetterUpper(value[1])
            || !char.IsAsciiDigit(value[2]) || !char.IsAsciiDigit(value[3])) return false;
        var remainder = 0;
        foreach (var character in value[4..] + value[..4])
        {
            if (char.IsAsciiDigit(character)) remainder = (remainder * 10 + character - '0') % 97;
            else if (char.IsAsciiLetterUpper(character)) remainder = (remainder * 100 + character - 'A' + 10) % 97;
            else return false;
        }
        return remainder == 1;
    }

    private static void VerifySection(PartyRecordField[] current, PartyRecordField[] baseline, string[] draft)
    {
        if (!current.Select(field => (field.Caption, field.Value, field.CanWrite, field.SourceId))
            .SequenceEqual(baseline.Select(field => (field.Caption, field.Value, field.CanWrite, field.SourceId))))
            throw new PartyMasterDataConflictException();
        if (draft.Length != current.Length || current.Where((field, index) => field.CanWrite && draft[index].Any(char.IsControl)).Any())
            throw new PartyMasterDataValidationException("Ungültige Eingabe.");
    }

    private static PartyRecordField[] ConfirmSection(PartyRecordField[] saved, PartyRecordField[] current, string[] draft)
    {
        foreach (var (field, index) in current.Select((field, index) => (field, index)))
            if (field.CanWrite && !saved.Any(value => value.Caption == field.Caption && value.Value == draft[index]))
                throw new ProAdapterException(ProFailure.InvalidResponse);
        return saved;
    }
}
