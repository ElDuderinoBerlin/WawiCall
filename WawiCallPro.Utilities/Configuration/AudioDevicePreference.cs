using System.Collections.Immutable;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.Utilities.Configuration;

/// <summary>Availability-independent preference matching shared by the settings and native audio paths.</summary>
public static class AudioDevicePreference
{
    internal const int MaximumHistory = 8;

    public static AudioDeviceInfo? Find(IEnumerable<AudioDeviceInfo> devices, string? preferredId, string? rememberedName)
    {
        if (preferredId is null) return null;
        AudioDeviceInfo? named = null;
        var ambiguous = false;
        foreach (var device in devices)
        {
            if (string.Equals(device.Id, preferredId, StringComparison.OrdinalIgnoreCase)) return device;
            if (rememberedName is null || !string.Equals(device.DisplayName, rememberedName, StringComparison.OrdinalIgnoreCase)) continue;
            ambiguous |= named is not null;
            named = device;
        }
        return ambiguous ? null : named;
    }

    public static AudioDeviceInfo? FindAvailable(IReadOnlyCollection<AudioDeviceInfo> devices, string? preferredId,
        string? rememberedName, ImmutableArray<AudioDeviceInfo> history)
    {
        if (preferredId is null) return null;
        if (Find(devices, preferredId, rememberedName) is { } preferred) return preferred;
        foreach (var previous in history)
        {
            if (Find(devices, previous.Id, previous.DisplayName) is { } available) return available;
        }
        return null;
    }

    internal static AudioDeviceSettings RememberPrevious(AudioDeviceSettings current, AudioDeviceSettings previous) => current with
    {
        CaptureDeviceHistory = RememberPrevious(previous.CaptureDeviceHistory, previous.CaptureDeviceId, previous.CaptureDeviceName, current.CaptureDeviceId),
        PlaybackDeviceHistory = RememberPrevious(previous.PlaybackDeviceHistory, previous.PlaybackDeviceId, previous.PlaybackDeviceName, current.PlaybackDeviceId),
        RingDeviceHistory = RememberPrevious(previous.RingDeviceHistory, previous.RingDeviceId, previous.RingDeviceName, current.RingDeviceId)
    };

    private static ImmutableArray<AudioDeviceInfo> RememberPrevious(ImmutableArray<AudioDeviceInfo> history,
        string? previousId, string? previousName, string? currentId)
    {
        if (previousId is null || string.Equals(previousId, currentId, StringComparison.OrdinalIgnoreCase)) return history;
        return history.Where(device => !string.Equals(device.Id, previousId, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(device.Id, currentId, StringComparison.OrdinalIgnoreCase))
            .Prepend(new AudioDeviceInfo(previousId, previousName ?? previousId))
            .Take(MaximumHistory).ToImmutableArray();
    }
}

/// <summary>Enriches explicitly selected endpoint IDs with their last known Windows display names.</summary>
public interface IAudioDeviceNames
{
    AudioDeviceSettings Remember(AudioDeviceSettings devices);
}
