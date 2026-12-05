using System.Globalization;
using System.Text.Json;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.Plugins.Lexware.Pro;

public sealed partial class ProBusinessDirectory
{
    private static readonly (string Key, string Caption)[] PriceFields =
        [("salesPrice", "Verkaufspreis"), ("scalePrice1", "Staffel 1"), ("scalePrice2", "Staffel 2"), ("scalePrice3", "Staffel 3")];

    internal async Task<PartyRecordField[]> ReadCustomerPricesAsync(PartyKey owner, CancellationToken token)
    {
        if (owner.Kind != PartyKind.Customer) return [];
        var record = await ReadRecordSectionAsync(owner,
            "prices { articleId article { number name } salesPrice scalePrice1 scalePrice2 scalePrice3 }", token).ConfigureAwait(false);
        var catalog = record.GetProperty("prices");
        if (catalog.ValueKind == JsonValueKind.Null) return [];
        var prices = catalog.EnumerateArray().OrderBy(price => price.GetProperty("articleId").GetInt32()).ToArray();
        if (prices.Any(price => price.GetProperty("articleId").GetInt32() <= 0)
            || prices.Select(price => price.GetProperty("articleId").GetInt32()).Distinct().Count() != prices.Length)
            throw new ProAdapterException(ProFailure.InvalidResponse);
        return prices.SelectMany(price =>
        {
            var id = price.GetProperty("articleId").GetInt32();
            var article = price.GetProperty("article");
            var number = article.ValueKind == JsonValueKind.Object ? TextValue(article, "number") : "";
            var name = article.ValueKind == JsonValueKind.Object ? TextValue(article, "name") : "";
            var caption = string.IsNullOrWhiteSpace(number) ? name : number + " " + name;
            if (string.IsNullOrWhiteSpace(caption)) caption = $"Artikel {id}";
            return PriceFields.Select(field =>
            {
                var amount = price.GetProperty(field.Key);
                var display = amount.ValueKind == JsonValueKind.Null ? "" : amount.GetDecimal().ToString("G29", CultureInfo.CurrentCulture);
                return new PartyRecordField($"{caption} · {field.Caption}", display) { SourceId = id };
            });
        }).ToArray();
    }

    internal async Task<PartyRecordField[]> SaveCustomerPricesAsync(PartyKey owner, PartyRecordField[] baseline,
        string[] draft, CancellationToken token)
    {
        var current = await ReadCustomerPricesAsync(owner, token).ConfigureAwait(false);
        VerifySection(current, baseline, draft);
        var amounts = draft.Select(ParsePrice).ToArray();
        if (current.Select(field => ParsePrice(field.Value)).SequenceEqual(amounts)) return current;

        // The API sets a customer price list. Retain every existing article and all four amounts.
        var inputs = current.Select((field, index) => (field, Amount: amounts[index])).Chunk(PriceFields.Length)
            .Select(group => "{ articleId: " + group[0].field.SourceId!.Value.ToString(CultureInfo.InvariantCulture) + ", "
                + string.Join(", ", group.Select((price, index) => PriceFields[index].Key + ": "
                    + (price.Amount?.ToString(CultureInfo.InvariantCulture) ?? "null"))) + " }");
        await WriteRecordSectionAsync(owner, "updateCustomerPrices", $"prices: [{string.Join(", ", inputs)}]", token).ConfigureAwait(false);
        var saved = await ReadCustomerPricesAsync(owner, token).ConfigureAwait(false);
        if (!saved.Select(field => field.SourceId).SequenceEqual(current.Select(field => field.SourceId))
            || !saved.Select(field => ParsePrice(field.Value)).SequenceEqual(amounts))
            throw new ProAdapterException(ProFailure.InvalidResponse);
        return saved;
    }

    private static decimal? ParsePrice(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (decimal.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.CurrentCulture, out var amount) && amount >= 0)
            return amount;
        throw new PartyMasterDataValidationException("Bitte einen gültigen Preis ohne Währungszeichen eingeben.");
    }
}
