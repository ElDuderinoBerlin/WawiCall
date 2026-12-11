using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace WawiCallPro.Utilities.Configuration;

/// <summary>Allowlisted portable preferences. Credentials, connections and local identities have no JSON fields.</summary>
internal static class PortableSettingsFormat
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 8,
        Converters =
        {
            new JsonStringEnumConverter<LogLevel>(allowIntegerValues: false),
            new JsonStringEnumConverter<IncomingWindowAttention>(allowIntegerValues: false)
        }
    };

    internal static byte[] Encode(ApplicationOptions options) => JsonSerializer.SerializeToUtf8Bytes(new Document(2, "WawiCallPro",
        new(options.User.LogLevel, options.User.LogDirectory, options.User.ShowCallNotifications, options.User.StartMinimized,
            options.User.ShowWindowHotkey, options.User.DialHotkey)
            {
                LoggingEnabled = options.User.LoggingEnabled,
                ShowToolTips = options.User.ShowToolTips,
                CallTabTitle = options.User.CallTabTitle,
                OrderHistoryMonths = options.User.OrderHistoryMonths,
                OrdersNewestFirst = options.User.OrdersNewestFirst,
                PartyBusinessCacheMinutes = options.User.PartyBusinessCacheMinutes,
                ShowWindowHotkeyMinimizesToTray = options.User.ShowWindowHotkeyMinimizesToTray,
                CallerLookupHotkey = options.User.CallerLookupHotkey,
                HistoryHotkey = options.User.HistoryHotkey,
                MuteMicrophoneHotkey = options.User.MuteMicrophoneHotkey,
                ReuseCallDialog = options.User.ReuseCallDialog,
                RecentDialNumberCount = options.User.RecentDialNumberCount,
                ShowIncomingCallToasts = options.User.ShowIncomingCallToasts,
                CallerWindowAttention = options.User.CallerWindowAttention,
                MainWindowAttention = options.User.MainWindowAttention
            },
        new(options.Devices.PlaybackVolumePercent, options.Devices.RingVolumePercent, options.Devices.MicrophoneMuted)) { MailCache = options.MailCache }, JsonOptions);

    internal static ApplicationOptions Decode(ReadOnlyMemory<byte> bytes, ApplicationOptions local)
    {
        try
        {
            if (bytes.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) bytes = bytes[3..];
            var document = JsonSerializer.Deserialize<Document>(bytes.Span, JsonOptions);
            if (document is null || document.FormatVersion is < 1 or > 2 || document.Application != "WawiCallPro" || document.User is null || document.Audio is null)
                throw new JsonException();
            var user = document.User; var audio = document.Audio;
            return local with
            {
                MailCache = document.MailCache ?? local.MailCache,
                User = local.User with { LoggingEnabled = user.LoggingEnabled, LogLevel = user.LogLevel, LogDirectory = user.LogDirectory,
                    ShowToolTips = user.ShowToolTips ?? local.User.ShowToolTips,
                    CallTabTitle = user.CallTabTitle ?? local.User.CallTabTitle,
                    OrderHistoryMonths = user.OrderHistoryMonths ?? local.User.OrderHistoryMonths,
                    OrdersNewestFirst = user.OrdersNewestFirst ?? local.User.OrdersNewestFirst,
                    PartyBusinessCacheMinutes = user.PartyBusinessCacheMinutes ?? local.User.PartyBusinessCacheMinutes,
                    ShowCallNotifications = user.ShowCallNotifications, StartMinimized = user.StartMinimized,
                    ReuseCallDialog = user.ReuseCallDialog ?? local.User.ReuseCallDialog,
                    RecentDialNumberCount = user.RecentDialNumberCount ?? local.User.RecentDialNumberCount,
                    ShowIncomingCallToasts = user.ShowIncomingCallToasts ?? local.User.ShowIncomingCallToasts,
                    CallerWindowAttention = user.CallerWindowAttention ?? local.User.CallerWindowAttention,
                    MainWindowAttention = user.MainWindowAttention ?? local.User.MainWindowAttention,
                    ShowWindowHotkey = user.ShowWindowHotkey, DialHotkey = user.DialHotkey,
                    ShowWindowHotkeyMinimizesToTray = user.ShowWindowHotkeyMinimizesToTray ?? local.User.ShowWindowHotkeyMinimizesToTray,
                    CallerLookupHotkey = user.CallerLookupHotkey, HistoryHotkey = user.HistoryHotkey,
                    MuteMicrophoneHotkey = user.MuteMicrophoneHotkey },
                Devices = local.Devices with { PlaybackVolumePercent = audio.PlaybackVolumePercent, RingVolumePercent = audio.RingVolumePercent, MicrophoneMuted = audio.MicrophoneMuted }
            };
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
        { throw ConfigurationException.FileError("Dies ist keine gültige WawiCallPro-Einstellungsdatei für Import/Export (Version 1 oder 2)."); }
    }

    private sealed record Document(int FormatVersion, string Application, UserPreferences User, AudioPreferences Audio)
    { public MailCacheSettings? MailCache { get; init; } }
    private sealed record UserPreferences(LogLevel LogLevel, string? LogDirectory, bool ShowCallNotifications,
        bool StartMinimized, string? ShowWindowHotkey, string? DialHotkey)
    {
        public bool LoggingEnabled { get; init; } = true;
        public bool? ShowToolTips { get; init; }
        public string? CallTabTitle { get; init; }
        public int? OrderHistoryMonths { get; init; }
        public bool? OrdersNewestFirst { get; init; }
        public int? PartyBusinessCacheMinutes { get; init; }
        public bool? ShowWindowHotkeyMinimizesToTray { get; init; }
        public string? CallerLookupHotkey { get; init; }
        public string? HistoryHotkey { get; init; }
        public string? MuteMicrophoneHotkey { get; init; }
        public bool? ReuseCallDialog { get; init; }
        public int? RecentDialNumberCount { get; init; }
        public bool? ShowIncomingCallToasts { get; init; }
        public IncomingWindowAttention? CallerWindowAttention { get; init; }
        public IncomingWindowAttention? MainWindowAttention { get; init; }
        [JsonInclude]
        [JsonPropertyName("useDirectXRendering")]
        internal bool LegacyDirectXRendering { init { } }
    }
    private sealed record AudioPreferences(int PlaybackVolumePercent, int RingVolumePercent, bool MicrophoneMuted);
}
