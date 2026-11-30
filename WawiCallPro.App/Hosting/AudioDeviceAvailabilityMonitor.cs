using System.Collections.Immutable;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.App.Hosting;

internal sealed class AudioDeviceAvailabilityMonitor(
    IAudioDeviceCatalog catalog, ConfigurationStore settings, ILogger<AudioDeviceAvailabilityMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var refresh = Channel.CreateBounded<bool>(1);
        using var subscription = (catalog as IAudioDeviceChanges)?.Subscribe(() => refresh.Writer.TryWrite(true));
        if (subscription is null) return;
        refresh.Writer.TryWrite(true);
        var previous = Availability.Preferred;
        await foreach (var _ in refresh.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var devices = await catalog.ReadAsync(stoppingToken).ConfigureAwait(false);
                var saved = (await settings.LoadAsync(stoppingToken).ConfigureAwait(false)).Options.Devices;
                var current = Evaluate(devices.Capture, saved.CaptureDeviceId, saved.CaptureDeviceName, saved.CaptureDeviceHistory)
                    | Evaluate(devices.Playback, saved.PlaybackDeviceId, saved.PlaybackDeviceName, saved.PlaybackDeviceHistory)
                    | Evaluate(devices.Playback, saved.RingDeviceId, saved.RingDeviceName, saved.RingDeviceHistory);
                var added = current & ~previous;
                if (added.HasFlag(Availability.Fallback)) OperationEvents.Write(log, OperationEvent.AudioDeviceFallbackActive);
                if (added.HasFlag(Availability.Missing)) OperationEvents.Write(log, OperationEvent.AudioDeviceUnavailable);
                if (current == Availability.Preferred && previous != current)
                    OperationEvents.Write(log, OperationEvent.AudioDevicePreferredAvailable);
                previous = current;
            }
            catch (Exception error) when (error is ConfigurationException or AudioDeviceCatalogException) { }
        }
    }

    private static Availability Evaluate(ImmutableArray<AudioDeviceInfo> available, string? id, string? name,
        ImmutableArray<AudioDeviceInfo> history)
    {
        if (id is null || AudioDevicePreference.Find(available, id, name) is not null) return Availability.Preferred;
        return AudioDevicePreference.FindAvailable(available, id, name, history) is null ? Availability.Missing : Availability.Fallback;
    }

    [Flags]
    private enum Availability { Preferred = 0, Fallback = 1, Missing = 2 }
}
