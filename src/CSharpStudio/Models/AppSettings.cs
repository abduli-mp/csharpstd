namespace CSharpStudio.Models;

public sealed class SessionState
{
    public string? Solution { get; set; }
    public List<string> Projects { get; set; } = new();
    public List<string> OpenFiles { get; set; } = new();
    public string? ActiveFile { get; set; }
    public string? StartupProject { get; set; }
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 800;
}

public sealed class AppSettings
{
    public string Theme { get; set; } = "Dark";
    public string FontFamily { get; set; } =
        "Cascadia Code, JetBrains Mono, DejaVu Sans Mono, Liberation Mono, Consolas, monospace";
    public double FontSize { get; set; } = 14;
    public int TabWidth { get; set; } = 4;
    public string Configuration { get; set; } = "Debug";
    public string? LastProjectDirectory { get; set; }
    public List<string> RecentProjects { get; set; } = new();
    public SessionState Session { get; set; } = new();
    public Dictionary<string, string> Shortcuts { get; set; } = DefaultShortcuts();

    public string Completion { get; set; } = "Auto"; // "Auto" | "Manual" (Ctrl+Space only)
    public string AutoSave { get; set; } = "Off"; // "Off" | "AfterDelay" | "OnFocusLoss"
    public int AutoSaveDelayMs { get; set; } = 1500;

    public static Dictionary<string, string> DefaultShortcuts() =>
        new()
        {
            ["NewFile"] = "Ctrl+N",
            ["NewProject"] = "Ctrl+Shift+N",
            ["OpenProject"] = "Ctrl+Shift+O",
            ["OpenFile"] = "Ctrl+O",
            ["Save"] = "Ctrl+S",
            ["SaveAll"] = "Ctrl+Shift+S",
            ["CloseTab"] = "Ctrl+W",
            ["Find"] = "Ctrl+F",
            ["Replace"] = "Ctrl+H",
            ["Format"] = "Shift+Alt+F",
            ["GoToDefinition"] = "F12",
            ["FindReferences"] = "Shift+F12",
            ["Complete"] = "Ctrl+Space",
            ["SignatureHelp"] = "Ctrl+Shift+Space",
            ["Build"] = "Ctrl+Shift+B",
            ["Run"] = "F5",
            ["Stop"] = "Shift+F5",
            ["Settings"] = "Ctrl+OemComma",
            ["NewTerminal"] = "Ctrl+OemTilde",
        };

    /// <summary>Adds shortcut entries that exist in the defaults but not in a loaded (older) file.</summary>
    public void FillMissingDefaults()
    {
        foreach (var kv in DefaultShortcuts())
            Shortcuts.TryAdd(kv.Key, kv.Value);
        if (TabWidth is < 1 or > 16)
            TabWidth = 4;
        if (FontSize is < 6 or > 72)
            FontSize = 14;
    }
}
