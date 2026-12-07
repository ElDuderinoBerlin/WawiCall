namespace WawiCallPro.Interfaces.Plugins;

public enum PartyChartPalette { Theme, Business, Pastel, Contrast }
public enum PartyChartLegend { Automatic, Visible, Hidden }
public enum PartyChartPeriod { Month, Quarter }
public enum PartyRevenueChartType { Line, Area, Bars }

/// <summary>Local chart defaults, independent of the selected company and its data.</summary>
public sealed record PartyChartPreferences
{
    public PartyChartPalette Palette { get; init; }
    public PartyChartLegend Legend { get; init; }
    public PartyChartPeriod Period { get; init; }
    public PartyRevenueChartType RevenueChartType { get; init; }
    public bool GrossRevenue { get; init; }
    public bool Tooltips { get; init; } = true;
    public bool Animate { get; init; }
}

public interface IPartyChartPreferences
{
    PartyChartPreferences ChartPreferences { get; }
}
