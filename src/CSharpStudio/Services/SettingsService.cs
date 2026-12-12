using System.Text.Json;
using CSharpStudio.Models;

namespace CSharpStudio.Services;

public sealed class SettingsService
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    readonly string _path;

    public SettingsService(string? directory = null)
    {
        var dir = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CSharpStudio");
        _path = Path.Combine(dir, "settings.json");
    }

    public string FilePath => _path;
    public AppSettings Settings { get; private set; } = new();

    public void Load()
    {
        try
        {
            if (File.Exists(_path))
                Settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Json) ?? new AppSettings();
        }
        catch (Exception)
        {
            // Corrupt settings must never prevent startup.
            Settings = new AppSettings();
        }
        Settings.Session ??= new SessionState();
        Settings.RecentProjects ??= new List<string>();
        Settings.Shortcuts ??= AppSettings.DefaultShortcuts();
        Settings.FillMissingDefaults();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Settings, Json));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception)
        {
            // Best effort; losing settings is not fatal.
        }
    }
}
