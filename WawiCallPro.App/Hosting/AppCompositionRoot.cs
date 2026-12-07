using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using WawiCallPro.Audio;
using WawiCallPro.Office;
using WawiCallPro.Telephony.Sip;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using WawiCallPro.Core.Threading;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Utilities.Hosting;
using WawiCallPro.Utilities.Plugins;
using WawiCallPro.Utilities.Diagnostics;
using WawiCallPro.Utilities.Persistence;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.App.Hosting;

internal static class AppCompositionRoot
{
    internal static IHost Build(WindowsFormsSynchronizationContext uiContext, AppExceptionBoundary exceptions,
        StartupExecutionMode mode, IAppInstanceGuard instance) => Build(uiContext, exceptions, mode, instance, null);

    internal static IHost Build(WindowsFormsSynchronizationContext uiContext, AppExceptionBoundary exceptions,
        StartupExecutionMode mode, IAppInstanceGuard instance, AppComIdentity? identity, CrashReportQueue? reportQueue = null) =>
        Build(uiContext, exceptions, mode, instance, identity, reportQueue, null);

    internal static IHost Build(WindowsFormsSynchronizationContext uiContext, AppExceptionBoundary exceptions,
        StartupExecutionMode mode, IAppInstanceGuard instance, AppComIdentity? identity, CrashReportQueue? reportQueue,
        Action<IServiceCollection>? configure) =>
        WawiCallHost.CreateBuilder(Assembly.GetExecutingAssembly())
            .ConfigureServices(services =>
            {
                services.AddSingleton(exceptions);
                services.AddSingleton(instance);
                services.AddSingleton(new AppWindowOptions());
                services.AddSingleton(provider =>
                {
                    var workspace = ActivatorUtilities.CreateInstance<AppWorkspace>(provider);
                    workspace.AnnouncementQuota = provider.GetRequiredService<AnnouncementCloudQuota>();
                    workspace.BusinessCacheTrace = provider.GetService<AppBusinessCacheTrace>();
                    return workspace;
                });
                services.AddSingleton(provider =>
                {
                    var directory = provider.GetRequiredService<ApplicationPaths>().RootDirectory;
                    var userRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WawiCallPro");
                    if (string.Equals(directory, Path.Combine(userRoot, "Pro"), StringComparison.OrdinalIgnoreCase)
                        || string.Equals(directory, Path.Combine(userRoot, "FinOffice"), StringComparison.OrdinalIgnoreCase))
                        directory = userRoot;
                    return new AnnouncementCloudQuota(Path.Combine(directory, "announcement-cloud-usage.json"),
                        provider.GetRequiredService<TimeProvider>());
                });
                if (mode.DocumentationProfileDirectory is { } profile)
                    services.Replace(ServiceDescriptor.Singleton(new WawiCallPro.Utilities.Configuration.ConfigurationLocation(profile)));
                services.AddSingleton(_ => new WawiCallPro.Utilities.Configuration.ProductAppSettings(
                    Path.Combine(mode.DocumentationProfileDirectory ?? AppContext.BaseDirectory, "appsettings.json")));
                services.AddSingleton<IClientKeyExitPrompt, ClientKeyExitPrompt>();
                services.AddSingleton<ClientKeyExitProtection>();
                services.AddSingleton<PendingCallNotes>();
                services.AddSingleton(provider => new CallNotesSessionFactory(provider.GetRequiredService<ICallHistoryService>(),
                    provider.GetRequiredService<PendingCallNotes>(), provider.GetRequiredService<ILogWindowService>()));
                services.AddMailConnectors();
                services.AddSingleton<IAutoStartRegistry, AutoStartRegistry>();
                services.AddSingleton(_ => AppStartupCommand.ForCurrentProcess());
                services.AddSingleton<IAppAutoStart, WindowsAppAutoStart>();
                services.AddSingleton<LogWindowService>();
                services.AddSingleton<ILogWindowService>(provider => provider.GetRequiredService<LogWindowService>());
                if (Environment.GetEnvironmentVariable("WAWICALLPRO_BUSINESS_CACHE_DIAGNOSTICS") == "1")
                    services.AddSingleton(provider => new AppBusinessCacheTrace(provider.GetRequiredService<ILogWindowService>()));
                services.AddSingleton<PhoneCacheActivity>();
                services.AddSingleton<WawiCallPro.Utilities.Persistence.IPhoneCacheRefreshObserver>(provider => provider.GetRequiredService<PhoneCacheActivity>());
                services.AddSingleton<SafeFileLoggerProvider>();
                services.Replace(ServiceDescriptor.Singleton<ILoggerProvider, UiLogProvider>());
                services.AddSingleton<IWindowDisplayEnvironment, WindowDisplayEnvironment>();
                services.AddSingleton(provider => new AppUiState(provider.GetRequiredService<ApplicationDescriptor>(), mode,
                    provider.GetRequiredService<IWindowDisplayEnvironment>()));
                services.AddSingleton<WawiCallPro.Plugin.Windows.IPartySearchPresentation, PartySearchPresentation>();
                services.AddSingleton<Interfaces.Plugins.IPartySearchWorkspaceFactory, WawiCallPro.Plugin.Windows.PartySearchWorkspaceFactory>();
                services.AddSingleton<WawiCallPro.Plugin.Windows.IPartySearchWorkspaceAccess, WawiCallPro.Plugin.Windows.PartySearchWorkspaceAccess>();
                services.AddSingleton<IPartyMasterDataAccess, PartyMasterDataAccess>();
                services.AddSingleton<IAppHotkeyBackend, WindowsAppHotkeyBackend>();
                services.AddSingleton<IAppHotkeyFactory, AppHotkeyFactory>();
                services.AddAppStartupServices(mode);
                if (reportQueue is not null) services.AddSingleton(reportQueue);
                services.AddProductPluginRuntime();
                services.AddSingleton(new FunctionPluginLocation(Path.Combine(AppContext.BaseDirectory, "function-plugins")));
                services.AddSingleton<FunctionPluginRuntime>();
                services.AddSingleton<IFunctionPluginRuntime>(provider => provider.GetRequiredService<FunctionPluginRuntime>());
                services.AddHostedService(provider => provider.GetRequiredService<FunctionPluginRuntime>());
                services.AddSingleton<WindowsSipMediaSessionFactory>();
                services.AddSingleton<ISipMediaSessionFactory, LivePersistedSipMediaSessionFactory>();
                services.AddAudioConversion();
                if (!mode.SuppressNetwork) AddCloudAnnouncementSpeech(services);
                if (!mode.SuppressNetwork) services.AddSingleton<IIncomingRingtone>(provider => provider.GetRequiredService<WindowsIncomingRingtone>());
#if WAWI_APP_TEST_HOOKS
                if (identity?.FixtureDirectory is { } partyFixture && File.Exists(Path.Combine(partyFixture, "party-views.fixture")))
                    services.Replace(ServiceDescriptor.Singleton<Interfaces.Plugins.IProductPluginRuntime>(provider =>
                        new Diagnostics.ComPartyViewsFixture(provider.GetRequiredService<ApplicationDescriptor>().ProductLine == "Pro"
                            ? Interfaces.Companies.LexwareProductLine.Pro : Interfaces.Companies.LexwareProductLine.FinOffice)));
                if (identity?.FixtureDirectory is { } fixture && File.Exists(Path.Combine(fixture, "loopback-media.fixture")))
                {
                    services.AddSingleton<Diagnostics.ComLoopbackTelephony>();
                    services.Replace(ServiceDescriptor.Singleton<ISipMediaSessionFactory>(provider => provider.GetRequiredService<Diagnostics.ComLoopbackTelephony>()));
                    services.Replace(ServiceDescriptor.Singleton<IIncomingRingtone>(provider => provider.GetRequiredService<Diagnostics.ComLoopbackTelephony>()));
                }
#endif
                services.AddPersistedRecordings();
                services.AddSingleton<WawiCallPro.Database.Repositories.RecordingPlaybackCatalog>();
                services.AddSingleton<IHistoryRecordingPlayback, HistoryRecordingPlayback>();
                services.AddSingleton<HistoryRecordingFiles>();
                services.AddSingleton<WawiCallPro.Interfaces.Audio.IAudioDeviceCatalog, WindowsAudioDeviceCatalog>();
                if (!mode.SuppressNetwork) services.AddHostedService<AudioDeviceAvailabilityMonitor>();
                services.AddSipTelephony(!mode.SuppressNetwork && mode.ComActivated);
                services.AddSingleton<AppTelephonyAccess>();
                services.AddSingleton(provider => new AppTelephonyService(provider.GetRequiredService<SipTelephonyService>(),
                    provider.GetRequiredService<SipTelephonyService>(), provider.GetRequiredService<AppTelephonyAccess>(),
                    provider.GetRequiredService<WawiCallPro.Database.Contracts.ICompanyRepository>(), provider.GetRequiredService<TimeProvider>(),
                    provider.GetService<DatabaseAutoUpdateStartup>()));
                services.Replace(ServiceDescriptor.Singleton<WawiCallPro.Interfaces.Telephony.ITelephonyService>(provider => provider.GetRequiredService<AppTelephonyService>()));
                services.Replace(ServiceDescriptor.Singleton<WawiCallPro.Interfaces.Telephony.ITelephonyConnection>(provider => provider.GetRequiredService<AppTelephonyService>()));
                if (!mode.SuppressNetwork && !mode.ComActivated)
                {
                    services.AddSingleton<AppWindowStartup>();
                    services.AddHostedService<AppSipStartup>();
                }
                services.Replace(ServiceDescriptor.Singleton<WawiCallPro.Interfaces.Telephony.IDtmfReceiver>(provider => provider.GetRequiredService<AppTelephonyService>()));
                services.Replace(ServiceDescriptor.Singleton<WawiCallPro.Interfaces.Audio.ICallRecordingService>(provider => provider.GetRequiredService<AppTelephonyService>()));
                services.Replace(ServiceDescriptor.Singleton<WawiCallPro.Interfaces.Audio.ILiveCallRecordingService>(provider => provider.GetRequiredService<AppTelephonyService>()));
                if (!mode.SuppressNetwork) services.AddPhoneSearchMaintenance();
                if (!mode.SuppressNetwork) services.AddHostedService<MailStartupImport>();
                services.AddSingleton<WawiCallPro.Interfaces.Plugins.IPartyChartPreferences>(provider =>
                    provider.GetRequiredService<WawiCallPro.Utilities.Configuration.ApplicationConfigurationService>());
                services.AddSingleton<WawiCallPro.Plugin.Windows.IPluginViewAccess, WawiCallPro.Plugin.Windows.PluginViewAccess>();
                services.AddSingleton(new SharedPluginContractAssembly(typeof(WawiCallPro.Plugin.Windows.IWawiCallPluginViews).Assembly));
                services.AddSingleton<IUiDispatcher>(_ => new SynchronizationContextUiDispatcher(uiContext));
                services.AddSingleton<IHostLifetime, AppHostLifetime>();
                services.AddAppAutomation(mode, identity);
                services.AddStartupProgress(mode);
                configure?.Invoke(services);
            })
            .Build();

    private static void AddCloudAnnouncementSpeech(IServiceCollection services)
    {
        var endpoint = Environment.GetEnvironmentVariable("WAWICALLPRO_AZURE_SPEECH_ENDPOINT");
        var invalidAzureEndpoint = !string.IsNullOrWhiteSpace(endpoint);
        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
        {
            try { services.AddAzureAnnouncementSpeech(uri); invalidAzureEndpoint = false; }
            catch (ArgumentException) { invalidAzureEndpoint = true; }
        }
        var quotaProject = Environment.GetEnvironmentVariable("WAWICALLPRO_GOOGLE_TTS_PROJECT");
        if (!string.IsNullOrWhiteSpace(quotaProject))
            services.AddGoogleAnnouncementSpeech(quotaProject.Trim());

        // Configuration validation and DPAPI/SDK initialization also have synchronous work.
        services.AddSingleton<Func<AnnouncementSpeechProvider, CancellationToken, Task<IAnnouncementSpeech?>>>(provider =>
        {
            if (invalidAzureEndpoint)
                OperationEvents.Write(provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AppCompositionRoot).FullName!), OperationEvent.AzureSpeechEndpointInvalid);
            var gate = new object();
            var adapters = new Dictionary<AnnouncementSpeechProvider, IAnnouncementSpeech>();
            string? currentConfiguration = null;
            return (selection, token) => Task.Run(async () =>
            {
                var store = provider.GetRequiredService<ConfigurationStore>();
                var cloud = (await store.LoadAsync(token).ConfigureAwait(false)).Options.Devices.Announcements.Cloud;
                // Each load deserializes new protected credential instances. Compare the persisted values.
                var configuration = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(cloud)));
                lock (gate)
                {
                    token.ThrowIfCancellationRequested();
                    if (currentConfiguration != configuration)
                    {
                        adapters.Clear();
                        currentConfiguration = configuration;
                    }
                    if (adapters.TryGetValue(selection, out var cached)) return cached;

                    var protector = provider.GetRequiredService<WawiCallPro.Utilities.Security.ISecretProtector>();
                    if (selection == AnnouncementSpeechProvider.AzureSpeech && cloud is { AzureRegion: { } region, AzureKey: { } key })
                    {
                        string ReadKey()
                        {
                            using var secret = protector.Unprotect(key, AnnouncementCloudSettings.AzureKeyPurpose);
                            return secret.Reveal();
                        }
                        return Guard(CloudAnnouncementSpeechServices.CreateAzureWithKeyProvider(region, ReadKey,
                            provider.GetRequiredService<ILoggerFactory>().CreateLogger("WawiCallPro.Audio.AzureAnnouncementSpeech")));
                    }
                    if (selection == AnnouncementSpeechProvider.GoogleCloud && cloud.GoogleProjectId is { } project)
                    {
                        if (cloud.GoogleCredential is not { } credential)
                            return Guard(CloudAnnouncementSpeechServices.CreateGoogleForProject(project, null));
                        using var secret = protector.Unprotect(credential, AnnouncementCloudSettings.GoogleCredentialPurpose);
                        return Guard(CloudAnnouncementSpeechServices.CreateGoogleForProject(project,
                            CloudAnnouncementSpeechServices.ReadGoogleServiceAccount(secret.Reveal())));
                    }
                    return Guard(selection switch
                    {
                        AnnouncementSpeechProvider.AzureSpeech => provider.GetKeyedService<IAnnouncementSpeech>(CloudAnnouncementSpeechServices.AzureSpeech),
                        AnnouncementSpeechProvider.GoogleCloud => provider.GetKeyedService<IAnnouncementSpeech>(CloudAnnouncementSpeechServices.GoogleCloud),
                        _ => null
                    });
                }

                IAnnouncementSpeech? Guard(IAnnouncementSpeech? speech)
                {
                    token.ThrowIfCancellationRequested();
                    if (speech is null) return null;
                    var quota = provider.GetRequiredService<AnnouncementCloudQuota>();
                    var guarded = new QuotaProtectedAnnouncementSpeech(speech, quota, selection, cloud);
                    adapters[selection] = guarded;
                    return guarded;
                }
            }, token);
        });
    }
}
