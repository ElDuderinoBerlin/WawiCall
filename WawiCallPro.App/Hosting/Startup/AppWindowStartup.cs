using Microsoft.Extensions.Hosting;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Hosting;

internal sealed class AppWindowStartup
{
    private readonly TaskCompletionSource _shown = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task WaitAsync(CancellationToken token) => _shown.Task.WaitAsync(token);
    internal void Complete() => _shown.TrySetResult();
}

internal sealed class AppSipStartup(AppWindowStartup window, ApplicationConfigurationService settings,
    ITelephonyConnection connection) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await window.WaitAsync(stoppingToken).ConfigureAwait(false);
        if (settings.Current.Options.SipAccount?.RegisterOnStartup != true) return;
        try { await connection.ConnectAsync(stoppingToken).ConfigureAwait(false); }
        catch (TelephonyException) { /* Registration status already reports the failure. */ }
    }
}
