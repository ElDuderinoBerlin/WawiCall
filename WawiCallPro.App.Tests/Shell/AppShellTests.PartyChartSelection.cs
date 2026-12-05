using System.Reflection;
using DevExpress.XtraCharts;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    private const BindingFlags ChartProtectedMember = BindingFlags.Instance | BindingFlags.NonPublic;

    private static void ClickChartPoint(Control page, ChartControl chart, string argument)
    {
        using var bitmap = new Bitmap(page.Width, page.Height);
        page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, page.Size));
        var point = (from y in Enumerable.Range(0, chart.Height / 2)
                     from x in Enumerable.Range(0, chart.Width / 2)
                     select new Point(x * 2, y * 2)).First(location =>
            chart.CalcHitInfo(location, true).SeriesPoint?.Argument == argument);
        typeof(Control).GetMethod("OnMouseClick", ChartProtectedMember)!
            .Invoke(chart, [new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
    }

    private static void PressChartKey(ChartControl chart, Keys key)
    {
        Assert.IsTrue(chart.TabStop);
        var preview = new PreviewKeyDownEventArgs(key);
        typeof(Control).GetMethod("OnPreviewKeyDown", ChartProtectedMember)!.Invoke(chart, [preview]);
        Assert.IsTrue(preview.IsInputKey);
        var args = new KeyEventArgs(key);
        typeof(Control).GetMethod("OnKeyDown", ChartProtectedMember)!.Invoke(chart, [args]);
        Assert.IsTrue(args.Handled);
    }

    private static string? SelectedChartArgument(ChartControl chart) =>
        chart.SelectedItems.OfType<SeriesPoint>().SingleOrDefault()?.Argument;
}
