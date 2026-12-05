using System.Text.Json;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.Plugins.Lexware.Pro;

public sealed partial class ProBusinessDirectory
{
    private static readonly IReadOnlyDictionary<string, string> InvoiceFormats = new Dictionary<string, string>
    {
        ["PDF_SIGNED"] = "Signiertes PDF", ["X_RECHNUNG"] = "XRechnung", ["ZUGFERD_BASIC"] = "ZUGFeRD Basic",
        ["ZUGFERD_EN16931"] = "ZUGFeRD EN 16931", ["ZUGFERD_EXTENDED"] = "ZUGFeRD Extended"
    };

    internal async Task<PartyRecordField[]> ReadInvoiceSectionAsync(PartyKey owner, CancellationToken token)
    {
        const string address = "invoiceAddress { company firstName lastName email }";
        const string invoiceFields = " electronicInvoiceCountryCode electronicInvoiceRoutingId";
        var rich = owner.Kind == PartyKind.Customer;
        JsonElement record;
        if (rich)
        {
            try
            {
                record = await ReadRecordSectionAsync(owner, address + invoiceFields
                    + " usesElectronicInvoice electronicInvoiceShipmentType electronicInvoiceAddAttachmentsToMail", token).ConfigureAwait(false);
            }
            catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.ApiUnavailable)
            {
                rich = false;
                record = await ReadRecordSectionAsync(owner, address + " useElectronicInvoice electronicInvoiceCountryCode", token).ConfigureAwait(false);
            }
        }
        else
            record = await ReadRecordSectionAsync(owner, address + invoiceFields
                + " useElectronicInvoice electronicInvoiceShipmentType electronicInvoiceAddAttachmentsToMail electronicInvoiceRecipientEmail useElectronicInvoiceRecipientEmail",
                token).ConfigureAwait(false);

        var invoice = record.GetProperty("invoiceAddress");
        var recipient = invoice.ValueKind == JsonValueKind.Object
            ? string.Join(" ", new[] { "company", "firstName", "lastName" }.Select(field => TextValue(invoice, field)).Where(value => value.Length > 0)) : "";
        var mail = record.TryGetProperty("useElectronicInvoiceRecipientEmail", out var useRecipient) && InvoiceFlag(useRecipient)
            ? OptionalText(record, "electronicInvoiceRecipientEmail") : "";
        if (mail.Length == 0 && invoice.ValueKind == JsonValueKind.Object) mail = TextValue(invoice, "email");
        var format = OptionalText(record, "electronicInvoiceShipmentType");
        var active = InvoiceFlag(record.GetProperty(rich ? "usesElectronicInvoice" : "useElectronicInvoice"));
        var hasAttachment = record.TryGetProperty("electronicInvoiceAddAttachmentsToMail", out var flag);
        return
        [
            new("Rechnungsempfänger", recipient, false),
            new("Rechnungs-E-Mail", mail, false),
            new("Elektronische Rechnung", FlagText(active, rich), rich, Boolean: rich),
            new("Versandformat", InvoiceFormats.GetValueOrDefault(format, format), rich && (format.Length == 0 || InvoiceFormats.ContainsKey(format)),
                Choices: format.Length == 0 ? ["", .. InvoiceFormats.Values] : InvoiceFormats.Values.ToArray()),
            new("Anhänge zur E-Mail", hasAttachment ? FlagText(InvoiceFlag(flag), rich) : "–", rich, Boolean: rich),
            new("Ländercode", OptionalText(record, "electronicInvoiceCountryCode"), rich),
            new("Leitweg-ID", OptionalText(record, "electronicInvoiceRoutingId"), rich)
        ];
    }

    internal async Task<PartyRecordField[]> SaveInvoiceSectionAsync(PartyKey owner, PartyRecordField[] baseline,
        string[] draft, CancellationToken token)
    {
        var current = await ReadInvoiceSectionAsync(owner, token).ConfigureAwait(false);
        VerifySection(current, baseline, draft);
        var inputs = new List<string>();
        if (current[2].CanWrite && draft[2] != current[2].Value)
            inputs.Add("usesElectronicInvoice: " + InputBoolean(draft[2]));
        if (current[3].CanWrite && draft[3] != current[3].Value)
        {
            var format = InvoiceFormats.SingleOrDefault(item => item.Value == draft[3]).Key;
            if (format is null) throw new PartyMasterDataValidationException("Ungültiges Rechnungsformat.");
            inputs.Add("electronicInvoiceShipmentType: " + format);
        }
        if (current[4].CanWrite && draft[4] != current[4].Value)
            inputs.Add("electronicInvoiceAddAttachmentsToMail: " + InputBoolean(draft[4]));
        if (current[5].CanWrite && draft[5] != current[5].Value)
        {
            if (draft[5].Length != 0 && (draft[5].Length != 2 || !draft[5].All(char.IsAsciiLetterUpper)))
                throw new PartyMasterDataValidationException("Bitte einen zweistelligen Ländercode in Großbuchstaben eingeben.");
            inputs.Add("electronicInvoiceCountryCode: " + JsonSerializer.Serialize(draft[5]));
        }
        if (current[6].CanWrite && draft[6] != current[6].Value)
            inputs.Add("electronicInvoiceRoutingId: " + JsonSerializer.Serialize(draft[6]));
        if (inputs.Count == 0) return current;
        await WriteRecordSectionAsync(owner, "updateCustomerElectronicInvoice", string.Join(", ", inputs), token).ConfigureAwait(false);
        return ConfirmSection(await ReadInvoiceSectionAsync(owner, token).ConfigureAwait(false), current, draft);
    }

    private static string OptionalText(JsonElement value, string name) =>
        value.TryGetProperty(name, out var field) ? field.GetString() ?? "" : "";
    private static string FlagText(bool enabled, bool writable) => writable ? enabled ? "true" : "false" : enabled ? "Ja" : "Nein";
    private static bool InvoiceFlag(JsonElement value) => value.ValueKind == JsonValueKind.True
        || value.ValueKind == JsonValueKind.Number && value.GetInt32() != 0;
    private static string InputBoolean(string value) => value is "true" or "false"
        ? value : throw new PartyMasterDataValidationException("Ungültige Ja-/Nein-Angabe.");
}
