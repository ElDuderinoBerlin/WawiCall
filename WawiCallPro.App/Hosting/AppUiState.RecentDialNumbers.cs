using System.IO;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Security;

namespace WawiCallPro.App.Hosting;

public sealed partial class AppUiState
{
    private const string RecentNumbersPurpose = "dial-history";
    private const string RecentNumbersValue = "RecentDialNumbers";
    private sealed record StoredDialNumber(string Number, string Region);

    internal RecentDialNumber[] ReadRecentDialNumbers(ISecretProtector secrets, int limit) =>
        ReadStoredDialNumbers(secrets, limit).Select(static item => RecentDialNumber.Create(item.Number, item.Region))
            .OfType<RecentDialNumber>().ToArray();

    private StoredDialNumber[] ReadStoredDialNumbers(ISecretProtector secrets, int limit)
    {
        if (!Enabled || limit <= 0) return [];
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            if (key?.GetValue(RecentNumbersValue) is not string json
                || JsonSerializer.Deserialize<ProtectedSecret>(json) is not { } encrypted) return [];
            using var plaintext = secrets.Unprotect(encrypted, RecentNumbersPurpose);
            return (JsonSerializer.Deserialize<StoredDialNumber[]>(plaintext.Reveal()) ?? [])
                .Take(Math.Min(limit, UserSettings.MaxRecentDialNumberCount)).ToArray();
        }
        catch (Exception error) when (error is SecurityException or IOException or UnauthorizedAccessException
            or JsonException or SecretProtectionException) { return []; }
    }

    internal void RememberDialNumber(ISecretProtector secrets, int limit, string number, string region)
    {
        if (!Enabled || limit <= 0 || RecentDialNumber.Create(number, region) is not { } entry) return;
        var stored = new StoredDialNumber(RecentDialNumber.Compact(number), region);
        var previous = ReadStoredDialNumbers(secrets, limit);
        WriteRecentDialNumbers(secrets, previous.Where(item => RecentDialNumber.Create(item.Number, item.Region)?.Key != entry.Key)
            .Prepend(stored).Take(limit).ToArray());
    }

    internal void TrimRecentDialNumbers(ISecretProtector secrets, int limit)
    {
        if (Enabled) WriteRecentDialNumbers(secrets, ReadStoredDialNumbers(secrets, limit));
    }

    private void WriteRecentDialNumbers(ISecretProtector secrets, StoredDialNumber[] entries)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (entries.Length == 0) key.DeleteValue(RecentNumbersValue, throwOnMissingValue: false);
            else
            {
                var encrypted = secrets.Protect(JsonSerializer.Serialize(entries), RecentNumbersPurpose);
                key.SetValue(RecentNumbersValue, JsonSerializer.Serialize(encrypted));
            }
        }
        catch (Exception error) when (error is SecurityException or IOException or UnauthorizedAccessException
            or SecretProtectionException) { }
    }
}
