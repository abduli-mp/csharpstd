using CSharpStudio.Services;
using CSharpStudio.ViewModels;
using Xunit;

namespace CSharpStudio.Tests;

public class SettingsAndTreeTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "csstudio-" + Guid.NewGuid().ToString("N"));

    public SettingsAndTreeTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Settings_round_trip_and_fill_missing_shortcuts()
    {
        var store = new SettingsService(_dir);
        store.Load();
        store.Settings.FontSize = 17;
        store.Settings.Shortcuts.Remove("Run");
        store.Save();

        var reloaded = new SettingsService(_dir);
        reloaded.Load();
        Assert.Equal(17, reloaded.Settings.FontSize);
        Assert.Equal("F5", reloaded.Settings.Shortcuts["Run"]);
    }

    [Fact]
    public void Corrupt_settings_fall_back_to_defaults()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{ not json");
        var store = new SettingsService(_dir);
        store.Load();
        Assert.Equal("Dark", store.Settings.Theme);
    }

    [Fact]
    public void Tree_loads_children_lazily_and_hides_build_output()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "src"));
        Directory.CreateDirectory(Path.Combine(_dir, "bin"));
        Directory.CreateDirectory(Path.Combine(_dir, "obj"));
        File.WriteAllText(Path.Combine(_dir, "Program.cs"), "");

        var root = new ProjectNodeViewModel(_dir, true);
        Assert.Single(root.Children);
        Assert.True(root.Children[0].IsPlaceholder);

        root.IsExpanded = true;
        Assert.Equal(new[] { "src", "Program.cs" }, root.Children.Select(c => c.Name).ToArray());
    }
}
