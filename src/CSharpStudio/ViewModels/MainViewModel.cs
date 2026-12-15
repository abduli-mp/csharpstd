using System.Collections.ObjectModel;
using Avalonia.Threading;
using CSharpStudio.Build;
using CSharpStudio.Language;
using CSharpStudio.Models;
using CSharpStudio.Services;

namespace CSharpStudio.ViewModels;

/// <summary>Application state and non-visual commands. Dialogs and editor wiring live in the view.</summary>
public sealed class MainViewModel : ObservableObject
{
    static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    readonly SettingsService _store;
    CancellationTokenSource? _buildCts;
    readonly DispatcherTimer _autoSaveTimer = new();
    ManagedProcess? _process;
    ProjectItem? _startup;
    EditorTabViewModel? _active;
    string _status = "Ready";
    string _sdkText = ".NET SDK: detecting…";
    bool _isBuilding,
        _isRunning;
    public bool SdkMissing { get; private set; }
    int _line = 1,
        _column = 1;

    public MainViewModel(SettingsService store)
    {
        _store = store;
        Tabs.CollectionChanged += (_, _) =>
        {
            Raise(nameof(HasTabs));
            Raise(nameof(HasNoTabs));
        };
        Problems.CollectionChanged += (_, _) => Raise(nameof(ProblemsHeader));
        BuildErrors.CollectionChanged += (_, _) => Raise(nameof(BuildHeader));
        References.CollectionChanged += (_, _) => Raise(nameof(ReferencesHeader));
        _autoSaveTimer.Tick += async (_, _) =>
        {
            _autoSaveTimer.Stop();
            await SaveAllAsync();
        };
    }

    // ------------------------------------------------------------------ services & collections

    public AppSettings Settings => _store.Settings;

    public void SaveSettings() => _store.Save();

    public string SettingsFilePath => _store.FilePath;

    public DotnetService Dotnet { get; } = new();
    public RoslynService Roslyn { get; } = new();
    public OutputService Output { get; } = new();

    public ObservableCollection<ProjectNodeViewModel> Roots { get; } = new();
    public ObservableCollection<ProjectItem> Projects { get; } = new();
    public ObservableCollection<EditorTabViewModel> Tabs { get; } = new();
    public ObservableCollection<LocationItem> Problems { get; } = new();
    public ObservableCollection<LocationItem> BuildErrors { get; } = new();
    public ObservableCollection<LocationItem> References { get; } = new();
    public string[] Configurations { get; } = { "Debug", "Release" };

    public string? SolutionPath { get; private set; }
    public event Action? RecentChanged;
    public event Action<int>? BottomPanelRequested;

    public event Action? ConsoleRequested;

    // ------------------------------------------------------------------ bindable state

    public string Configuration
    {
        get => Settings.Configuration;
        set
        {
            if (Settings.Configuration != value && value != null)
            {
                Settings.Configuration = value;
                Raise();
            }
        }
    }

    public ProjectItem? StartupProject
    {
        get => _startup;
        set
        {
            if (Set(ref _startup, value))
                RaiseRunState();
        }
    }

    public EditorTabViewModel? ActiveTab
    {
        get => _active;
        set
        {
            if (Set(ref _active, value))
                Raise(nameof(WindowTitle));
        }
    }

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }
    public string SdkText
    {
        get => _sdkText;
        private set => Set(ref _sdkText, value);
    }
    public string Position => $"Ln {_line}, Col {_column}";

    public bool IsBuilding
    {
        get => _isBuilding;
        private set
        {
            if (Set(ref _isBuilding, value))
                RaiseRunState();
        }
    }
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (Set(ref _isRunning, value))
                RaiseRunState();
        }
    }
    public bool IsBusy => IsBuilding || IsRunning;
    public bool CanBuild => !IsBusy && (StartupProject != null);
    public bool CanRun => CanBuild;
    public bool CanStop => IsBusy;

    public bool HasTabs => Tabs.Count > 0;
    public bool HasNoTabs => Tabs.Count == 0;
    public string WindowTitle =>
        ActiveTab == null ? "CSharp Studio" : $"{ActiveTab.Title} — CSharp Studio";
    public string ProblemsHeader => $"Problems ({Problems.Count})";
    public string BuildHeader => $"Build ({BuildErrors.Count})";
    public string ReferencesHeader => $"References ({References.Count})";

    void RaiseRunState()
    {
        Raise(nameof(IsBusy));
        Raise(nameof(CanBuild));
        Raise(nameof(CanRun));
        Raise(nameof(CanStop));
    }

    public void SetCaret(int line, int column)
    {
        _line = line;
        _column = column;
        Raise(nameof(Position));
    }

    public async Task DetectSdkAsync()
    {
        var version = await Dotnet.DetectSdkAsync();
        SdkMissing = version == null;
        Raise(nameof(SdkMissing));
        SdkText = version == null ? ".NET SDK not found" : $".NET SDK {version}";
        if (version == null)
            Status = "No .NET SDK found. Use Tools → Install .NET SDK.";
    }

    public async Task InstallSdkAsync()
    {
        if (IsBusy)
            return;
        IsBuilding = true;
        BottomPanelRequested?.Invoke(0);
        Output.Clear();
        Status = "Installing the .NET SDK…";
        bool ok;
        try
        {
            ok = await Dotnet.InstallSdkAsync("10.0", Output.Write, CancellationToken.None);
        }
        finally
        {
            IsBuilding = false;
        }
        await DetectSdkAsync();
        Status = ok ? ".NET SDK installed." : "SDK installation failed (see Output).";
    }

    // ------------------------------------------------------------------ projects

    public async Task<bool> OpenProjectAsync(string path)
    {
        try
        {
            path = Path.GetFullPath(path);
            var projectFiles = new List<string>();

            if (Directory.Exists(path))
            {
                var sln = Directory
                    .EnumerateFiles(path, "*.sln")
                    .Concat(Directory.EnumerateFiles(path, "*.slnx"))
                    .FirstOrDefault();
                if (sln != null)
                    return await OpenProjectAsync(sln);
                projectFiles.AddRange(Directory.EnumerateFiles(path, "*.csproj"));
                if (projectFiles.Count == 0)
                {
                    Status = "No .csproj or .sln found in that folder.";
                    return false;
                }
            }
            else if (
                path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
            )
            {
                SolutionPath = path;
                projectFiles.AddRange(SolutionParser.GetProjectFiles(path));
                if (projectFiles.Count == 0)
                {
                    Status = "The solution contains no C# projects.";
                    return false;
                }
            }
            else if (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                projectFiles.Add(path);
            }
            else
            {
                Status = "Unsupported project type: " + Path.GetFileName(path);
                return false;
            }

            foreach (var file in projectFiles)
                await AddProjectAsync(file);
            AddRecent(path);
            Status = $"Opened {Path.GetFileName(path)}";
            return true;
        }
        catch (Exception ex)
        {
            Status = "Could not open project: " + ex.Message;
            return false;
        }
    }

    async Task AddProjectAsync(string csproj)
    {
        csproj = Path.GetFullPath(csproj);
        if (Projects.Any(p => string.Equals(p.ProjectFile, csproj, PathComparison)))
            return;

        var item = new ProjectItem
        {
            Name = Path.GetFileNameWithoutExtension(csproj),
            ProjectFile = csproj,
            Directory = Path.GetDirectoryName(csproj)!,
        };
        Projects.Add(item);
        var root = new ProjectNodeViewModel(item.Directory, true, item.Name, item)
        {
            IsExpanded = true,
        };
        Roots.Add(root);
        StartupProject ??= item;

        await Task.Run(() => Roslyn.OpenProject(csproj));
    }

    public async Task<bool> CreateProjectAsync(string name, string parentDirectory)
    {
        if (IsBusy)
            return false;
        IsBuilding = true;
        Output.Clear();
        Status = $"Creating project {name}…";
        BottomPanelRequested?.Invoke(0);
        try
        {
            _buildCts = new CancellationTokenSource();
            var csproj = await Dotnet.CreateConsoleProjectAsync(
                name,
                parentDirectory,
                Output.Write,
                _buildCts.Token
            );
            if (csproj == null)
            {
                Status = "Project creation failed (see Output).";
                return false;
            }

            Settings.LastProjectDirectory = parentDirectory;
            await AddProjectAsync(csproj);
            StartupProject = Projects.First(p =>
                string.Equals(p.ProjectFile, Path.GetFullPath(csproj), PathComparison)
            );
            AddRecent(csproj);
            await OpenFileAsync(Path.Combine(Path.GetDirectoryName(csproj)!, "Program.cs"));
            Status = $"Created {name}";
            return true;
        }
        finally
        {
            _buildCts = null;
            IsBuilding = false;
        }
    }

    public void CloseProject(ProjectItem project)
    {
        Projects.Remove(project);
        var root = Roots.FirstOrDefault(r => r.Project == project);
        if (root != null)
            Roots.Remove(root);
        Roslyn.CloseProject(project.ProjectFile);
        if (StartupProject == project)
            StartupProject = Projects.FirstOrDefault();
        if (Projects.Count == 0)
            SolutionPath = null;
    }

    public ProjectItem? ProjectFor(string path) =>
        Projects
            .Where(p => IsUnder(path, p.Directory))
            .OrderByDescending(p => p.Directory.Length)
            .FirstOrDefault();

    static bool IsUnder(string path, string directory)
    {
        var dir = directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path.StartsWith(dir, PathComparison);
    }

    public void RefreshDirectory(string directory)
    {
        foreach (var root in Roots)
        {
            var node = root.Find(directory, PathComparison);
            if (node != null)
            {
                node.Refresh();
                return;
            }
        }
    }

    void AddRecent(string path)
    {
        var list = Settings.RecentProjects;
        list.RemoveAll(p => string.Equals(p, path, PathComparison));
        list.Insert(0, path);
        if (list.Count > 10)
            list.RemoveRange(10, list.Count - 10);
        RecentChanged?.Invoke();
    }

    // ------------------------------------------------------------------ files & tabs

    public async Task<EditorTabViewModel?> OpenFileAsync(string path)
    {
        path = Path.GetFullPath(path);
        var existing = Tabs.FirstOrDefault(t => string.Equals(t.FilePath, path, PathComparison));
        if (existing != null)
        {
            ActiveTab = existing;
            return existing;
        }

        string text;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 8 * 1024 * 1024)
            {
                Status = $"{info.Name} is too large to open (> 8 MB).";
                return null;
            }
            text = await File.ReadAllTextAsync(path);
        }
        catch (Exception ex)
        {
            Status = "Could not open file: " + ex.Message;
            return null;
        }

        if (text.Contains('\0'))
        {
            Status = $"{Path.GetFileName(path)} looks like a binary file.";
            return null;
        }

        var tab = new EditorTabViewModel(path, text);
        tab.Edited += OnTabEdited;
        Tabs.Add(tab);
        ActiveTab = tab;
        return tab;
    }

    public async Task<bool> SaveAsync(EditorTabViewModel? tab)
    {
        if (tab == null)
            return false;
        try
        {
            var revision = tab.Revision;
            var text = tab.Document.Text;
            await File.WriteAllTextAsync(tab.FilePath, text);
            tab.MarkClean(revision);
            if (tab.IsCSharp)
                Roslyn.SetText(tab.FilePath, text);
            Status = $"Saved {tab.Title}";
            return true;
        }
        catch (Exception ex)
        {
            Status = $"Could not save {tab.Title}: {ex.Message}";
            return false;
        }
    }

    public async Task SaveAllAsync()
    {
        foreach (var tab in Tabs.Where(t => t.IsDirty).ToList())
            await SaveAsync(tab);
    }

    void OnTabEdited()
    {
        if (Settings.AutoSave != "AfterDelay")
            return;
        _autoSaveTimer.Interval = TimeSpan.FromMilliseconds(
            Math.Max(500, Settings.AutoSaveDelayMs)
        );
        _autoSaveTimer.Stop();
        _autoSaveTimer.Start();
    }

    public async Task AutoSaveOnFocusLossAsync()
    {
        if (Settings.AutoSave == "OnFocusLoss")
            await SaveAllAsync();
    }

    public void CloseTab(EditorTabViewModel tab, bool discardChanges)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
            return;
        Tabs.RemoveAt(index);
        tab.Edited -= OnTabEdited;

        if (discardChanges && tab.IsCSharp && File.Exists(tab.FilePath))
        {
            try
            {
                Roslyn.SetText(tab.FilePath, File.ReadAllText(tab.FilePath));
            }
            catch (Exception)
            { /* keep editor text */
            }
        }

        if (ActiveTab == tab)
            ActiveTab = Tabs.Count == 0 ? null : Tabs[Math.Min(index, Tabs.Count - 1)];
    }

    public async Task<EditorTabViewModel?> CreateCSharpFileAsync(string directory, string name)
    {
        if (!name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            name += ".cs";
        var path = Path.Combine(directory, name);

        if (!File.Exists(path))
        {
            var ns = (ProjectFor(path)?.Name ?? "MyApp").Replace('-', '_').Replace(' ', '_');
            var cls = Path.GetFileNameWithoutExtension(name).Replace('-', '_').Replace(' ', '_');
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path, $"namespace {ns};\n\npublic class {cls}\n{{\n}}\n");
            RefreshDirectory(directory);
        }
        return await OpenFileAsync(path);
    }

    public void ShowProblems(IReadOnlyList<DiagnosticItem> items, string path)
    {
        Problems.Clear();
        foreach (var d in items)
            Problems.Add(
                new LocationItem(
                    path,
                    d.Line,
                    d.Column,
                    d.Message,
                    d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error
                        ? "error"
                        : "warning",
                    d.Id
                )
            );
    }

    // ------------------------------------------------------------------ build / run

    public async Task<bool> BuildAsync(bool solution = false)
    {
        if (IsBusy)
            return false;
        var target = solution ? SolutionPath : StartupProject?.ProjectFile;
        if (target == null)
        {
            Status = solution ? "No solution is open." : "No project selected.";
            return false;
        }

        await SaveAllAsync();
        IsBuilding = true;
        BuildErrors.Clear();
        Output.Clear();
        Status = "Building…";
        BottomPanelRequested?.Invoke(0);
        Output.Write($"> dotnet build {Path.GetFileName(target)} -c {Configuration}\n");

        _buildCts = new CancellationTokenSource();
        var token = _buildCts.Token;
        BuildResult result;
        try
        {
            result = await Dotnet.BuildAsync(target, Configuration, Output.Write, token);
        }
        finally
        {
            _buildCts = null;
        }

        foreach (var d in result.Diagnostics)
            BuildErrors.Add(d);
        var errors = result.Diagnostics.Count(d => d.IsError);
        var warnings = result.Diagnostics.Count(d => d.IsWarning);

        if (token.IsCancellationRequested)
            Status = "Build cancelled.";
        else if (result.Success)
            Status = $"Build succeeded ({warnings} warning(s)).";
        else
            Status = $"Build failed: {errors} error(s), {warnings} warning(s).";
        Output.Write($"\n[{Status}]\n");

        if (!result.Success && errors > 0)
            BottomPanelRequested?.Invoke(2);

        var projects = solution ? Projects.ToList() : new List<ProjectItem> { StartupProject! };
        await Task.Run(() =>
        {
            foreach (var p in projects)
                Roslyn.RefreshProjectReferences(p.ProjectFile);
        });

        IsBuilding = false;
        return result.Success && !token.IsCancellationRequested;
    }

    public async Task RunAsync()
    {
        if (IsBusy)
            return;
        var project = StartupProject;
        if (project == null)
        {
            Status = "No project selected.";
            return;
        }
        if (!await BuildAsync())
            return;

        var target = await Dotnet.GetRunTargetAsync(project.ProjectFile, Configuration);
        if (target is { IsExecutable: false })
        {
            Output.Write("This project builds a library; there is nothing to run.\n");
            Status = "Project is a library.";
            return;
        }

        IEnumerable<string> args =
            target != null
                ? new[] { target.TargetPath }
                : new[]
                {
                    "run",
                    "--project",
                    project.ProjectFile,
                    "-c",
                    Configuration,
                    "--no-build",
                };

        Output.Write($"\n> run {project.Name}\n");
        ManagedProcess process;
        try
        {
            process = ManagedProcess.Start(
                Dotnet.Executable,
                args,
                project.Directory,
                Output.Write
            );
        }
        catch (Exception ex)
        {
            Output.Write("Could not start the program: " + ex.Message + "\n");
            Status = "Run failed.";
            return;
        }

        _process = process;
        IsRunning = true;
        Status = $"Running {project.Name}…";
        BottomPanelRequested?.Invoke(0);
        ConsoleRequested?.Invoke();

        var code = await process.Completed;
        _process = null;
        process.Dispose();
        IsRunning = false;
        Status = $"{project.Name} exited with code {code}.";
        Output.Write($"\n[{project.Name} exited with code {code}]\n");
    }

    public void Stop()
    {
        _buildCts?.Cancel();
        _process?.Kill();
    }

    public async Task SendInputAsync(string text)
    {
        var process = _process;
        if (process == null)
            return;
        Output.Write(text + "\n");
        await process.WriteLineAsync(text);
    }

    public void SendEof() => _process?.CloseInput();

    // ------------------------------------------------------------------ NuGet / references

    async Task<int> RunToolAsync(ProjectItem project, params string[] args)
    {
        BottomPanelRequested?.Invoke(0);
        Output.Write($"> dotnet {string.Join(' ', args)}\n");
        var code = await Dotnet.RunToolAsync(
            project.Directory,
            args,
            Output.Write,
            CancellationToken.None
        );
        Output.Write($"\n[exit code {code}]\n");
        if (code == 0)
            await Task.Run(() => Roslyn.RefreshProjectReferences(project.ProjectFile));
        return code;
    }

    public Task<int> AddPackageAsync(ProjectItem project, string id, string? version) =>
        string.IsNullOrWhiteSpace(version)
            ? RunToolAsync(project, "add", project.ProjectFile, "package", id)
            : RunToolAsync(
                project,
                "add",
                project.ProjectFile,
                "package",
                id,
                "--version",
                version
            );

    public Task<int> RemovePackageAsync(ProjectItem project, string id) =>
        RunToolAsync(project, "remove", project.ProjectFile, "package", id);

    public Task<int> AddProjectReferenceAsync(ProjectItem project, ProjectItem reference) =>
        RunToolAsync(project, "add", project.ProjectFile, "reference", reference.ProjectFile);

    public async Task<string> SearchPackagesAsync(string term)
    {
        var (_, text) = await Dotnet.CaptureAsync(
            Path.GetTempPath(),
            new[] { "package", "search", term, "--take", "20" }
        );
        return text;
    }

    public async Task<string> ListPackagesAsync(ProjectItem project)
    {
        var (_, text) = await Dotnet.CaptureAsync(
            project.Directory,
            new[] { "list", project.ProjectFile, "package" }
        );
        return text;
    }

    // ------------------------------------------------------------------ session

    public void CaptureSession(double width, double height)
    {
        var s = Settings.Session;
        s.Solution = SolutionPath;
        s.Projects = Projects.Select(p => p.ProjectFile).ToList();
        s.OpenFiles = Tabs.Select(t => t.FilePath).ToList();
        s.ActiveFile = ActiveTab?.FilePath;
        s.StartupProject = StartupProject?.ProjectFile;
        s.Width = width;
        s.Height = height;
    }

    public async Task RestoreSessionAsync()
    {
        var s = Settings.Session;
        if (!string.IsNullOrEmpty(s.Solution) && File.Exists(s.Solution))
            await OpenProjectAsync(s.Solution);
        foreach (var p in s.Projects.Where(File.Exists))
            await OpenProjectAsync(p);

        foreach (var f in s.OpenFiles.Where(File.Exists))
            await OpenFileAsync(f);
        if (s.ActiveFile != null)
            ActiveTab = Tabs.FirstOrDefault(t =>
                string.Equals(t.FilePath, s.ActiveFile, PathComparison)
            ) ?? ActiveTab;

        if (s.StartupProject != null)
            StartupProject = Projects.FirstOrDefault(p =>
                string.Equals(p.ProjectFile, s.StartupProject, PathComparison)
            ) ?? StartupProject;
        Status = "Ready";
    }

    public void Shutdown()
    {
        Stop();
        Dotnet.ShutdownBuildServers();
        Roslyn.Dispose();
    }
}
