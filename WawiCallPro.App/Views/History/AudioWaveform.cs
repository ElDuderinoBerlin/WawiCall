using System.Collections.Immutable;
using System.Drawing.Drawing2D;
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
    private GraphicsPath? _outline;
    private Rectangle _outlineBounds;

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
        _outline?.Dispose();
        _outline = null;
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
        if (bounds.Width < 2) return;

        if (_outline is null || _outlineBounds != bounds)
        {
            var outline = CreateOutline(bounds);
            _outline?.Dispose();
            _outline = outline;
            _outlineBounds = bounds;
        }

        using var fill = new SolidBrush(accent);
        var previousSmoothing = cache.SmoothingMode;
        try
        {
            cache.SmoothingMode = SmoothingMode.AntiAlias;
            cache.FillPath(fill, _outline);
        }
        finally { cache.SmoothingMode = previousSmoothing; }
    }

    private GraphicsPath CreateOutline(Rectangle bounds)
    {
        var center = bounds.Top + bounds.Height / 2f;
        var columns = Math.Clamp(_levels.Length, 2, bounds.Width);
        var points = new PointF[3 * (columns - 1) + 1];
        for (var column = 0; column < columns; column++)
        {
            var start = column * _levels.Length / columns;
            var end = Math.Max(start + 1, (column + 1) * _levels.Length / columns);
            var peak = 0;
            for (var index = start; index < end; index++)
                peak = Math.Max(peak, _levels[index]);

            var point = column * 3;
            var x = bounds.Left + (bounds.Width - 1f) * column / (columns - 1);
            var y = center - bounds.Height * Math.Min(peak, 100) / 200f;
            points[point] = new PointF(x, y);
            if (point == 0) continue;

            // Horizontal tangents join the samples smoothly without overshooting their levels.
            var middle = (points[point - 3].X + x) / 2f;
            points[point - 2] = new PointF(middle, points[point - 3].Y);
            points[point - 1] = new PointF(middle, y);
        }

        var outline = new GraphicsPath();
        outline.AddBeziers(points);
        Array.Reverse(points);
        for (var index = 0; index < points.Length; index++) points[index].Y = 2 * center - points[index].Y;
        outline.AddBeziers(points);
        outline.CloseFigure();
        return outline;
    }
}
