using Avalonia.Media;

namespace LabelStudio;

internal static class UiTheme
{
    public const string Accent = "#0D529E";
    public const string AccentSoft = "#DCEAF9";
    public const string AccentText = "#0A3F7A";
    public const string ChromeBg = "#F3F5F8";
    public const string RailBg = "#F7F9FC";
    public const string PanelBg = "#FFFFFF";
    public const string CanvasBg = "#E5E9F0";
    public const string Border = "#D6DCE4";
    public const string SectionBg = "#EEF2F7";
    public const string Ink = "#1B2430";
    public const string Muted = "#526072";
    public const string Subtle = "#64748B";
    public const string Success = "#1E6F43";
    public const string Danger = "#C62828";

    public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}
