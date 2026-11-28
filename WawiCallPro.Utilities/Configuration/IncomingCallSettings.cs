using System.Collections.Immutable;
using System.IO.Enumeration;

namespace WawiCallPro.Utilities.Configuration;

/// <summary>Workstation rules for matching normalized incoming caller IDs.</summary>
public sealed record IncomingCallSettings
{
    public const int SecondsPerRing = 3;
    public const int MaximumRings = 20;
    public const int MaximumPatterns = 32;
    public int RingsBeforeAnswer { get; init; }
    public string DefaultRegion { get; init; } = "DE";
    public ImmutableArray<string> CallerPatterns { get; init; } = [];

    public static bool IsValidPattern(string? pattern) =>
        pattern is { Length: >= 2 and <= 17 } && pattern[0] == '+' && pattern[1] is >= '1' and <= '9'
        && pattern.Skip(2).All(character => char.IsAsciiDigit(character) || character is '?' or '*');

    public bool MatchesCaller(string e164) =>
        RingsBeforeAnswer > 0 && !CallerPatterns.IsDefaultOrEmpty &&
        CallerPatterns.Any(pattern => IsValidPattern(pattern) && FileSystemName.MatchesSimpleExpression(pattern, e164));
}
