using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using CSharpStudio.Models;
using CSharpStudio.Themes;

namespace CSharpStudio.Controls;

/// <summary>Live program output with a stdin line (Console.ReadLine / Console.Read).</summary>
public partial class OutputPanel : UserControl
{
    const int MaxChars = 400_000;
    const int KeepChars = 300_000;

    static readonly Regex Ansi = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled);

    readonly List<string> _history = new();
    int _historyIndex;

    public OutputPanel()
    {
        InitializeComponent();
        OutputView.Options.HighlightCurrentLine = false;
        SetRunning(false);
    }

    public event Action<string>? InputSubmitted;
    public event Action? EofRequested;
    public event Action? InterruptRequested;

    public void Append(string text)
    {
        // Programs may emit ANSI color codes and bare carriage returns; the panel is plain text.
        text = Ansi.Replace(text, "").Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.Length == 0) return;

        var doc = OutputView.Document;
        doc.Insert(doc.TextLength, text);
        if (doc.TextLength > MaxChars)
        {
            var cut = doc.TextLength - KeepChars;
            var newline = doc.Text.IndexOf('\n', cut);
            doc.Remove(0, newline >= 0 ? newline + 1 : cut);
        }
        OutputView.ScrollToLine(doc.LineCount);
    }

    public void Clear() => OutputView.Document.Text = "";

    public void ApplyStyle(AppSettings settings)
    {
        var palette = Palettes.For(settings.Theme);
        OutputView.FontFamily = new FontFamily(settings.FontFamily);
        OutputView.FontSize = Math.Max(11, settings.FontSize - 1);
        OutputView.Background = new SolidColorBrush(palette.EditorBackground);
        OutputView.Foreground = new SolidColorBrush(palette.EditorForeground);
    }

    /// <summary>Enables the input line while a program runs and focuses it.</summary>
    public void SetRunning(bool running)
    {
        InputBox.IsEnabled = running;
        InputBox.Watermark = running
            ? "Type a line and press Enter (sent to Console.ReadLine). Ctrl+D ends input, Ctrl+C stops."
            : "No program running";
        if (running)
        {
            _historyIndex = _history.Count;
            FocusInput();
        }
    }

    public void FocusInput() =>
        Dispatcher.UIThread.Post(() => InputBox.Focus(), DispatcherPriority.Input);

    void OnClearClicked(object? sender, RoutedEventArgs e) => Clear();

    void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                var text = InputBox.Text ?? "";
                InputBox.Text = "";
                if (text.Length > 0 && (_history.Count == 0 || _history[^1] != text)) _history.Add(text);
                _historyIndex = _history.Count;
                InputSubmitted?.Invoke(text);
                e.Handled = true;
                break;

            case Key.Up when _history.Count > 0:
                _historyIndex = Math.Max(0, _historyIndex - 1);
                InputBox.Text = _history[_historyIndex];
                InputBox.CaretIndex = InputBox.Text.Length;
                e.Handled = true;
                break;

            case Key.Down when _history.Count > 0:
                _historyIndex = Math.Min(_history.Count, _historyIndex + 1);
                InputBox.Text = _historyIndex < _history.Count ? _history[_historyIndex] : "";
                InputBox.CaretIndex = InputBox.Text.Length;
                e.Handled = true;
                break;

            case Key.D when e.KeyModifiers == KeyModifiers.Control:
                EofRequested?.Invoke();
                e.Handled = true;
                break;

            case Key.C when e.KeyModifiers == KeyModifiers.Control && InputBox.SelectionStart == InputBox.SelectionEnd:
                InterruptRequested?.Invoke();
                e.Handled = true;
                break;
        }
    }
}