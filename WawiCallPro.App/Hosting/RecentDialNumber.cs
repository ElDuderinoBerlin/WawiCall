using WawiCallPro.Core.PhoneNumbers;

namespace WawiCallPro.App.Hosting;

internal sealed record RecentDialNumber(string Number, string Key, string SearchText)
{
    private static readonly LibPhoneNumberParser Parser = new();

    internal static RecentDialNumber? Create(string number, string region)
    {
        var compact = Compact(number);
        if (compact.Length is 0 or > 32 || !compact.Any(char.IsAsciiDigit)
            || compact.Skip(1).Contains('+') || number.Any(character =>
                !char.IsAsciiDigit(character) && !char.IsWhiteSpace(character) && !"+*#().-/".Contains(character)))
            return null;
        if (compact.Contains('*') || compact.Contains('#')) return new(number, compact, compact);
        if (compact.StartsWith("00", StringComparison.Ordinal)) compact = "+" + compact[2..];
        var parsed = Parser.Parse(compact, region);
        if (parsed.E164 is not { } international) return new(number, compact, compact);
        // Keep the dialed version for redial and provide lookup aliases for both international prefixes.
        var national = parsed.RegionCode == "DE" ? "0" + parsed.NationalNumber : parsed.NationalNumber;
        return new(number, international, $"{compact}|{international}|00{international[1..]}|{national}");
    }

    internal static string Compact(string number) =>
        string.Concat(number.Where(character => char.IsAsciiDigit(character) || character is '+' or '*' or '#'));
}
