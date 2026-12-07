using DevExpress.LookAndFeel;
using DevExpress.Utils;
using DevExpress.Utils.Colors;
using DevExpress.XtraCharts;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugin.Windows;

internal interface IPartyChartView
{
    void ApplyChartPreferences(PartyChartPreferences preferences);
}

internal sealed class PartyChartBinding
{
    private const string AppliedPalette = "WawiCallPro-Skin";
    private readonly ChartControl _chart;
    private readonly string _defaultPalette;
    private readonly Func<SeriesPoint, object?> _keyOf;
    private readonly Action<object?, bool> _activate;
    private readonly Dictionary<object, SeriesPoint> _points = [];
    private readonly List<object> _keys = [];
    private object? _selected;
    private bool _animate;
    private bool _marking;
    private bool _hasSkinPalette;
    private readonly bool _defaultLegend;
    private PartyChartPalette _palette;

    internal PartyChartBinding(ChartControl chart, Action<object?, bool> activate, bool showLegend,
        Func<SeriesPoint, object?>? keyOf = null)
    {
        _chart = chart;
        _defaultPalette = chart.PaletteName;
        _defaultLegend = showLegend;
        _activate = activate;
        _keyOf = keyOf ?? (point => point.Argument);
        chart.RuntimeHitTesting = true;
        chart.TabStop = true;
        chart.AccessibleDescription = "Pfeiltasten wählen Belege zum Datenpunkt. Eingabe bestätigt, Escape hebt die Auswahl auf.";
        chart.SeriesSelectionMode = SeriesSelectionMode.Point;
        chart.SelectionMode = ElementSelectionMode.Single;
        chart.SelectedItemsChanging += Chart_SelectedItemsChanging;
        chart.PreviewKeyDown += Chart_PreviewKeyDown;
        chart.KeyDown += Chart_KeyDown;
        chart.LookAndFeel.StyleChanged += ChartStyleChanged;
        chart.Disposed += Chart_Disposed;
        ApplyPresentation(showLegend, showTooltips: true, animate: false);
        ApplySkinPalette();
    }

    internal void ApplyPreferences(PartyChartPreferences preferences)
    {
        var legend = preferences.Legend == PartyChartLegend.Automatic
            ? _defaultLegend : preferences.Legend == PartyChartLegend.Visible;
        ApplyPresentation(legend, preferences.Tooltips, preferences.Animate);
        if (_palette == preferences.Palette) return;
        _palette = preferences.Palette;
        ApplySkinPalette();
        Mark(_selected);
    }

    internal void ApplyPresentation(bool showLegend, bool showTooltips, bool animate)
    {
        _chart.Legend.Visibility = showLegend ? DefaultBoolean.True : DefaultBoolean.False;
        _chart.ToolTipEnabled = showTooltips ? DefaultBoolean.True : DefaultBoolean.False;
        _chart.CrosshairEnabled = showTooltips ? DefaultBoolean.Default : DefaultBoolean.False;
        _animate = animate;
        _chart.AnimationStartMode = animate ? ChartAnimationMode.OnLoad : ChartAnimationMode.None;
        foreach (Series series in _chart.Series) ConfigureAnimation(series);
    }

    internal void RefreshPoints()
    {
        _points.Clear();
        _keys.Clear();
        foreach (Series series in _chart.Series)
        {
            ConfigureAnimation(series);
            foreach (SeriesPoint point in series.Points)
                if (_keyOf(point) is { } key && _points.TryAdd(key, point)) _keys.Add(key);
        }
        Mark(_selected);
    }

    internal void Mark(object? key)
    {
        _selected = key;
        var point = key is not null ? _points.GetValueOrDefault(key) : null;
        if (point is null && _chart.SelectedItems.Count == 0) return;
        if (point is not null && _chart.SelectedItems.Count == 1
            && _chart.SelectedItems.Cast<object>().Any(item => ReferenceEquals(point, item) || Equals(point.Tag, item))) return;
        _marking = true;
        try
        {
            if (point is not null) _chart.ReplaceSelectedItems(point);
            else _chart.ClearSelection();
        }
        finally { _marking = false; }
    }

    internal void Click(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _chart.CalcHitInfo(e.Location, true).SeriesPoint is { } point)
            ClickKey(_keyOf(point));
    }

    internal void ClickKey(object? key)
    {
        if (key is not null && _points.ContainsKey(key)) _activate(key, true);
    }

    private void Chart_SelectedItemsChanging(object? sender, SelectedItemsChangingEventArgs e) => e.Cancel = !_marking;

    private static void Chart_PreviewKeyDown(object? sender, PreviewKeyDownEventArgs e)
    {
        if (e.KeyCode is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.Enter or Keys.Space or Keys.Escape)
            e.IsInputKey = true;
    }

    private void Chart_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Modifiers != Keys.None || _keys.Count == 0) return;
        var index = _selected is not null ? _keys.IndexOf(_selected) : -1;
        var next = e.KeyCode switch
        {
            Keys.Left or Keys.Up => index <= 0 ? _keys.Count - 1 : index - 1,
            Keys.Right or Keys.Down => (index + 1) % _keys.Count,
            Keys.Home => 0,
            Keys.End => _keys.Count - 1,
            Keys.Enter or Keys.Space => Math.Max(index, 0),
            Keys.Escape => -1,
            _ => -2
        };
        if (next == -2) return;
        e.Handled = e.SuppressKeyPress = true;
        _activate(next < 0 ? null : _keys[next], false);
        if (next < 0) Mark(null);
    }

    private void ChartStyleChanged(object? sender, EventArgs e)
    {
        if (_chart.IsDisposed || _chart.Disposing) return;
        if (_palette == PartyChartPalette.Theme) ApplySkinPalette();
        Mark(_selected);
    }

    private void Chart_Disposed(object? sender, EventArgs e) => _chart.LookAndFeel.StyleChanged -= ChartStyleChanged;

    private void ApplySkinPalette()
    {
        var look = _chart.LookAndFeel;
        var colors = _palette switch
        {
            PartyChartPalette.Business => FromRgb(0x176C76, 0x38734B, 0xBB6B13, 0xA72D3B, 0x4562A8),
            PartyChartPalette.Pastel => FromRgb(0x80AFD3, 0x8EC6A4, 0xE2B783, 0xDFA3AE, 0xAE9FCE),
            PartyChartPalette.Contrast => FromRgb(0x146BD1, 0x00845E, 0xD77800, 0xD32538, 0x833CB9),
            _ => new[] { DXSkinColors.FillColors.Primary, DXSkinColors.FillColors.Success,
                DXSkinColors.FillColors.Warning, DXSkinColors.FillColors.Danger, DXSkinColors.ForeColors.Question }
                .Select(color => DXSkinColorHelper.GetDXSkinColor(color, look.ActiveSkinName, look.ActiveSvgPaletteName))
                .Where(color => !color.IsEmpty).Distinct().ToArray()
        };
        if (_hasSkinPalette)
        {
            _chart.PaletteName = _defaultPalette;
            _chart.PaletteRepository.Remove(AppliedPalette);
            _hasSkinPalette = false;
        }
        if (colors.Length < 3) return;
        _chart.PaletteRepository.RegisterPalette(new Palette(AppliedPalette, colors.Select(color => new PaletteEntry(color)).ToArray()));
        _chart.PaletteName = AppliedPalette;
        _hasSkinPalette = true;
    }

    private static Color[] FromRgb(params int[] colors) =>
        colors.Select(rgb => Color.FromArgb(unchecked((int)0xFF000000) | rgb)).ToArray();

    private void ConfigureAnimation(Series series)
    {
        if (!_animate) return;
        var duration = TimeSpan.FromMilliseconds(180);
        switch (series.View)
        {
            case PieSeriesView pie:
                pie.Animation = new PieWidenAnimation { Duration = duration };
                break;
            case BarSeriesView bars:
                bars.Animation = new BarGrowUpAnimation { Duration = duration };
                break;
            case LineSeriesView line:
                line.SeriesAnimation = new XYSeriesUnwindAnimation { Duration = duration };
                break;
        }
    }
}
