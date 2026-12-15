using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CSharpStudio.Editor;
using CSharpStudio.Models;
using CSharpStudio.ViewModels;

namespace CSharpStudio.Views;

public partial class MainWindow : Window
{
    readonly MainViewModel _vm;
    readonly EditorController _editor;
    readonly FindReplace _find;
    bool _closeConfirmed;

    // Required by the Avalonia previewer / XAML loader.
    public MainWindow()
        : this(new MainViewModel(new Services.SettingsService())) { }

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = vm;

        Width = Math.Clamp(vm.Settings.Session.Width, 820, 4000);
        Height = Math.Clamp(vm.Settings.Session.Height, 520, 3000);

        _editor = new EditorController(
            CodeEditor,
            vm.Roslyn,
            HoverPopup,
            HoverText,
            SigPopup,
            SigText
        );
        _find = new FindReplace(CodeEditor);

        _editor.DiagnosticsUpdated += (items, path) =>
        {
            if (
                _vm.ActiveTab != null
                && string.Equals(_vm.ActiveTab.FilePath, path, StringComparison.Ordinal)
            )
                _vm.ShowProblems(items, path);
        };
        _editor.CaretMoved += (line, col) => _vm.SetCaret(line, col);

        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveTab))
            {
                _vm.Problems.Clear();
                _editor.Attach(_vm.ActiveTab);
            }
            else if (e.PropertyName == nameof(MainViewModel.IsRunning))
            {
                OutputHost.SetRunning(_vm.IsRunning);
            }
        };
        _vm.Output.TextAppended += OutputHost.Append;
        _vm.Output.Cleared += OutputHost.Clear;
        _vm.BottomPanelRequested += i => BottomTabs.SelectedIndex = i;
        _vm.RecentChanged += RebuildRecentMenu;
        OutputHost.InputSubmitted += text => _ = _vm.SendInputAsync(text);
        OutputHost.EofRequested += _vm.SendEof;
        _vm.ConsoleRequested += ShowConsole;
        OutputHost.InterruptRequested += _vm.Stop;

        Opened += OnOpened;
        Deactivated += async (_, _) => await _vm.AutoSaveOnFocusLossAsync();
        Closing += OnClosing;
    }

    async void OnOpened(object? sender, EventArgs e)
    {
        try
        {
            ApplySettings();
            RebuildRecentMenu();

            // Warm Roslyn in the background so the first completion is not a cold start.
            _ = Task.Run(() => _vm.Roslyn.WarmUp());
            await _vm.RestoreSessionAsync();
            _editor.Attach(_vm.ActiveTab);

            await _vm.DetectSdkAsync();
            if (
                _vm.SdkMissing
                && await Dialogs.ConfirmAsync(
                    this,
                    ".NET SDK needed",
                    "CSharp Studio needs the .NET SDK to build and run projects. Download and install it now (about 200 MB, into your user folder)?",
                    "Install",
                    "Not now"
                ) == 0
            )
                await _vm.InstallSdkAsync();
        }
        catch (Exception ex)
        {
            _vm.Status = "Startup error: " + ex.Message;
        }
    }

    void ShowConsole()
    {
        BottomTabs.SelectedIndex = 0;
        var row = RightGrid.RowDefinitions[2];
        if (row.ActualHeight < 160)
            row.Height = new GridLength(280); // re-open if collapsed
        OutputHost.FocusInput();
    }

    // ------------------------------------------------------------------ settings & shortcuts

    void ApplySettings()
    {
        var s = _vm.Settings;
        App.ApplyTheme(s.Theme);
        _editor.ApplySettings(s);
        OutputHost.ApplyStyle(s);
        ApplyShortcuts();
    }

    void ApplyShortcuts()
    {
        KeyBindings.Clear();
        var gestures = new Dictionary<string, KeyGesture>();
        foreach (var (command, text) in _vm.Settings.Shortcuts)
        {
            try
            {
                gestures[command] = KeyGesture.Parse(text);
            }
            catch (Exception)
            { /* ignore invalid entries */
            }
        }

        foreach (var (command, gesture) in gestures)
        {
            var cmd = command;
            KeyBindings.Add(
                new KeyBinding
                {
                    Gesture = gesture,
                    Command = new RelayCommand(() => _ = RunCommandAsync(cmd)),
                }
            );
        }

        void Walk(IEnumerable<object?> items)
        {
            foreach (var item in items.OfType<MenuItem>())
            {
                if (item.Tag is string tag)
                    item.InputGesture = gestures.GetValueOrDefault(tag);
                Walk(item.Items.Cast<object?>());
            }
        }
        Walk(MainMenu.Items.Cast<object?>());
    }

    void RebuildRecentMenu()
    {
        var items = _vm
            .Settings.RecentProjects.Select(path =>
            {
                var item = new MenuItem { Header = Path.GetFileName(path), Tag = path };
                ToolTip.SetTip(item, path);
                item.Click += async (_, _) => await _vm.OpenProjectAsync(path);
                return item;
            })
            .ToList();
        RecentMenu.ItemsSource = items;
        RecentMenu.IsEnabled = items.Count > 0;
    }

    // ------------------------------------------------------------------ command dispatch

    async void OnCommand(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is string cmd)
            await RunCommandAsync(cmd);
    }

    async Task RunCommandAsync(string cmd)
    {
        try
        {
            await ExecuteAsync(cmd);
        }
        catch (Exception ex)
        {
            _vm.Status = $"{cmd} failed: {ex.Message}";
        }
    }

    async Task ExecuteAsync(string cmd)
    {
        switch (cmd)
        {
            case "NewProject":
                await NewProjectAsync();
                break;
            case "NewFile":
                await NewFileAsync(null);
                break;
            case "NewFileHere":
                await NewFileAsync(SelectedDirectory());
                break;
            case "OpenProject":
                await OpenProjectAsync();
                break;
            case "OpenFolder":
                await OpenFolderAsync();
                break;
            case "OpenFile":
                await OpenFileAsync();
                break;
            case "Save":
                await _vm.SaveAsync(_vm.ActiveTab);
                break;
            case "SaveAll":
                await _vm.SaveAllAsync();
                break;
            case "CloseTab":
                if (_vm.ActiveTab != null)
                    await CloseTabAsync(_vm.ActiveTab);
                break;
            case "Exit":
                Close();
                break;

            case "Undo":
                if (_vm.ActiveTab?.Document.UndoStack.CanUndo == true)
                    _vm.ActiveTab.Document.UndoStack.Undo();
                break;
            case "Redo":
                if (_vm.ActiveTab?.Document.UndoStack.CanRedo == true)
                    _vm.ActiveTab.Document.UndoStack.Redo();
                break;
            case "Cut":
                CodeEditor.Cut();
                break;
            case "Copy":
                CodeEditor.Copy();
                break;
            case "Paste":
                CodeEditor.Paste();
                break;
            case "SelectAll":
                CodeEditor.SelectAll();
                break;

            case "Find":
                ShowFind(replace: false);
                break;
            case "Replace":
                ShowFind(replace: true);
                break;
            case "Format":
                if (await _editor.FormatAsync())
                    _vm.Status = "Document formatted.";
                break;
            case "GoToDefinition":
                await GoToDefinitionAsync();
                break;
            case "FindReferences":
                await FindReferencesAsync();
                break;
            case "Complete":
                _editor.TriggerCompletion();
                break;
            case "SignatureHelp":
                _editor.TriggerSignatureHelp();
                break;

            case "Build":
                await _vm.BuildAsync();
                break;
            case "BuildSolution":
                await _vm.BuildAsync(solution: true);
                break;
            case "Run":
                await _vm.RunAsync();
                break;
            case "Stop":
                _vm.Stop();
                break;
            case "ClearOutput":
                _vm.Output.Clear();
                break;

            case "AddPackage":
                await AddPackageAsync();
                break;
            case "AddReference":
                await AddReferenceAsync();
                break;
            case "CloseProject":
                CloseProject(_vm.StartupProject);
                break;
            case "CloseProjectNode":
                CloseProject(SelectedProject());
                break;
            case "SetStartup":
                if (SelectedProject() is { } p)
                    _vm.StartupProject = p;
                break;
            case "RefreshNode":
                RefreshSelected();
                break;

            case "Settings":
                await SettingsAsync();
                break;
            case "About":
                await AboutAsync();
                break;
        }
    }

    // ------------------------------------------------------------------ project & file commands

    async Task NewProjectAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = "Choose the folder that will contain the new project",
                AllowMultiple = false,
                SuggestedStartLocation =
                    _vm.Settings.LastProjectDirectory is { } last && Directory.Exists(last)
                        ? await StorageProvider.TryGetFolderFromPathAsync(last)
                        : null,
            }
        );
        var parent = folders.FirstOrDefault()?.TryGetLocalPath();
        if (parent == null)
            return;

        var name = await Dialogs.PromptAsync(
            this,
            "New Console Project",
            "Project name:",
            "ConsoleApp1"
        );
        if (string.IsNullOrWhiteSpace(name))
            return;
        name = name.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_.]*$"))
        {
            await Dialogs.MessageAsync(
                this,
                "Invalid name",
                "Use letters, digits, '_' and '.', starting with a letter or '_'."
            );
            return;
        }
        if (Directory.Exists(Path.Combine(parent, name)))
        {
            await Dialogs.MessageAsync(
                this,
                "Folder exists",
                $"'{name}' already exists in that folder."
            );
            return;
        }
        await _vm.CreateProjectAsync(name, parent);
    }

    async Task NewFileAsync(string? directory)
    {
        directory ??=
            _vm.ActiveTab != null
                ? Path.GetDirectoryName(_vm.ActiveTab.FilePath)
                : _vm.StartupProject?.Directory;
        if (directory == null)
        {
            await Dialogs.MessageAsync(this, "New C# File", "Open or create a project first.");
            return;
        }
        var name = await Dialogs.PromptAsync(
            this,
            "New C# File",
            $"File name (in {directory}):",
            "Class1.cs"
        );
        if (string.IsNullOrWhiteSpace(name))
            return;
        await _vm.CreateCSharpFileAsync(directory, name.Trim());
    }

    async Task OpenProjectAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = "Open project or solution",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("C# projects and solutions")
                    {
                        Patterns = new[] { "*.csproj", "*.sln", "*.slnx" },
                    },
                },
            }
        );
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path != null)
            await _vm.OpenProjectAsync(path);
    }

    async Task OpenFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = "Open folder containing a .csproj or .sln",
                AllowMultiple = false,
            }
        );
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path != null)
            await _vm.OpenProjectAsync(path);
    }

    async Task OpenFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions { Title = "Open file", AllowMultiple = true }
        );
        foreach (var f in files)
        {
            if (f.TryGetLocalPath() is { } path)
                await _vm.OpenFileAsync(path);
        }
    }

    async Task<bool> CloseTabAsync(EditorTabViewModel tab)
    {
        var discard = false;
        if (tab.IsDirty)
        {
            var choice = await Dialogs.ConfirmAsync(
                this,
                "Unsaved changes",
                $"Save changes to {tab.Title}?",
                "Save",
                "Don't save",
                "Cancel"
            );
            if (choice is 2 or -1)
                return false;
            if (choice == 0)
            {
                if (!await _vm.SaveAsync(tab))
                    return false;
            }
            else
                discard = true;
        }
        _vm.CloseTab(tab, discard);
        return true;
    }

    void CloseProject(ProjectItem? project)
    {
        if (project != null)
            _vm.CloseProject(project);
    }

    async Task AddPackageAsync()
    {
        var project = SelectedProject() ?? _vm.StartupProject;
        if (project == null)
        {
            _vm.Status = "No project selected.";
            return;
        }
        await Dialogs.ShowNuGetAsync(this, _vm, project);
    }

    async Task AddReferenceAsync()
    {
        var project = SelectedProject() ?? _vm.StartupProject;
        if (project == null)
        {
            _vm.Status = "No project selected.";
            return;
        }
        var others = _vm.Projects.Where(p => p != project).ToList();
        if (others.Count == 0)
        {
            await Dialogs.MessageAsync(
                this,
                "Add Project Reference",
                "Open a second project first."
            );
            return;
        }
        var target = await Dialogs.ChooseAsync(
            this,
            "Add Project Reference",
            $"Reference from {project.Name} to:",
            others
        );
        if (target != null)
            await _vm.AddProjectReferenceAsync(project, target);
    }

    async Task SettingsAsync()
    {
        if (await Dialogs.ShowSettingsAsync(this, _vm.Settings))
        {
            _vm.SaveSettings();
            ApplySettings();
        }
    }

    async Task AboutAsync()
    {
        var text =
            $"CSharp Studio (demo)\n\nRuntime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}\n"
            + $"{_vm.SdkText}\nSettings: {_vm.SettingsFilePath}\n\nA lightweight C# IDE built on Avalonia, AvaloniaEdit and Roslyn.";
        await Dialogs.MessageAsync(this, "About", text);
    }

    // ------------------------------------------------------------------ navigation

    async Task GoToDefinitionAsync()
    {
        var result = await _editor.GoToDefinitionAsync();
        if (result == null)
            return;
        if (result.FilePath == null)
        {
            _vm.Status = result.Message ?? "No definition found.";
            return;
        }
        await OpenLocationAsync(result.FilePath, result.Line, result.Column);
    }

    async Task FindReferencesAsync()
    {
        var items = await _editor.FindReferencesAsync();
        _vm.References.Clear();
        foreach (var i in items)
            _vm.References.Add(i);
        _vm.Status =
            items.Count == 0 ? "No references found." : $"{items.Count} reference(s) found.";
        BottomTabs.SelectedIndex = 3;
    }

    async Task OpenLocationAsync(string path, int line, int column)
    {
        var tab = await _vm.OpenFileAsync(path);
        if (tab == null)
            return;
        Dispatcher.UIThread.Post(() => _editor.GoTo(line, column), DispatcherPriority.Loaded);
    }

    async void OnLocationDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as ListBox)?.SelectedItem is LocationItem item && item.FilePath.Length > 0)
            await OpenLocationAsync(item.FilePath, item.Line, item.Column);
    }

    // ------------------------------------------------------------------ explorer

    ProjectNodeViewModel? SelectedNode() => Explorer.SelectedItem as ProjectNodeViewModel;

    ProjectItem? SelectedProject()
    {
        var node = SelectedNode();
        if (node == null)
            return null;
        return node.Project ?? _vm.ProjectFor(node.FullPath);
    }

    string? SelectedDirectory()
    {
        var node = SelectedNode();
        if (node == null)
            return null;
        return node.IsDirectory ? node.FullPath : Path.GetDirectoryName(node.FullPath);
    }

    void RefreshSelected()
    {
        var dir = SelectedDirectory();
        if (dir != null)
            _vm.RefreshDirectory(dir);
    }

    async void OnExplorerDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (SelectedNode() is { IsDirectory: false, IsPlaceholder: false } node)
            await _vm.OpenFileAsync(node.FullPath);
    }

    // ------------------------------------------------------------------ tabs

    async void OnCloseTabClicked(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as Control)?.DataContext is EditorTabViewModel tab)
            await CloseTabAsync(tab);
    }

    // ------------------------------------------------------------------ find / replace

    void ShowFind(bool replace)
    {
        FindBar.IsVisible = true;
        ReplaceRow.IsVisible = replace;
        var selection =
            CodeEditor.Document == null
                ? ""
                : CodeEditor.Document.GetText(
                    CodeEditor.SelectionStart,
                    CodeEditor.SelectionLength
                );
        if (selection.Length > 0 && !selection.Contains('\n'))
            FindBox.Text = selection;
        FindBox.Focus();
        FindBox.SelectAll();
    }

    void OnFindKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseFind();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (sender == ReplaceBox)
                OnReplace(sender, e);
            else
                DoFind(forward: !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
        }
    }

    void DoFind(bool forward)
    {
        _find.MatchCase = MatchCaseBox.IsChecked == true;
        if (!_find.FindNext(FindBox.Text ?? "", forward))
            _vm.Status = "No matches.";
    }

    void OnFindNext(object? sender, RoutedEventArgs e) => DoFind(true);

    void OnFindPrev(object? sender, RoutedEventArgs e) => DoFind(false);

    void OnFindClose(object? sender, RoutedEventArgs e) => CloseFind();

    void CloseFind()
    {
        FindBar.IsVisible = false;
        _editor.FocusEditor();
    }

    void OnReplace(object? sender, RoutedEventArgs e)
    {
        _find.MatchCase = MatchCaseBox.IsChecked == true;
        if (!_find.ReplaceCurrent(FindBox.Text ?? "", ReplaceBox.Text ?? ""))
            _vm.Status = "No more matches.";
    }

    void OnReplaceAll(object? sender, RoutedEventArgs e)
    {
        _find.MatchCase = MatchCaseBox.IsChecked == true;
        var n = _find.ReplaceAll(FindBox.Text ?? "", ReplaceBox.Text ?? "");
        _vm.Status = n == 0 ? "No matches." : $"Replaced {n} occurrence(s).";
    }

    // ------------------------------------------------------------------ closing

    async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed)
            return;

        if (_vm.Tabs.Any(t => t.IsDirty))
        {
            e.Cancel = true;
            var choice = await Dialogs.ConfirmAsync(
                this,
                "Unsaved changes",
                "Some files have unsaved changes.",
                "Save all",
                "Discard",
                "Cancel"
            );
            if (choice is 2 or -1)
                return;
            if (choice == 0)
                await _vm.SaveAllAsync();
        }
        else
        {
            e.Cancel = true;
        }

        _vm.CaptureSession(Width, Height);
        _vm.SaveSettings();
        _editor.Dispose();
        _vm.Shutdown();
        _closeConfirmed = true;
        Close();
    }
}
