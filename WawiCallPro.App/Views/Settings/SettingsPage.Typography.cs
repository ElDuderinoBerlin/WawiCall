using WawiCallPro.App.Hosting;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Views;

public partial class SettingsPage
{
    private (string Family, decimal Size) _loadedTypography;
    private Font? _fontPreview;

    private void ApplyTypographySettings(UserSettings user)
    {
        using var legacy = _state?.ReadLegacyFont(user);
        fontFamilyEdit.EditValue = legacy?.Name ?? user.FontFamily;
        fontSizeEdit.Value = Math.Clamp((decimal)(legacy?.SizeInPoints ?? user.FontSize),
            fontSizeEdit.Properties.MinValue, fontSizeEdit.Properties.MaxValue);
        _loadedTypography = (fontFamilyEdit.Text, fontSizeEdit.Value);
        Typography_Changed(this, EventArgs.Empty);
    }

    private void Typography_Changed(object? sender, EventArgs e)
    {
        var preview = AppUiStartup.CreateFont(fontFamilyEdit.Text, Math.Min((float)fontSizeEdit.Value, 18F));
        fontFamilyEdit.Properties.Appearance.Font = preview;
        fontFamilyEdit.Properties.Appearance.Options.UseFont = true;
        _fontPreview?.Dispose();
        _fontPreview = preview;
    }

    private UserSettings ReadTypographySettings(UserSettings previous)
    {
        var family = fontFamilyEdit.Text.Trim();
        var size = fontSizeEdit.Value;
        if (string.IsNullOrEmpty(family) ||
            (string.Equals(family, _loadedTypography.Family, StringComparison.OrdinalIgnoreCase) && size == _loadedTypography.Size))
            return previous;
        return previous with { FontFamily = family, FontSize = (float)size, UiFontConfigured = true };
    }
}
