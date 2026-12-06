using DevExpress.Skins;
using DevExpress.UserSkins;
using DevExpress.Utils;
using DevExpress.XtraEditors;
using Microsoft.Extensions.Hosting;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Hosting;

/// <summary>Initializes available DevExpress skins and dialogs on the UI thread, before licensing or application forms.</summary>
internal sealed class AppUiStartup(IUiDispatcher dispatcher, ApplicationConfigurationService configuration, ProductAppSettings appSettings) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => dispatcher.InvokeAsync(() =>
    {
        ApplyRenderingPreference(appSettings.ReadDirectXRendering(), WindowsFormsSettings.ForceDirectXPaint);
        Apply();
        var settings = configuration.Current.Options.User;
        AppToolTips.SetEnabled(settings.ShowToolTips);
        ApplyTypography(settings);
    }, cancellationToken).AsTask();

    internal static void ApplyTypography(UserSettings settings) =>
        WindowsFormsSettings.DefaultFont = AppearanceObject.DefaultFont = CreateFont(settings.FontFamily, settings.FontSize);

    internal static Font CreateFont(string family, float size)
    {
        try { return new Font(family, size); }
        catch (ArgumentException) { return new Font("Segoe UI", size); }
    }
    internal static void ApplyRenderingPreference(bool directX, Action enableDirectX)
    {
        if (directX) enableDirectX();
    }
    internal static void Apply()
    {
        BonusSkins.Register();
        ToolTipController.DefaultController.ToolTipType = ToolTipType.SuperTip;
        SkinManager.EnableFormSkins();
        WindowsFormsSettings.UseDXDialogs = DefaultBoolean.True;
        // Unlike VerifyVersionInfo, the .NET check does not depend on an EXE compatibility manifest.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            WindowsFormsSettings.AllowRoundedWindowCorners = DefaultBoolean.True;
    }
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
