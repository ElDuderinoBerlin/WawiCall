using System.Text.Json.Serialization;

namespace WawiCallPro.Interfaces.Plugins;

/// <summary>Current committed connection configuration supplied by the host. Reading never contacts an ERP system.</summary>
public interface IPluginConnectionConfiguration
{
    const int DefaultOrderHistoryMonths = 12;
    const int MaxOrderHistoryMonths = 120;

    long Revision => 0;
    int OrderHistoryMonths => DefaultOrderHistoryMonths;
    bool OrdersNewestFirst => true;
    PartyBusinessCachePolicy BusinessCache => PartyBusinessCachePolicy.Disabled;
    ProConnectionConfiguration? ReadPro();
    string? ReadFinOfficeInstallationId();
}

/// <summary>One committed lifetime for business data retained in memory by the plugin.</summary>
public sealed record PartyBusinessCachePolicy(int Minutes)
{
    public static PartyBusinessCachePolicy Disabled { get; } = new(0);
    public const int SuggestedMinutes = 15;
    /// <summary>Changes when caching is switched off, including when it is re-enabled before the next request.</summary>
    public long ResetVersion { get; init; }
}

/// <summary>Transient API inputs; plaintext is only supplied at the plugin composition boundary.</summary>
public sealed class ProConnectionConfiguration
{
    public Uri? ApiUrl { get; init; }
    public string? InstallationId { get; init; }
    [JsonIgnore] public string? Username { get; init; }
    [JsonIgnore] public string? Password { get; init; }
    [JsonIgnore] public string? ClientKey { get; init; }
    public int TimeoutSeconds { get; init; } = 30;
    public int TokenTimeoutSeconds { get; init; } = 10;
    public override string ToString() => nameof(ProConnectionConfiguration);
}
