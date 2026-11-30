using CSCore.CoreAudioAPI;
using Microsoft.Extensions.Logging;
using WawiCallPro.App.Hosting;
using WawiCallPro.Audio;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Diagnostics;
using WawiCallPro.Utilities.Persistence;
using WawiCallPro.Utilities.Security;

namespace WawiCallPro.App.Tests;

[TestClass]
public sealed class AudioDeviceCatalogTests
{
    [TestMethod]
    public async Task AudioDeviceCatalogSuppressesHardwareInAuditsAndHonorsCancellation()
    {
        var catalog = new WindowsAudioDeviceCatalog(new StartupExecutionMode(true));
        var result = await catalog.ReadAsync();
        Assert.IsTrue(result.Suppressed); Assert.IsTrue(result.Capture.IsEmpty); Assert.IsTrue(result.Playback.IsEmpty);
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => catalog.ReadAsync(cancellation.Token));
    }

    [TestMethod]
    public async Task AudioDeviceCatalogReadsOnlyNativeEndpointMetadataWithoutOpeningStreams()
    {
        var catalog = new WindowsAudioDeviceCatalog(new StartupExecutionMode(false));
        var result = await catalog.ReadAsync(); Assert.IsFalse(result.Suppressed);
        foreach (var devices in new[] { result.Capture, result.Playback })
        {
            Assert.IsFalse(devices.IsDefault);
            Assert.AreEqual(devices.Length, devices.Select(device => device.Id).Distinct(StringComparer.Ordinal).Count());
            Assert.IsTrue(devices.All(device => !string.IsNullOrWhiteSpace(device.Id) && !string.IsNullOrWhiteSpace(device.DisplayName)));
        }
    }
    [TestMethod]
    public async Task WindowsAudioDeviceNamesResolveAReappearingEndpointWithAChangedId()
    {
        var catalog = await new WindowsAudioDeviceCatalog(new StartupExecutionMode(false)).ReadAsync();
        var output = catalog.Playback.FirstOrDefault(entry => catalog.Playback.Count(other =>
            string.Equals(entry.DisplayName, other.DisplayName, StringComparison.OrdinalIgnoreCase)) == 1);
        if (output is null) Assert.Inconclusive("Requires a uniquely named Windows playback endpoint.");

        var saved = new WindowsAudioDeviceNames().Remember(new() { PlaybackDeviceId = output.Id, RingDeviceId = output.Id });
        Assert.AreEqual(output.DisplayName, saved.PlaybackDeviceName);
        Assert.AreEqual(output.DisplayName, saved.RingDeviceName);
        Assert.AreEqual(output.Id, WindowsAudioDeviceNames.ResolveId("previous-endpoint", output.DisplayName, DataFlow.Render));
        Assert.AreEqual(output.Id, WindowsAudioDeviceNames.ResolveId("missing-device", null, DataFlow.Render, [output]));
        Assert.IsNull(WindowsAudioDeviceNames.ResolveId(null, null, DataFlow.Render, [output]));
        Assert.IsNull(WindowsAudioDeviceNames.ResolveId(null, output.DisplayName, DataFlow.Render));
        var profile = Directory.CreateTempSubdirectory("Wcp-AudioDeviceNames-");
        try
        {
            var location = new ConfigurationLocation(profile.FullName);
            var validator = new ApplicationOptionsValidator(new WindowsUserSecretProtector());
            var legacy = new ConfigurationStore(location, validator);
            await legacy.SaveAsync(new ApplicationOptions
            {
                User = new UserSettings { StartMinimized = true },
                Devices = new AudioDeviceSettings { PlaybackDeviceId = output.Id }
            });
            var store = new ConfigurationStore(location, validator, new PhoneSearchChanges(), new WindowsAudioDeviceNames());
            var runtime = new ApplicationConfigurationService(store);
            await runtime.StartAsync(default);
            Assert.AreEqual(output.DisplayName, runtime.ConversationDevices.PlaybackName);
            var loaded = await legacy.LoadAsync();
            Assert.AreEqual(output.DisplayName, loaded.Options.Devices.PlaybackDeviceName);
            Assert.AreEqual(output.Id, loaded.Options.Devices.PlaybackDeviceId);
            Assert.IsTrue(loaded.Options.User.StartMinimized);
            await runtime.StopAsync(default);
        }
        finally { profile.Delete(true); }
    }

    [TestMethod]
    public async Task PreviouslySelectedAudioDevicesAreStoredByRoleAndMostRecentFirst()
    {
        var profile = Directory.CreateTempSubdirectory("Wcp-AudioDeviceHistory-");
        try
        {
            var store = new ConfigurationStore(new ConfigurationLocation(profile.FullName), new(new WindowsUserSecretProtector()));
            await store.SaveAsync(new ApplicationOptions { Devices = new() { CaptureDeviceId = "mic-a", PlaybackDeviceId = "out-a", RingDeviceId = "ring-a" } });
            var first = await store.LoadAsync();
            await store.SaveAsync(first.Options with { Devices = new() { CaptureDeviceId = "mic-b", PlaybackDeviceId = "out-b", RingDeviceId = "ring-b" } }, first);
            var second = await store.LoadAsync();
            await store.SaveAsync(second.Options with { Devices = new() { CaptureDeviceId = "mic-c", PlaybackDeviceId = "out-c", RingDeviceId = "ring-c" } }, second);
            var saved = (await store.LoadAsync()).Options.Devices;

            var outputs = new AudioDeviceInfo[] { new("out-a", "Output A"), new("out-b", "Output B"), new("ring-a", "Ring A") };
            CollectionAssert.AreEqual(new[] { "mic-b", "mic-a" }, saved.CaptureDeviceHistory.Select(device => device.Id).ToArray());
            CollectionAssert.AreEqual(new[] { "out-b", "out-a" }, saved.PlaybackDeviceHistory.Select(device => device.Id).ToArray());
            CollectionAssert.AreEqual(new[] { "ring-b", "ring-a" }, saved.RingDeviceHistory.Select(device => device.Id).ToArray());
            Assert.AreEqual("out-b", AudioDevicePreference.FindAvailable(outputs, saved.PlaybackDeviceId, null, saved.PlaybackDeviceHistory)?.Id);
            Assert.AreEqual("ring-a", AudioDevicePreference.FindAvailable(outputs, saved.RingDeviceId, null, saved.RingDeviceHistory)?.Id);
        }
        finally { profile.Delete(true); }
    }

    [TestMethod]
    public async Task GlobalMonitorReportsFallbackAndReturnWithoutAnOpenSettingsWindow()
    {
        var profile = Directory.CreateTempSubdirectory("Wcp-AudioDeviceAvailability-");
        try
        {
            var store = new ConfigurationStore(new ConfigurationLocation(profile.FullName), new(new WindowsUserSecretProtector()));
            var fallback = new AudioDeviceInfo("out-old", "Frühere Ausgabe");
            var preferred = new AudioDeviceInfo("out-current", "Bevorzugte Ausgabe");
            await store.SaveAsync(new ApplicationOptions
            {
                Devices = new() { PlaybackDeviceId = preferred.Id, PlaybackDeviceHistory = [fallback] }
            });
            var catalog = new ObservableCatalog(new([], [fallback]));
            var logWindow = new LogWindowService();
            using var provider = new UiLogProvider(logWindow);
            using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(provider));
            using var service = new AudioDeviceAvailabilityMonitor(catalog, store,
                loggerFactory.CreateLogger<AudioDeviceAvailabilityMonitor>());
            await service.StartAsync(CancellationToken.None);
            try
            {
                await WaitForMessageAsync("Ersatzgerät");
                catalog.Change(new([], [fallback, preferred]));
                await WaitForMessageAsync("wieder verfügbar");
            }
            finally { await service.StopAsync(CancellationToken.None); }

            async Task WaitForMessageAsync(string expected)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (!logWindow.Drain().Any(entry => entry.Message.Contains(expected, StringComparison.Ordinal)))
                    await Task.Delay(20, timeout.Token);
            }
        }
        finally { profile.Delete(true); }
    }

    private sealed class ObservableCatalog(AudioDeviceCatalog initial) : IAudioDeviceCatalog, IAudioDeviceChanges, IDisposable
    {
        private AudioDeviceCatalog _current = initial;
        private Action? _changed;

        public Task<AudioDeviceCatalog> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(Volatile.Read(ref _current));

        public IDisposable Subscribe(Action onChanged)
        {
            _changed = onChanged;
            return this;
        }

        internal void Change(AudioDeviceCatalog devices)
        {
            Volatile.Write(ref _current, devices);
            _changed?.Invoke();
        }

        public void Dispose() => _changed = null;
    }

    [TestMethod]
    public void RememberedNameDoesNotOverrideAnExistingEndpointId()
    {
        var existing = new AudioDeviceInfo("old", "Umbenannter Kopfhörer");
        var sameName = new AudioDeviceInfo("new", "Alter Name");
        Assert.AreEqual(existing, AudioDevicePreference.Find([sameName, existing], "OLD", "Alter Name"));
    }
}
