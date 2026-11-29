using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WawiCallPro.App.Hosting;
using WawiCallPro.Audio;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Diagnostics;
using WawiCallPro.Utilities.Security;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task AzureEndpointAndCancellationWarningsOmitPrivateDiagnostics() => RunStaAsync(async () =>
    {
        const string variable = "WAWICALLPRO_AZURE_SPEECH_ENDPOINT";
        const string sentinel = "synthetic-private-source";
        var previous = Environment.GetEnvironmentVariable(variable);
        var profile = Directory.CreateTempSubdirectory();
        try
        {
            Environment.SetEnvironmentVariable(variable, $"https://{sentinel}@invalid.example");
            using var context = new WindowsFormsSynchronizationContext();
            using var exceptions = new AppExceptionBoundary(new MaintenanceCrashReporter());
            var mode = new StartupExecutionMode(SuppressNetwork: false)
                { IsolatedProfile = true, DocumentationProfileDirectory = profile.FullName };
            var host = AppCompositionRoot.Build(context, exceptions, mode, new MaintenanceInstanceGuard());
            await using var lifetime = (IAsyncDisposable)host;
            var resolve = host.Services.GetRequiredService<Func<AnnouncementSpeechProvider, CancellationToken, Task<IAnnouncementSpeech?>>>();
            Assert.IsNull(await resolve(AnnouncementSpeechProvider.AzureSpeech, default));
            var observed = false;
            await AzureAnnouncementSpeech.FinishCancelledSynthesisAsync(() => Task.FromException(new InvalidOperationException(sentinel)),
                () => { observed = true; return Task.FromException(new IOException(sentinel)); },
                host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("AzureSpeechTest"));
            Assert.IsTrue(observed);
            var messages = host.Services.GetRequiredService<ILogWindowService>().Drain().Select(row => row.Message).ToArray();
            Assert.AreEqual(1, messages.Count(message => message.Contains("Endpunkt für Azure Speech", StringComparison.Ordinal)));
            Assert.AreEqual(1, messages.Count(message => message.Contains("abgebrochene Synthese", StringComparison.Ordinal)));
            Assert.IsFalse(messages.Any(message => message.Contains(sentinel, StringComparison.Ordinal)));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
            profile.Delete(recursive: true);
        }
    });

    [TestMethod]
    public Task DesktopCloudSpeechResolverEnforcesSavedMonthlyBudgets() => RunStaAsync(async () =>
    {
        var profile = Directory.CreateTempSubdirectory();
        try
        {
            using var context = new WindowsFormsSynchronizationContext();
            using var exceptions = new AppExceptionBoundary(new MaintenanceCrashReporter());
            var mode = new StartupExecutionMode(SuppressNetwork: false)
                { IsolatedProfile = true, DocumentationProfileDirectory = profile.FullName };
            var azure = new QuotaTestSpeech("de-DE-KatjaNeural");
            var google = new QuotaTestSpeech("de-DE-Neural2-G");
            var host = AppCompositionRoot.Build(context, exceptions, mode, new MaintenanceInstanceGuard(),
                null, null, services =>
                {
                    services.AddKeyedSingleton<IAnnouncementSpeech>(CloudAnnouncementSpeechServices.AzureSpeech, azure);
                    services.AddKeyedSingleton<IAnnouncementSpeech>(CloudAnnouncementSpeechServices.GoogleCloud, google);
                });
            await using var hostLifetime = (IAsyncDisposable)host;

            var quota = host.Services.GetRequiredService<AnnouncementCloudQuota>();
            var settings = host.Services.GetRequiredService<ConfigurationStore>();
            var resolve = host.Services.GetRequiredService<Func<AnnouncementSpeechProvider, CancellationToken, Task<IAnnouncementSpeech?>>>();
            var destination = Path.Combine(profile.FullName, "announcement.wav");
            await Assert.ThrowsAsync<OperationCanceledException>(() => resolve(AnnouncementSpeechProvider.AzureSpeech, new CancellationToken(true)));
            Assert.IsNull(await resolve(AnnouncementSpeechProvider.Windows, default));
            foreach (var (provider, adapter) in new[]
                     {
                         (AnnouncementSpeechProvider.AzureSpeech, azure),
                         (AnnouncementSpeechProvider.GoogleCloud, google)
                     })
            {
                var speech = (await resolve(provider, default))!;
                await Assert.ThrowsAsync<AnnouncementSpeechException>(() => speech.WriteWaveAsync("Hallo", null, destination, default));
                Assert.AreEqual(0, adapter.Calls);
            }
            Assert.AreEqual((0, 0, 0), quota.Read());

            await settings.SaveAsync(new ApplicationOptions
            {
                Devices = new AudioDeviceSettings
                {
                    Announcements = new AnnouncementAudioSettings
                    {
                        Cloud = new AnnouncementCloudSettings { AzureMonthlyAllowance = 5, GoogleNeural2MonthlyAllowance = 6 }
                    }
                }
            });

            var azureSpeech = (await resolve(AnnouncementSpeechProvider.AzureSpeech, default))!;
            var googleSpeech = (await resolve(AnnouncementSpeechProvider.GoogleCloud, default))!;
            Assert.AreEqual("de-DE-KatjaNeural", (await azureSpeech.WriteWaveAsync("Hallo", null, destination, default)).Id);
            Assert.AreEqual("de-DE-Neural2-G", (await googleSpeech.WriteWaveAsync("Grüß", null, destination, default)).Id);
            Assert.AreEqual((5, 6, 0), quota.Read());

            await Assert.ThrowsAsync<AnnouncementSpeechException>(() => azureSpeech.WriteWaveAsync("a", null, destination, default));
            await Assert.ThrowsAsync<AnnouncementSpeechException>(() => googleSpeech.WriteWaveAsync("a", null, destination, default));
            Assert.AreEqual(1, azure.Calls);
            Assert.AreEqual(1, google.Calls);
            Assert.AreEqual((5, 6, 0), quota.Read());

            var previous = await settings.LoadAsync();
            var devices = previous.Options.Devices;
            var cloud = devices.Announcements.Cloud with
            {
                AzureRegion = "westeurope",
                AzureKey = new WindowsUserSecretProtector().Protect("synthetic-resource-key", AnnouncementCloudSettings.AzureKeyPurpose)
            };
            await settings.SaveAsync(previous.Options with
            {
                Devices = devices with { Announcements = devices.Announcements with { Cloud = cloud } }
            }, previous);
            var configured = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => resolve(AnnouncementSpeechProvider.AzureSpeech, default)));
            Assert.IsNotNull(configured[0]);
            Assert.AreNotSame(azureSpeech, configured[0]);
            foreach (var adapter in configured) Assert.AreSame(configured[0], adapter);
            Assert.AreSame(configured[0], await resolve(AnnouncementSpeechProvider.AzureSpeech, default));
        }
        finally { profile.Delete(recursive: true); }
    });

    private sealed class QuotaTestSpeech(string voiceId) : IAnnouncementSpeech
    {
        private readonly AnnouncementVoice _voice = new(voiceId, voiceId, "de-DE");

        public int Calls { get; private set; }

        public IReadOnlyList<AnnouncementVoice> GetVoices() => [_voice];

        public Task<AnnouncementVoice> WriteWaveAsync(string text, string? voiceId, string destination, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(_voice);
        }
    }
}
