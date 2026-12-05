using System.Globalization;
using System.Text.Json;
using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.Plugins.Lexware.Pro;

public sealed partial class ProBusinessDirectory
{
    private static readonly IReadOnlyDictionary<string, string> PaymentMethods = new Dictionary<string, string>
    {
        ["CASH"] = "Bar", ["BANK_TRANSFER"] = "Überweisung", ["DIRECT_DEBIT"] = "Lastschrift",
        ["ONLINE"] = "Online", ["CHECK"] = "Scheck", ["MEDIUM"] = "Datenträger"
    };

    internal async Task<PartyRecordField[]> ReadPaymentTermsSectionAsync(PartyKey owner, CancellationToken token)
    {
        var supplier = owner.Kind == PartyKind.Supplier;
        var record = await ReadRecordSectionAsync(owner, "paymentTermName discountPercent"
            + (supplier ? " paymentMethod bankingDirectDebitAuthorization" : ""), token).ConfigureAwait(false);
        var termName = TextValue(record, "paymentTermName");
        var catalog = await ReadPaymentCatalogAsync(owner, token).ConfigureAwait(false);
        var named = catalog.Where(term => term.Id > 0 && !string.IsNullOrWhiteSpace(term.Name))
            .GroupBy(term => term.Name, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        var term = named.GetValueOrDefault(termName);
        var supported = supplier ? [] : await ReadCustomerUpdateFieldsAsync(owner, token).ConfigureAwait(false);
        var canSelect = supported.Contains("paymentTermId") && named.Count > 0 && (termName.Length == 0 || term is not null);
        var discount = record.GetProperty("discountPercent");
        var fields = new List<PartyRecordField>
        {
            new("Zahlungskondition", termName, canSelect,
                Choices: named.Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToArray())
            {
                SourceId = term?.Id,
                ChoiceIds = named.ToDictionary(item => item.Key, item => item.Value.Id, StringComparer.Ordinal)
            },
            new("Rabatt (%)", discount.ValueKind == JsonValueKind.Null ? "" : FormatAmount(discount.GetDecimal()), supported.Contains("discountPercent")),
            new("Zahlungsziel (Tage)", term?.DaysOfGrace.ToString(CultureInfo.CurrentCulture) ?? "–", false),
            new("Skonto (%)", term is null ? "–" : FormatAmount(term.SkontoPercent), false),
            new("Skontofrist (Tage)", term?.SkontoDays.ToString(CultureInfo.CurrentCulture) ?? "–", false)
        };
        if (supplier)
        {
            var method = TextValue(record, "paymentMethod");
            fields.Add(new("Zahlungsart", PaymentMethods.GetValueOrDefault(method, method),
                method.Length == 0 || PaymentMethods.ContainsKey(method), Choices: PaymentMethods.Values.ToArray()));
            fields.Add(new("Lastschrift erlaubt", FlagText(InvoiceFlag(record.GetProperty("bankingDirectDebitAuthorization")), true),
                Boolean: true));
        }
        return fields.ToArray();
    }

    internal async Task<PartyRecordField[]> SavePaymentTermsSectionAsync(PartyKey owner, PartyRecordField[] baseline,
        string[] draft, CancellationToken token)
    {
        var current = await ReadPaymentTermsSectionAsync(owner, token).ConfigureAwait(false);
        VerifySection(current, baseline, draft);
        var inputs = new List<string>();
        if (owner.Kind == PartyKind.Customer)
        {
            if (current[0].CanWrite && draft[0] != current[0].Value)
            {
                if (baseline[0].ChoiceIds?.TryGetValue(draft[0], out var originalId) != true
                    || current[0].ChoiceIds?.TryGetValue(draft[0], out var termId) != true)
                    throw new PartyMasterDataValidationException("Bitte eine gültige Zahlungskondition auswählen.");
                if (termId != originalId) throw new PartyMasterDataConflictException();
                inputs.Add($"paymentTermId: {termId.ToString(CultureInfo.InvariantCulture)}");
            }
            if (current[1].CanWrite && draft[1] != current[1].Value)
            {
                if (!decimal.TryParse(draft[1], NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var discount)
                    || discount is < 0 or > 100)
                    throw new PartyMasterDataValidationException("Bitte einen Rabatt zwischen 0 und 100 Prozent eingeben.");
                inputs.Add("discountPercent: " + discount.ToString(CultureInfo.InvariantCulture));
                draft[1] = FormatAmount(discount);
            }
        }
        else
        {
            if (current[5].CanWrite && draft[5] != current[5].Value)
            {
                var method = PaymentMethods.SingleOrDefault(item => item.Value == draft[5]).Key;
                if (method is null) throw new PartyMasterDataValidationException("Bitte eine gültige Zahlungsart auswählen.");
                inputs.Add("paymentMethod: " + method);
            }
            if (draft[6] != current[6].Value)
                inputs.Add("bankingDirectDebitAuthorization: " + InputBoolean(draft[6]));
        }
        if (inputs.Count == 0) return current;
        await WriteRecordSectionAsync(owner, "update" + EntityTitle(RecordEntity(owner)), string.Join(", ", inputs), token,
            identityField: "id").ConfigureAwait(false);
        return ConfirmSection(await ReadPaymentTermsSectionAsync(owner, token).ConfigureAwait(false), current, draft);
    }

    private async Task<List<PaymentTerm>> ReadPaymentCatalogAsync(PartyKey owner, CancellationToken token)
    {
        try { return await session.ReadCompanyAsync(owner.Company, (client, apiToken, ct) => client.GetPaymentTermsAsync(apiToken, ct), token).ConfigureAwait(false); }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.PermissionDenied or ProFailure.ApiUnavailable) { return []; }
    }

    private async Task<string[]> ReadCustomerUpdateFieldsAsync(PartyKey owner, CancellationToken token)
    {
        const string query = """query { input: __type(name: "UpdateCustomerInputDataInput") { inputFields { name } } }""";
        try
        {
            var result = await session.ReadCompanyAsync(owner.Company, (client, apiToken, ct) =>
                client.CallApiWithTokenAsync<GqlResponse<JsonElement>>(apiToken, query, ct), token).ConfigureAwait(false);
            return result.IsSuccess && result.Data.ValueKind == JsonValueKind.Object
                && result.Data.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Object
                && input.TryGetProperty("inputFields", out var fields) && fields.ValueKind == JsonValueKind.Array
                ? fields.EnumerateArray().Select(field => TextValue(field, "name")).ToArray() : [];
        }
        catch (ProAdapterException error) when (error.Failure is ProFailure.InvalidResponse or ProFailure.PermissionDenied or ProFailure.ApiUnavailable) { return []; }
    }

    private static string FormatAmount(decimal value) => value.ToString("G29", CultureInfo.CurrentCulture);
}
