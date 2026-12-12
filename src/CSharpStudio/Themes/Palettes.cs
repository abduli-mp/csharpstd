
using Avalonia.Media;

namespace CSharpStudio.Themes;

/// <summary>
/// Cyberpunk-inspired colors applied from code.
/// Keep synchronized with brushes in Studio.axaml.
/// </summary>
public sealed record Palette(
    string Name,
    Color EditorBackground,
    Color EditorForeground,
    Color Gutter,
    Color CurrentLine,
    Color Selection,
    Color Accent,
    Color Error,
    Color Warning);

public static class Palettes
{
    public static readonly Palette Dark = new(
        "Dark",

        // Editor
        Color.Parse("#101116"),
        Color.Parse("#E2E3E8"),
        Color.Parse("#777B89"),

        // Highlights
        Color.Parse("#191B22"),
        Color.FromArgb(0x55, 0xFF, 0x30, 0x4F),

        // Cyberpunk red
        Color.Parse("#FF304F"),

        // Diagnostics
        Color.Parse("#FF5964"),
        Color.Parse("#F4C45E")
    );

    public static readonly Palette Light = new(
        "Light",

        // Editor
        Color.Parse("#F1F1F3"),
        Color.Parse("#252630"),
        Color.Parse("#858793"),

        // Highlights
        Color.Parse("#E6E7EB"),
        Color.FromArgb(0x45, 0xC9, 0x23, 0x40),

        // Crimson red
        Color.Parse("#C92340"),

        // Diagnostics
        Color.Parse("#D52F43"),
        Color.Parse("#A87819")
    );

    public static Palette For(string? theme) =>
        string.Equals(
            theme,
            "Light",
            StringComparison.OrdinalIgnoreCase)
                ? Light
                : Dark;
}
