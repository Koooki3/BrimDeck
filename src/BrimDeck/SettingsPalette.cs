using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using BrimDeck.Core;

namespace BrimDeck;

// Settings own their palette; the floating usage panel deliberately keeps its existing visual design.
internal sealed record SettingsPalette(bool Dark, bool HighContrast = false, string? HighContrastSignature = null)
{
    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    private static bool IsDarkColor(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) < 128;

    public static SettingsPalette Resolve(SettingsTheme theme)
    {
        if (SystemParameters.HighContrast)
        {
            string sig = $"{Hex(SystemColors.WindowColor)}|{Hex(SystemColors.WindowTextColor)}|{Hex(SystemColors.HighlightColor)}|{Hex(SystemColors.HighlightTextColor)}|{Hex(SystemColors.HotTrackColor)}|{Hex(SystemColors.GrayTextColor)}";
            return new SettingsPalette(IsDarkColor(SystemColors.WindowColor), HighContrast: true, HighContrastSignature: sig);
        }
        return new SettingsPalette(IsDark(theme), HighContrast: false);
    }

    public string Surface => HighContrast ? Hex(SystemColors.WindowColor) : Dark ? "#141416" : "#FCFCFD";
    public string Sidebar => HighContrast ? Hex(SystemColors.WindowColor) : Dark ? "#0D0D0F" : "#F3F3F5";
    public string Primary => HighContrast ? Hex(SystemColors.WindowTextColor) : Dark ? "#F1F1F4" : "#202027";
    public string Secondary => HighContrast ? Hex(SystemColors.WindowTextColor) : Dark ? "#A5A5AF" : "#62626F";
    // At least 4.5:1 on the surface and on inset fields, where units and hints in this color sit.
    public string Tertiary => HighContrast ? Hex(SystemColors.GrayTextColor) : Dark ? "#8E8E9A" : "#6B6B78";
    public string Divider => HighContrast ? Hex(SystemColors.WindowTextColor) : Dark ? "#2D2D33" : "#E0E0E6";
    public string RowDivider => HighContrast ? Hex(SystemColors.GrayTextColor) : Dark ? "#242429" : "#EDEDF1";
    public string Inset => HighContrast ? Hex(SystemColors.WindowColor) : Dark ? "#25252B" : "#EFF0F4";
    // A segmented control's track on an inset card (the clock's options): a step deeper than the card, as the inset is below the surface.
    public string InsetTrack => HighContrast ? Hex(SystemColors.WindowColor) : Dark ? "#18181C" : "#E3E4EA";
    public string Input => HighContrast ? Hex(SystemColors.WindowColor) : Dark ? "#202026" : "#FFFFFF";
    public string Popup => HighContrast ? Hex(SystemColors.WindowColor) : Dark ? "#222227" : "#FCFCFD";
    public string Border => HighContrast ? Hex(SystemColors.WindowTextColor) : Dark ? "#42424B" : "#CED1DA";
    // The edge of what takes input (text and number fields, drop-downs, a switch's off track): at least 3:1 against the surface,
    // the inset and the input fill (WCAG 1.4.11, SW-07). Frames and dividers keep the lighter Border.
    public string InputBorder => HighContrast ? Hex(SystemColors.WindowTextColor) : Dark ? "#6F6F79" : "#848997";
    public string Accent => HighContrast ? Hex(SystemColors.HighlightColor) : Dark ? "#88B0EE" : "#347BDF";
    public string HighlightText => HighContrast ? Hex(SystemColors.HighlightTextColor) : "#FFFFFF";
    public string NavSelectedText => HighContrast ? Hex(SystemColors.HighlightTextColor) : Primary;
    public string NavHoverText => HighContrast ? Hex(SystemColors.HighlightTextColor) : Secondary;
    // Text that says something failed or is unavailable.
    public string Negative => HighContrast ? Hex(SystemColors.HotTrackColor) : Dark ? "#F0A6AA" : "#B12E3A";
    // Text and its dot for something to look at that still works, less well.
    public string Caution => HighContrast ? Hex(SystemColors.HotTrackColor) : Dark ? "#E8B04B" : "#B7791F";
    // A status dot for something set up and working: at least 3:1 against the surface (WCAG 1.4.11).
    public string Positive => HighContrast ? Hex(SystemColors.HighlightColor) : Dark ? "#5DC98C" : "#2F9E5E";
    // A link inside running text: at least 4.5:1 against the surface, so it reads as text and stands apart from it.
    public string Link => HighContrast ? Hex(SystemColors.HotTrackColor) : Dark ? "#88B0EE" : "#2374DE";

    public void Apply(ResourceDictionary resources)
    {
        void Brush(string key, string color) => resources[key] = UI.Brush(color);
        Brush("SettingsTextPrimary", Primary); Brush("SettingsTextSecondary", Secondary);
        Brush("SettingsFillHover", HighContrast ? Hex(SystemColors.HighlightColor) : Dark ? "#25252B" : "#E8E9EF");
        Brush("SettingsFillPressed", HighContrast ? Hex(SystemColors.HighlightColor) : Dark ? "#363640" : "#DDDFE8");
        Brush("SettingsFillSelected", HighContrast ? Hex(SystemColors.WindowColor) : Dark ? "#41414A" : "#FFFFFF");
        Brush("SettingsNavSelected", HighContrast ? Hex(SystemColors.HighlightColor) : Dark ? "#27272D" : "#FFFFFF");
        Brush("SettingsAccent", HighContrast ? Hex(SystemColors.HighlightColor) : Dark ? "#348AEB" : "#2374DE");
        // The fill of buttons with white text on the accent: at least 4.5:1 for that text, at rest and under the pointer, in both
        // modes (the dark mode's own accent is too light for it).
        Brush("SettingsAccentFill", HighContrast ? Hex(SystemColors.HighlightColor) : "#2374DE");
        Brush("SettingsHighlightText", HighlightText);
        Brush("SettingsNavSelectedText", NavSelectedText);
        Brush("SettingsNavHoverText", NavHoverText);
        // A small label that is on (a category kept): the accent's text on a pale wash of it.
        Brush("SettingsAccentText", HighContrast ? Hex(SystemColors.HotTrackColor) : Accent);
        Brush("SettingsAccentTint", HighContrast ? Hex(SystemColors.WindowColor) : Dark ? "#24324A" : "#E4EEFC");
        // A deeper wash, for a part inside something already on the pale wash (the monitor sketch's memory and rates).
        Brush("SettingsAccentTintStrong", HighContrast ? Hex(SystemColors.HighlightColor) : Dark ? "#2F4A75" : "#C8DCFA");
        Brush("SettingsAccentHover", HighContrast ? Hex(SystemColors.HotTrackColor) : "#1964C7");
        Brush("SettingsSliderAccent", Accent);
        Brush("SettingsTrackBrush", HighContrast ? Hex(SystemColors.GrayTextColor) : Dark ? "#42424A" : "#D3D6DF");
        Brush("SettingsBorder", Border); Brush("SettingsInput", Input); Brush("SettingsPopup", Popup);
        Brush("SettingsSwatchBorder", HighContrast ? Hex(SystemColors.WindowTextColor) : Dark ? "#65656F" : "#B0B3BE");
        Brush("SettingsScrollThumb", HighContrast ? Hex(SystemColors.WindowTextColor) : Dark ? "#62626D" : "#C4C7D0");
        Brush("SettingsScrollThumbHover", HighContrast ? Hex(SystemColors.HighlightColor) : Dark ? "#858591" : "#A4A9B5");
        Brush("SettingsScrollThumbPressed", HighContrast ? Hex(SystemColors.HighlightColor) : Dark ? "#A5A5AF" : "#8C929F");
        resources[SystemParameters.VerticalScrollBarWidthKey] = 12d;
        // WPF Track uses half this metric for its minimum thumb length. Setting
        // Thumb.MinHeight alone makes the thumb draw outside Track's allotted slot.
        resources[SystemParameters.VerticalScrollBarButtonHeightKey] = 56d;
        Brush("SettingsInset", Inset); Brush("SettingsSurface", Surface);
        Brush("SettingsSwitchOff", InputBorder); Brush("SettingsInputBorder", InputBorder);
        Brush("SettingsError", Negative);
        Brush("SettingsCaution", Caution);
    }

    public static bool IsDark(SettingsTheme theme)
    {
        if (theme != SettingsTheme.System) return theme == SettingsTheme.Dark;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return false; }
    }
}
