using System.Globalization;
using System.Text.RegularExpressions;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.Utilities.Configuration;

/// <summary>Formats the title of a conversation document from its selected Lexware record.</summary>
public static partial class CallTabTitlePattern
{
    public const string Default = "Anruf {Kunde} · {Mandant} · {Zeit}";
    public const string ValidationMessage = "Titelmuster mit 1 bis 120 Zeichen und gültigen Platzhaltern eingeben.";

    [GeneratedRegex(@"\{(Kunde|Mandant|Kontakt|Rufnummer|Datum|Zeit|Richtung)\}")]
    private static partial Regex Placeholder();

    public static bool IsValid(string? pattern) =>
        !string.IsNullOrWhiteSpace(pattern) && pattern.Length <= 120 && !pattern.Any(char.IsControl)
        && Placeholder().Replace(pattern, "").IndexOfAny(['{', '}']) < 0;

    public static string Format(string pattern, CallSnapshot call, string? customer = null, string? company = null, string? contact = null)
    {
        var start = call.StartedAtUtc.LocalDateTime;
        var time = start.ToString("HH:mm", CultureInfo.CurrentCulture);
        var number = call.RemoteAddress.Presentation switch
        {
            NumberPresentation.Withheld => "Unterdrückte Nummer",
            NumberPresentation.Available => call.RemoteAddress.OriginalValue ?? call.RemoteAddress.E164 ?? "Unbekannte Nummer",
            _ => "Unbekannte Nummer"
        };
        var fallback = $"Anruf {number} · {time}";
        if (string.IsNullOrWhiteSpace(customer) || string.IsNullOrWhiteSpace(company) || !IsValid(pattern)) return fallback;
        var title = Placeholder().Replace(pattern, match => match.Groups[1].Value switch
        {
            "Kunde" => customer,
            "Mandant" => company,
            "Kontakt" => contact ?? "",
            "Rufnummer" => number,
            "Datum" => start.ToString("dd.MM.yyyy", CultureInfo.CurrentCulture),
            "Zeit" => time,
            "Richtung" => call.Direction == CallDirection.Incoming ? "Eingehend" : "Ausgehend",
            _ => ""
        }).Trim();
        return string.IsNullOrWhiteSpace(title) ? fallback : title;
    }
}
