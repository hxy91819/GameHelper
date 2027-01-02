using System.Windows;
using System.Windows.Media;

namespace GameHelper.Desktop;

/// <summary>Semantic palette access for native dialogs and custom drawing; tests without an App use dark defaults.</summary>
internal static class ThemeBrushes
{
    private static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>
    {
        ["Page"] = "#121416",
        ["Sidebar"] = "#1B1E21",
        ["Surface"] = "#1B1E21",
        ["Input"] = "#15181A",
        ["ControlSurface"] = "#25292D",
        ["Border"] = "#353B40",
        ["PanelBorder"] = "#2A2F33",
        ["StrongBorder"] = "#6B747B",
        ["TextPrimary"] = "#F0F1EF",
        ["Muted"] = "#A7ADB0",
        ["Accent"] = "#BAA2DC",
        ["AccentText"] = "#20182D",
        ["SelectedSurface"] = "#2E3338",
        ["NavigationSelected"] = "#25292D",
        ["Selection"] = "#2A2F34",
        ["Hover"] = "#202427",
        ["Focus"] = "#C7F1D9",
        ["FocusStrong"] = "#D3F4E2",
        ["HoverBorder"] = "#7C868D",
        ["ScrollThumb"] = "#4A5157",
        ["TextSecondary"] = "#C9CDCE",
        ["Success"] = "#8BD0A6",
        ["Warning"] = "#F0C783",
        ["Danger"] = "#4A2C31",
        ["TooltipSurface"] = "#2A2F34",
        ["ChartGrid"] = "#2A2F33",
        ["ChartRecent"] = "#7EDDB5",
        ["ChartBarEnd"] = "#477B5B",
        ["CalendarZero"] = "#25292D",
        ["CalendarOne"] = "#285B55",
        ["CalendarTwo"] = "#388875",
        ["CalendarThree"] = "#53B594",
        ["CalendarFour"] = "#91E5BC",
        ["CalendarFocus"] = "#D9FFF1",
        ["RingTrack"] = "#30353A",
        ["TableHover"] = "#202427",
        ["TableSelected"] = "#2E3338",
        ["TableAlternate"] = "#171A1D",
        ["MetricStart"] = "#2D493A",
        ["MetricEnd"] = "#1D3025",
        ["MetricLabel"] = "#D7E8DD",
        ["PosterStart"] = "#35483D",
        ["PosterEnd"] = "#1A241E",
        ["PosterTile"] = "#2A2F34",
        ["PosterLetter"] = "#A7ADB0",
        ["PosterBorder"] = "#3A4046",
        ["RowIcon"] = "#2A2F34",
        ["ShelfBoard"] = "#2B3035",
        ["ChartQuiet"] = "#5A636A",
        ["MetricOther"] = "#D3D5B8",
    };

    internal static Brush Get(string key)
    {
        if (Application.Current?.TryFindResource(key) is Brush brush) return brush;
        var fallback = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Defaults[key]));
        fallback.Freeze();
        return fallback;
    }

    internal static Color Color(string key) => ((SolidColorBrush)Get(key)).Color;
}
