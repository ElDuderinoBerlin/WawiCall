using System.Collections.Immutable;
using DevExpress.LookAndFeel;
using DevExpress.Skins;
using DevExpress.Utils.Colors;
using DevExpress.Utils.Drawing;
using DevExpress.XtraEditors;

namespace WawiCallPro.App.Views;

/// <summary>Displays audio levels along a recording's timeline.</summary>
public sealed partial class AudioWaveform : XtraUserControl
{
    private ImmutableArray<int> _levels = [];

    public AudioWaveform()
    {
        InitializeComponent();
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    /// <summary>Sets the level at each evenly spaced point, from 0 to 100.</summary>
    public void SetLevels(ImmutableArray<int> levels)
    {
        if (_levels == levels) return;
        _levels = levels.IsDefault ? [] : levels;
        Invalidate();
    }

    internal bool TryGetPosition(Rectangle bounds, int x, out double position)
    {
        position = 0;
        if (_levels.IsEmpty || bounds.Width <= 1 || bounds.Height <= 0) return false;
        position = Math.Clamp((x - bounds.Left) / (double)(bounds.Width - 1), 0, 1);
        return true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var cache = new GraphicsCache(e.Graphics);
        Draw(cache, ClientRectangle);
    }

    internal void Draw(GraphicsCache cache, Rectangle bounds)
    {
        if (_levels.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return;
        var appearance = LookAndFeel.ActiveLookAndFeel;
        var foreground = CommonSkins.GetSkin(appearance).Colors.GetColor(CommonColors.ControlText);
        var accent = DXSkinColorHelper.GetDXSkinColor(DXSkinColors.FillColors.Primary,
            appearance.ActiveSkinName, appearance.ActiveSvgPaletteName);
        if (foreground.IsEmpty) foreground = SystemColors.ControlText;
        if (accent.IsEmpty) accent = SystemColors.Highlight;

        var center = bounds.Top + bounds.Height / 2;
        cache.FillRectangle(Color.FromArgb(64, foreground), new Rectangle(bounds.Left, center, bounds.Width, 1));
        var columns = Math.Min(_levels.Length, bounds.Width);
        for (var column = 0; column < columns; column++)
        {
            var end = (column + 1) * _levels.Length / columns;
            var peak = 0;
            for (var index = column * _levels.Length / columns; index < end; index++)
                peak = Math.Max(peak, _levels[index]);
            if (peak == 0) continue;
            var height = Math.Max(1, (int)Math.Round(bounds.Height * Math.Min(peak, 100) / 100d));
            var left = column * bounds.Width / columns;
            var right = (column + 1) * bounds.Width / columns;
            cache.FillRectangle(accent, new Rectangle(bounds.Left + left, center - height / 2, right - left, height));
        }
    }
}
