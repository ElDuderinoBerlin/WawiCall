using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.App.Views;

public partial class SettingsPage
{
    private void ApplyChartPreferences(PartyChartPreferences preferences)
    {
        chartPaletteEdit.SelectedIndex = (int)preferences.Palette;
        chartLegendEdit.SelectedIndex = (int)preferences.Legend;
        chartPeriodEdit.SelectedIndex = (int)preferences.Period;
        revenueChartTypeEdit.SelectedIndex = (int)preferences.RevenueChartType;
        revenueValueEdit.SelectedIndex = preferences.GrossRevenue ? 1 : 0;
        chartTooltipsEdit.Checked = preferences.Tooltips;
        chartAnimationsEdit.Checked = preferences.Animate;
    }

    private PartyChartPreferences ReadChartPreferences() => new()
    {
        Palette = (PartyChartPalette)chartPaletteEdit.SelectedIndex,
        Legend = (PartyChartLegend)chartLegendEdit.SelectedIndex,
        Period = (PartyChartPeriod)chartPeriodEdit.SelectedIndex,
        RevenueChartType = (PartyRevenueChartType)revenueChartTypeEdit.SelectedIndex,
        GrossRevenue = revenueValueEdit.SelectedIndex == 1,
        Tooltips = chartTooltipsEdit.Checked,
        Animate = chartAnimationsEdit.Checked
    };
}
