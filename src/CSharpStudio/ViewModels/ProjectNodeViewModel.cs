using System.Collections.ObjectModel;
using CSharpStudio.Models;

namespace CSharpStudio.ViewModels;

/// <summary>Explorer tree node. Directory children are enumerated only when first expanded.</summary>
public sealed class ProjectNodeViewModel : ObservableObject
{
    static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase)
        { "bin", "obj", "node_modules", ".git", ".vs", ".idea" };

    bool _expanded;
    bool _loaded;

    public ProjectNodeViewModel(string fullPath, bool isDirectory, string? displayName = null, ProjectItem? project = null)
    {
        FullPath = fullPath;
        IsDirectory = isDirectory;
        Project = project;
        Name = displayName ?? Path.GetFileName(fullPath);
        if (isDirectory) Children.Add(Placeholder());
    }

    ProjectNodeViewModel() { Name = "…"; FullPath = ""; IsPlaceholder = true; }

    static ProjectNodeViewModel Placeholder() => new();

    public string Name { get; }
    public string FullPath { get; }
    public bool IsDirectory { get; }
    public bool IsPlaceholder { get; }
    public ProjectItem? Project { get; }
    public bool IsProjectRoot => Project != null;
    public bool IsDim => !IsDirectory && !FullPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    public string IconKind =>
    IsProjectRoot ? "Box"
    : IsDirectory ? "Folder"
    : FullPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? "FileCode"
    : "File";
    public ObservableCollection<ProjectNodeViewModel> Children { get; } = new();

    public bool IsExpanded
    {
        get => _expanded;
        set
        {
            if (Set(ref _expanded, value) && value) EnsureLoaded();
        }
    }

    public void EnsureLoaded()
    {
        if (_loaded || !IsDirectory) return;
        _loaded = true;
        Children.Clear();

        try
        {
            var dirs = Directory.EnumerateDirectories(FullPath)
                .Where(d => !Hidden.Contains(Path.GetFileName(d)) && !Path.GetFileName(d).StartsWith('.'))
                .OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase);
            foreach (var d in dirs) Children.Add(new ProjectNodeViewModel(d, true));

            var files = Directory.EnumerateFiles(FullPath)
                .Where(f => !Path.GetFileName(f).StartsWith('.'))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
            foreach (var f in files) Children.Add(new ProjectNodeViewModel(f, false));
        }
        catch (Exception)
        {
            // Unreadable directory: show it empty.
        }
    }

    public void Refresh()
    {
        if (!IsDirectory) return;
        _loaded = false;
        Children.Clear();
        if (_expanded) EnsureLoaded();
        else Children.Add(Placeholder());
    }

    public ProjectNodeViewModel? Find(string path, StringComparison comparison)
    {
        if (string.Equals(FullPath, path, comparison)) return this;
        if (!IsDirectory || !_loaded) return null;
        foreach (var child in Children)
        {
            var hit = child.Find(path, comparison);
            if (hit != null) return hit;
        }
        return null;
    }
}
