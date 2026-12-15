using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using CSharpStudio.Models;
using CSharpStudio.ViewModels;

namespace CSharpStudio.Views;

/// <summary>Small modal dialogs built in code; they inherit the active Fluent theme variant.</summary>
public static class Dialogs
{
    static Window Create(string title, Control content) =>
        new()
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
            Content = content,
        };

    static Button Make(string text, bool isDefault = false, bool isCancel = false) =>
        new()
        {
            Content = text,
            MinWidth = 84,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            IsDefault = isDefault,
            IsCancel = isCancel,
        };

    static StackPanel ButtonRow(params Button[] buttons)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        foreach (var b in buttons)
            row.Children.Add(b);
        return row;
    }

    public static async Task<string?> PromptAsync(
        Window owner,
        string title,
        string label,
        string initial = ""
    )
    {
        var box = new TextBox { Text = initial, MinWidth = 380 };
        var ok = Make("OK", isDefault: true);
        var cancel = Make("Cancel", isCancel: true);
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = label });
        panel.Children.Add(box);
        panel.Children.Add(ButtonRow(ok, cancel));

        var win = Create(title, panel);
        ok.Click += (_, _) => win.Close(box.Text);
        cancel.Click += (_, _) => win.Close(null);
        win.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        return await win.ShowDialog<string?>(owner);
    }

    /// <summary>Shows a message with custom buttons; returns the index of the pressed button (-1 if closed).</summary>
    public static async Task<int> ConfirmAsync(
        Window owner,
        string title,
        string message,
        params string[] buttons
    )
    {
        var panel = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 14,
            MaxWidth = 460,
        };
        panel.Children.Add(
            new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap }
        );

        var win = Create(title, panel);
        var row = new List<Button>();
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var b = Make(
                buttons[i],
                isDefault: i == 0,
                isCancel: i == buttons.Length - 1 && buttons.Length > 1
            );
            b.Click += (_, _) => win.Close(index);
            row.Add(b);
        }
        panel.Children.Add(ButtonRow(row.ToArray()));
        return await win.ShowDialog<int?>(owner) ?? -1;
    }

    public static Task MessageAsync(Window owner, string title, string message) =>
        ConfirmAsync(owner, title, message, "OK");

    public static async Task<T?> ChooseAsync<T>(
        Window owner,
        string title,
        string label,
        IReadOnlyList<T> items
    )
        where T : class
    {
        var list = new ListBox
        {
            ItemsSource = items,
            MinWidth = 380,
            MaxHeight = 280,
            SelectedIndex = items.Count > 0 ? 0 : -1,
        };
        var ok = Make("OK", isDefault: true);
        var cancel = Make("Cancel", isCancel: true);
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = label });
        panel.Children.Add(list);
        panel.Children.Add(ButtonRow(ok, cancel));

        var win = Create(title, panel);
        ok.Click += (_, _) => win.Close(list.SelectedItem as T);
        cancel.Click += (_, _) => win.Close(null);
        list.DoubleTapped += (_, _) =>
        {
            if (list.SelectedItem != null)
                win.Close(list.SelectedItem as T);
        };
        return await win.ShowDialog<T?>(owner);
    }

    // ------------------------------------------------------------------ settings

    public static async Task<bool> ShowSettingsAsync(Window owner, AppSettings settings)
    {
        var theme = new ComboBox
        {
            ItemsSource = new[] { "Dark", "Light" },
            SelectedItem = settings.Theme,
            MinWidth = 160,
        };
        var font = new TextBox { Text = settings.FontFamily, MinWidth = 420 };
        var size = new NumericUpDown
        {
            Minimum = 8,
            Maximum = 36,
            Increment = 1,
            Value = (decimal)settings.FontSize,
            FormatString = "0",
            MinWidth = 120,
        };
        var tab = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 8,
            Increment = 1,
            Value = settings.TabWidth,
            FormatString = "0",
            MinWidth = 120,
        };

        var autosave = new ComboBox
        {
            ItemsSource = new[] { "Off", "After delay", "On focus loss" },
            MinWidth = 160,
            SelectedItem = settings.AutoSave switch
            {
                "AfterDelay" => "After delay",
                "OnFocusLoss" => "On focus loss",
                _ => "Off",
            },
        };
        var completion = new ComboBox
        {
            ItemsSource = new[] { "As you type", "Ctrl+Space only" },
            MinWidth = 160,
            SelectedItem = settings.Completion == "Manual" ? "Ctrl+Space only" : "As you type",
        };

        var shortcutBoxes = new Dictionary<string, TextBox>();
        var shortcuts = new StackPanel { Spacing = 4 };
        foreach (var (command, gesture) in settings.Shortcuts.OrderBy(k => k.Key))
        {
            var box = new TextBox { Text = gesture, Width = 200 };
            shortcutBoxes[command] = box;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(
                new TextBlock
                {
                    Text = command,
                    Width = 150,
                    VerticalAlignment = VerticalAlignment.Center,
                }
            );
            row.Children.Add(box);
            shortcuts.Children.Add(row);
        }

        var form = new StackPanel { Spacing = 8 };
        void AddRow(string label, Control control)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(
                new TextBlock
                {
                    Text = label,
                    Width = 110,
                    VerticalAlignment = VerticalAlignment.Center,
                }
            );
            row.Children.Add(control);
            form.Children.Add(row);
        }
        AddRow("Theme", theme);
        AddRow("Editor font", font);
        AddRow("Font size", size);
        AddRow("Tab width", tab);
        AddRow("Auto save", autosave);
        AddRow("Autocomplete", completion);
        form.Children.Add(
            new TextBlock
            {
                Text = "Keyboard shortcuts (e.g. Ctrl+Shift+B, F5)",
                Margin = new Thickness(0, 10, 0, 2),
                Opacity = 0.7,
            }
        );
        form.Children.Add(
            new ScrollViewer
            {
                Content = shortcuts,
                MaxHeight = 230,
                HorizontalScrollBarVisibility = Avalonia
                    .Controls
                    .Primitives
                    .ScrollBarVisibility
                    .Disabled,
            }
        );

        var ok = Make("Save", isDefault: true);
        var cancel = Make("Cancel", isCancel: true);
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        panel.Children.Add(form);
        panel.Children.Add(ButtonRow(ok, cancel));

        var win = Create("Settings", panel);
        ok.Click += (_, _) => win.Close(true);
        cancel.Click += (_, _) => win.Close(false);
        if (!await win.ShowDialog<bool>(owner))
            return false;

        settings.Theme = theme.SelectedItem as string ?? "Dark";
        if (!string.IsNullOrWhiteSpace(font.Text))
            settings.FontFamily = font.Text.Trim();
        settings.FontSize = (double)(size.Value ?? 14);
        settings.TabWidth = (int)(tab.Value ?? 4);

        settings.AutoSave = autosave.SelectedItem as string switch
        {
            "After delay" => "AfterDelay",
            "On focus loss" => "OnFocusLoss",
            _ => "Off",
        };
        settings.Completion =
            completion.SelectedItem as string == "Ctrl+Space only" ? "Manual" : "Auto";

        foreach (var (command, box) in shortcutBoxes)
        {
            var text = box.Text?.Trim() ?? "";
            try
            {
                _ = KeyGesture.Parse(text);
                settings.Shortcuts[command] = text;
            }
            catch (Exception)
            { /* invalid gesture: keep the previous one */
            }
        }
        return true;
    }

    // ------------------------------------------------------------------ NuGet

    public static async Task ShowNuGetAsync(Window owner, MainViewModel vm, ProjectItem project)
    {
        var id = new TextBox { Watermark = "Package id or search term", MinWidth = 300 };
        var version = new TextBox { Watermark = "Version (optional)", Width = 150 };
        var log = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            MinHeight = 260,
            MinWidth = 640,
            FontFamily = new Avalonia.Media.FontFamily(vm.Settings.FontFamily),
            FontSize = 12,
        };
        var search = Make("Search");
        var add = Make("Add");
        var remove = Make("Remove");
        var list = Make("Installed");
        var close = Make("Close", isCancel: true);

        var inputs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        inputs.Children.Add(id);
        inputs.Children.Add(version);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var b in new[] { search, add, remove, list })
            actions.Children.Add(b);

        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = $"NuGet packages for {project.Name}" });
        panel.Children.Add(inputs);
        panel.Children.Add(actions);
        panel.Children.Add(log);
        panel.Children.Add(ButtonRow(close));

        var win = Create("NuGet Packages", panel);
        var busy = false;

        async Task Guard(Func<Task> work)
        {
            if (busy)
                return;
            busy = true;
            log.Text = "Working…";
            try
            {
                await work();
            }
            catch (Exception ex)
            {
                log.Text = ex.Message;
            }
            finally
            {
                busy = false;
            }
        }

        search.Click += async (_, _) =>
            await Guard(async () =>
            {
                if (string.IsNullOrWhiteSpace(id.Text))
                {
                    log.Text = "Enter a search term.";
                    return;
                }
                log.Text = await vm.SearchPackagesAsync(id.Text.Trim());
            });
        add.Click += async (_, _) =>
            await Guard(async () =>
            {
                if (string.IsNullOrWhiteSpace(id.Text))
                {
                    log.Text = "Enter a package id.";
                    return;
                }
                var code = await vm.AddPackageAsync(project, id.Text.Trim(), version.Text);
                log.Text =
                    code == 0
                        ? $"Added {id.Text.Trim()}."
                        : "Failed. See the Output panel for details.";
            });
        remove.Click += async (_, _) =>
            await Guard(async () =>
            {
                if (string.IsNullOrWhiteSpace(id.Text))
                {
                    log.Text = "Enter a package id.";
                    return;
                }
                var code = await vm.RemovePackageAsync(project, id.Text.Trim());
                log.Text =
                    code == 0
                        ? $"Removed {id.Text.Trim()}."
                        : "Failed. See the Output panel for details.";
            });
        list.Click += async (_, _) =>
            await Guard(async () => log.Text = await vm.ListPackagesAsync(project));
        close.Click += (_, _) => win.Close();

        await win.ShowDialog(owner);
    }
}
