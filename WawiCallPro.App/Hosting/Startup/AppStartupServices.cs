using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Quantarix.License.Client.Identity;
using Quantarix.License.Client.Keys;
using Quantarix.License.Client.Machine;
using Quantarix.License.Client.Protection;
using Quantarix.License.Client.Validation;
using WawiCallPro.Utilities.Diagnostics;
using WawiCallPro.Utilities.Licensing;
using WawiCallPro.Utilities.Operations;
using WawiCallPro.Utilities.Persistence;

namespace WawiCallPro.App.Hosting;

internal static class AppStartupServices
{
    internal static void AddAppStartupServices(this IServiceCollection services, StartupExecutionMode mode)
    {
        services.AddSingleton(mode);
        services.AddProductLicensing();
        services.AddSingleton<IAppLicensePrompt, AppLicensePrompt>();
        services.AddSingleton<StartupSplash>();
        services.AddSingleton<IRecordingArchiveTransferProgress, StartupArchiveProgress>();
        services.AddHostedService<AppUiStartup>();
        services.AddHostedService<StartupSplashHost>();
        services.AddHostedService<LicenseStartupGate>();
        if (!mode.SuppressNetwork)
        {
            services.AddSingleton<DatabaseAutoUpdateStartup>();
            services.AddHostedService(provider => provider.GetRequiredService<DatabaseAutoUpdateStartup>());
        }
        services.AddHostedService<LicenseMonitor>();
        services.AddHostedService<CrashReportUploader>();
        services.AddSingleton<CrashReportQueue>();
    }

    internal static void AddProductLicensing(this IServiceCollection services)
    {
        services.AddSingleton(LicenseProductIdentity.FromAssembly(Assembly.GetExecutingAssembly()));
        services.AddSingleton(provider => StartupSettings.LoadApplicationSettings(provider.GetRequiredService<ApplicationPaths>(),
            provider.GetRequiredService<WawiCallPro.Utilities.Configuration.ConfigurationLocation>()));
        services.AddSingleton<IPublicKeyProvider, CompiledLicenseKeys>();
        services.AddSingleton<ILocalLicenseProtector, DpapiLocalLicenseProtector>();
        services.AddSingleton<IMachineIdProvider, WindowsMachineIdProvider>();
        services.AddSingleton<IApplicationIdentityProvider, AssemblyApplicationIdentityProvider>();
        services.AddSingleton<ILicenseClockStateStore, DpapiLicenseClockStateStore>();
        services.AddSingleton<LicenseFileValidator>();
        services.AddSingleton<LicenseGuard>();
        services.AddSingleton<IStartupHttpClientFactory, StartupHttpClientFactory>();
        services.AddSingleton<ILicenseServerSessionFactory, LicenseServerSessionFactory>();
        services.AddSingleton<IDemoTrialStateStore, DemoTrialStateStore>();
        services.AddSingleton<DemoTrialService>();
        services.AddSingleton<ProductLicenseService>();
        services.AddSingleton<IProductLicenseService>(provider => provider.GetRequiredService<ProductLicenseService>());
        services.AddSingleton<IProductLicenseMaintenance>(provider => provider.GetRequiredService<ProductLicenseService>());
    }
}
