using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Indentation;
using AvaloniaEdit.Indentation.CSharp;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.TextMate;
using CSharpStudio.Language;
using CSharpStudio.Models;
using CSharpStudio.Themes;
using CSharpStudio.ViewModels;
using TextMateSharp.Grammars;

namespace CSharpStudio.Editor;

/// <summary>
/// Owns the single shared <see cref="TextEditor"/> and everything that makes it a C# editor:
/// highlighting, completion, hover, signature help, diagnostics, bracket matching, formatting.
/// Documents are swapped per tab instead of creating one editor control per file.
/// </summary>
public sealed class EditorController : IDisposable
{
    readonly TextEditor _editor;
    readonly RoslynService _roslyn;
    readonly Popup _hoverPopup;
    readonly TextBlock _hoverText;
    readonly Popup _sigPopup;
    readonly TextBlock _sigText;

    readonly RegistryOptions _registry;
    readonly TextMate.Installation _textMate;
    readonly DiagnosticRenderer _diagnostics = new();
    readonly BracketRenderer _brackets = new();
    readonly DispatcherTimer _syncTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    EditorTabViewModel? _tab;
    TextDocument? _hooked;
    CompletionWindow? _completion;
    CancellationTokenSource? _diagCts,
        _completionCts,
        _sigCts,
        _hoverCts;
    Point _hoverPoint;
    Palette _palette = Palettes.Dark;
    string _completionMode = "Auto";
    bool _syncPending;
    int _revision;

    public event Action<IReadOnlyList<DiagnosticItem>, string>? DiagnosticsUpdated;
    public event Action<int, int>? CaretMoved;

    public EditorController(
        TextEditor editor,
        RoslynService roslyn,
        Popup hoverPopup,
        TextBlock hoverText,
        Popup sigPopup,
        TextBlock sigText
    )
    {
        _editor = editor;
        _roslyn = roslyn;
        _hoverPopup = hoverPopup;
        _hoverText = hoverText;
        _sigPopup = sigPopup;
        _sigText = sigText;

        _registry = new RegistryOptions(ThemeName.DarkPlus);
        _textMate = _editor.InstallTextMate(_registry);

        _editor.ShowLineNumbers = true;
        _editor.Options.EnableHyperlinks = false;
        _editor.Options.EnableEmailHyperlinks = false;
        _editor.Options.HighlightCurrentLine = true;
        _editor.Options.ConvertTabsToSpaces = true;

        var textView = _editor.TextArea.TextView;
        textView.BackgroundRenderers.Add(_diagnostics);
        textView.BackgroundRenderers.Add(_brackets);

        _editor.TextArea.TextEntering += OnTextEntering;
        _editor.TextArea.TextEntered += OnTextEntered;
        _editor.TextArea.KeyDown += OnKeyDown;
        _editor.TextArea.Caret.PositionChanged += OnCaretChanged;
        textView.PointerMoved += OnPointerMoved;
        textView.PointerExited += (_, _) => HideHover();
        textView.ScrollOffsetChanged += (_, _) => HideHover();

        _syncTimer.Tick += (_, _) =>
        {
            _syncTimer.Stop();
            _ = RunDiagnosticsAsync();
        };
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            _ = ShowHoverAsync(_hoverPoint);
        };

        _hoverPopup.PlacementTarget = textView;
        _sigPopup.PlacementTarget = textView;
    }

    // ------------------------------------------------------------------ settings & tabs

    public void ApplySettings(AppSettings settings)
    {
        _palette = Palettes.For(settings.Theme);

        _editor.FontFamily = new FontFamily(settings.FontFamily);
        _editor.FontSize = settings.FontSize;
        _editor.Options.IndentationSize = settings.TabWidth;

        var dark = _palette.Name == "Dark";
        _textMate.SetTheme(_registry.LoadTheme(dark ? ThemeName.DarkPlus : ThemeName.LightPlus));

        // Applied after the TextMate theme so the IDE palette wins over the TextMate theme colors.
        _editor.Background = new SolidColorBrush(_palette.EditorBackground);
        _editor.Foreground = new SolidColorBrush(_palette.EditorForeground);
        _editor.LineNumbersForeground = new SolidColorBrush(_palette.Gutter);
        _editor.TextArea.SelectionBrush = new SolidColorBrush(_palette.Selection);
        _editor.TextArea.SelectionForeground = null;
        _editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(_palette.CurrentLine);
        _editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent, 0);

        _diagnostics.SetColors(_palette.Error, _palette.Warning);
        _brackets.SetColor(_palette.Accent);
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);

        _completionMode = settings.Completion;
    }

    public void Attach(EditorTabViewModel? tab)
    {
        FlushSync();
        CloseTransient();

        if (_hooked != null)
            _hooked.TextChanged -= OnTextChanged;
        _hooked = null;
        _tab = tab;
        _diagnostics.Segments = null;
        _brackets.Pair = null;

        if (tab == null)
        {
            _editor.Document = new TextDocument();
            _editor.IsReadOnly = true;
            return;
        }

        _editor.IsReadOnly = false;
        _editor.Document = tab.Document;
        _hooked = tab.Document;
        _hooked.TextChanged += OnTextChanged;

        SetGrammar(tab.FilePath);
        _editor.TextArea.IndentationStrategy = tab.IsCSharp
            ? new CSharpIndentationStrategy(_editor.Options)
            : new DefaultIndentationStrategy();

        if (tab.IsCSharp)
        {
            _roslyn.SetText(tab.FilePath, tab.Document.Text);
            _syncPending = false;
            _ = RunDiagnosticsAsync();
        }

        OnCaretChanged(null, EventArgs.Empty);
        _editor.Focus();
    }

    void SetGrammar(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (
            ext
            is ".csproj"
                or ".props"
                or ".targets"
                or ".axaml"
                or ".xaml"
                or ".config"
                or ".slnx"
                or ".resx"
        )
            ext = ".xml";
        try
        {
            var scope = _registry.GetScopeByExtension(ext);
            _textMate.SetGrammar(scope!);
        }
        catch (Exception)
        {
            // Unknown grammar: plain text.
        }
    }

    public void GoTo(int line, int column)
    {
        var doc = _editor.Document;
        if (doc == null || doc.LineCount == 0)
            return;
        line = Math.Clamp(line, 1, doc.LineCount);
        column = Math.Max(1, column);
        _editor.TextArea.Caret.Position = new TextViewPosition(line, column);
        _editor.ScrollTo(line, column);
        _editor.TextArea.Caret.BringCaretToView();
        _editor.Focus();
    }

    public void FocusEditor() => _editor.Focus();

    // ------------------------------------------------------------------ document sync & diagnostics

    void OnTextChanged(object? sender, EventArgs e)
    {
        _revision++;
        _syncPending = true;
        HideHover();
        _syncTimer.Stop();
        _syncTimer.Start();
    }

    /// <summary>Pushes pending editor text into Roslyn. Cheap; called before every language query.</summary>
    void FlushSync()
    {
        if (!_syncPending || _tab is not { IsCSharp: true } tab)
            return;
        _syncPending = false;
        _roslyn.SetText(tab.FilePath, tab.Document.Text);
    }

    async Task RunDiagnosticsAsync()
    {
        var tab = _tab;
        if (tab is not { IsCSharp: true })
            return;

        FlushSync();
        _diagCts?.Cancel();
        var cts = _diagCts = new CancellationTokenSource();
        var revision = _revision;
        var path = tab.FilePath;

        try
        {
            var items = await Task.Run(
                () => _roslyn.GetDiagnosticsAsync(path, cts.Token),
                cts.Token
            );
            if (cts.IsCancellationRequested || _tab != tab || revision != _revision)
                return;

            ApplyDiagnostics(tab.Document, items);
            DiagnosticsUpdated?.Invoke(items, path);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Diagnostics failed: " + ex);
        }
    }

    void ApplyDiagnostics(TextDocument doc, IReadOnlyList<DiagnosticItem> items)
    {
        var segments = new TextSegmentCollection<DiagnosticSegment>(doc);
        var length = doc.TextLength;
        if (length > 0)
        {
            foreach (var d in items)
            {
                var start = Math.Clamp(d.Start, 0, length - 1);
                var len = Math.Clamp(Math.Max(1, d.Length), 1, length - start);
                segments.Add(
                    new DiagnosticSegment
                    {
                        StartOffset = start,
                        Length = len,
                        Severity = d.Severity,
                        Id = d.Id,
                        Message = d.Message,
                    }
                );
            }
        }
        _diagnostics.Segments = segments;
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    // ------------------------------------------------------------------ completion

    public void TriggerCompletion() => _ = ShowCompletionAsync(null, manual: true);

    static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    void OnTextEntering(object? sender, TextInputEventArgs e)
    {
        if (e.Text is not { Length: > 0 } text)
            return;
        var c = text[0];

        // Typing a closing character over an auto-inserted one just steps over it.
        if (_completion == null && text.Length == 1 && c is ')' or ']' or '}' or '"' or '\'')
        {
            var d = _editor.Document;
            var o = _editor.CaretOffset;
            if (o < d.TextLength && d.GetCharAt(o) == c)
            {
                _editor.CaretOffset = o + 1;
                e.Handled = true;
                return;
            }
        }

        // Never insert anything by accident: typing a non-word character only closes the list.
        if (_completion != null && !IsIdentifierChar(c))
            _completion.Close();
    }

    void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (e.Text is not { Length: > 0 } text)
            return;
        var c = text[0];

        if (_completionMode == "Auto" && _completion == null)
        {
            if (c == '.')
                _ = ShowCompletionAsync(c, manual: false);
            else if ((char.IsLetter(c) || c == '_') && WordLength() >= 2)
                _ = ShowCompletionAsync(c, manual: false);
        }

        if (c is '(' or ',')
            _ = ShowSignatureAsync();
        else if (c == ')')
            CloseSignature();

        if (_tab?.IsCSharp == true && c is '(' or '[' or '{' or '"' or '\'')
            AutoClose(c);
    }

    int WordLength()
    {
        var doc = _editor.Document;
        var caret = _editor.CaretOffset;
        var n = 0;
        while (n < 3 && caret - 1 - n >= 0 && IsIdentifierChar(doc.GetCharAt(caret - 1 - n)))
            n++;
        return n;
    }

    /// <summary>Inserts the matching closing character after an opening one and keeps the caret between them.</summary>
    void AutoClose(char open)
    {
        var doc = _editor.Document;
        var caret = _editor.CaretOffset; // already after the typed character
        var next = caret < doc.TextLength ? doc.GetCharAt(caret) : '\0';
        var prev = caret >= 2 ? doc.GetCharAt(caret - 2) : '\0';

        if (open is '"' or '\'')
        {
            // Don't pair quotes inside words (don't, it's) or right before an identifier.
            if (char.IsLetterOrDigit(prev) || char.IsLetterOrDigit(next))
                return;
        }
        else if (char.IsLetterOrDigit(next))
        {
            return;
        }

        var close = open switch
        {
            '(' => ")",
            '[' => "]",
            '{' => "}",
            '"' => "\"",
            _ => "'",
        };
        doc.Insert(caret, close);
        _editor.CaretOffset = caret; // keep the caret between the pair
    }

    async Task ShowCompletionAsync(char? typed, bool manual)
    {
        var tab = _tab;
        if (tab is not { IsCSharp: true })
            return;
        if (_completion != null)
        {
            if (!manual)
                return;
            _completion.Close();
        }

        FlushSync();
        _completionCts?.Cancel();
        var cts = _completionCts = new CancellationTokenSource();
        var caret = _editor.CaretOffset;
        var path = tab.FilePath;

        CompletionResult? result;
        try
        {
            result = await Task.Run(
                () => _roslyn.GetCompletionsAsync(path, caret, typed, manual, cts.Token),
                cts.Token
            );
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            return;
        }

        if (result == null || cts.IsCancellationRequested || _tab != tab || _completion != null)
            return;

        var doc = _editor.Document;
        var start = Math.Clamp(result.List.Span.Start, 0, doc.TextLength);
        if (_editor.CaretOffset < start)
            return;
        var prefix = doc.GetText(start, _editor.CaretOffset - start);

        var window = new CompletionWindow(_editor.TextArea) { StartOffset = start };
        var data = window.CompletionList.CompletionData;
        foreach (
            var item in result
                .List.ItemsList.Where(i =>
                    prefix.Length == 0
                    || i.FilterText.Contains(prefix, StringComparison.OrdinalIgnoreCase)
                )
                .Take(2000)
        )
        {
            data.Add(new RoslynCompletionData(result, item));
        }
        if (data.Count == 0)
            return;

        window.CompletionList.SelectItem(prefix);
        window.Closed += (_, _) =>
        {
            if (_completion == window)
                _completion = null;
        };
        _completion = window;
        window.Show();
    }

    // ------------------------------------------------------------------ signature help

    public void TriggerSignatureHelp() => _ = ShowSignatureAsync();

    async Task ShowSignatureAsync()
    {
        var tab = _tab;
        if (tab is not { IsCSharp: true })
            return;

        FlushSync();
        _sigCts?.Cancel();
        var cts = _sigCts = new CancellationTokenSource();
        var caret = _editor.CaretOffset;
        var path = tab.FilePath;

        SignatureHelpResult? result;
        try
        {
            result = await Task.Run(
                () => _roslyn.GetSignatureHelpAsync(path, caret, cts.Token),
                cts.Token
            );
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            result = null;
        }

        if (cts.IsCancellationRequested || _tab != tab)
            return;
        if (result == null)
        {
            CloseSignature();
            return;
        }

        var item = result.Items[Math.Clamp(result.ActiveItem, 0, result.Items.Count - 1)];
        var dim = new SolidColorBrush(
            Color.FromArgb(
                0xB0,
                _palette.EditorForeground.R,
                _palette.EditorForeground.G,
                _palette.EditorForeground.B
            )
        );
        var inlines = new InlineCollection { new Run(item.Prefix) { Foreground = dim } };
        for (var i = 0; i < item.Parameters.Count; i++)
        {
            if (i > 0)
                inlines.Add(new Run(", ") { Foreground = dim });
            var active = i == result.ActiveParameter;
            inlines.Add(
                new Run(item.Parameters[i])
                {
                    FontWeight = active ? FontWeight.Bold : FontWeight.Normal,
                    Foreground = active ? new SolidColorBrush(_palette.Accent) : dim,
                }
            );
        }
        inlines.Add(new Run(item.Suffix) { Foreground = dim });
        if (result.Items.Count > 1)
            inlines.Add(
                new Run($"   {result.ActiveItem + 1}/{result.Items.Count}")
                {
                    Foreground = dim,
                    FontSize = 11,
                }
            );
        _sigText.Inlines = inlines;

        var textView = _editor.TextArea.TextView;
        var caretPos = _editor.TextArea.Caret.Position;
        var point =
            textView.GetVisualPosition(caretPos, VisualYPosition.LineBottom)
            - textView.ScrollOffset;
        _sigPopup.PlacementRect = new Rect(point.X, point.Y + 2, 1, 1);
        _sigPopup.IsOpen = true;
    }

    void CloseSignature()
    {
        _sigCts?.Cancel();
        _sigPopup.IsOpen = false;
    }

    // ------------------------------------------------------------------ hover

    void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        _hoverPoint = e.GetPosition(_editor.TextArea.TextView);
        HideHover();
        if (_tab?.IsCSharp == true)
            _hoverTimer.Start();
    }

    void HideHover()
    {
        _hoverTimer.Stop();
        _hoverCts?.Cancel();
        _hoverPopup.IsOpen = false;
    }

    async Task ShowHoverAsync(Point point)
    {
        var tab = _tab;
        if (tab is not { IsCSharp: true })
            return;

        var position = _editor.GetPositionFromPoint(point);
        if (position == null)
            return;
        var offset = _editor.Document.GetOffset(position.Value.Location);

        var parts = new List<string>();
        if (_diagnostics.Segments != null)
        {
            foreach (var s in _diagnostics.Segments.FindSegmentsContaining(offset))
                parts.Add($"{s.Id}: {s.Message}");
        }

        FlushSync();
        _hoverCts?.Cancel();
        var cts = _hoverCts = new CancellationTokenSource();
        var path = tab.FilePath;
        try
        {
            var info = await Task.Run(
                () => _roslyn.GetQuickInfoAsync(path, offset, cts.Token),
                cts.Token
            );
            if (info != null)
                parts.Add(info);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        { /* hover is best effort */
        }

        if (cts.IsCancellationRequested || _tab != tab || parts.Count == 0)
            return;

        _hoverText.Text = string.Join("\n\n", parts);
        _hoverPopup.PlacementRect = new Rect(point.X, point.Y + 18, 1, 1);
        _hoverPopup.IsOpen = true;
    }

    // ------------------------------------------------------------------ keys, caret, brackets

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Enter between "{" and "}" opens an indented block:
        //   {|}   ->   {
        //                  |
        //              }
        if (e.Key == Key.Enter && _completion == null && _tab?.IsCSharp == true)
        {
            var doc = _editor.Document;
            var o = _editor.CaretOffset;
            if (
                o > 0
                && o < doc.TextLength
                && doc.GetCharAt(o - 1) == '{'
                && doc.GetCharAt(o) == '}'
            )
            {
                e.Handled = true;
                using (doc.RunUpdate())
                {
                    doc.Insert(o, "\n\n");
                    var line = doc.GetLineByOffset(o + 1).LineNumber;
                    _editor.TextArea.IndentationStrategy?.IndentLines(doc, line, line + 1);
                    _editor.CaretOffset = doc.GetLineByNumber(line).EndOffset;
                }
                return;
            }
        }

        if (e.Key == Key.Escape)
        {
            HideHover();
            CloseSignature();
        }
        else
        {
            HideHover();
        }
    }

    void OnCaretChanged(object? sender, EventArgs e)
    {
        var caret = _editor.TextArea.Caret;
        CaretMoved?.Invoke(caret.Line, caret.Column);

        var doc = _editor.Document;
        var pair =
            doc == null || doc.TextLength == 0
                ? null
                : BracketMatcher.Find(doc.GetCharAt, doc.TextLength, _editor.CaretOffset);
        if (pair != _brackets.Pair)
        {
            _brackets.Pair = pair;
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        }

        if (_sigPopup.IsOpen)
            _ = ShowSignatureAsync();
    }

    void CloseTransient()
    {
        _completion?.Close();
        _completion = null;
        CloseSignature();
        HideHover();
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Formats the document with Roslyn and applies the edits as one undo step.</summary>
    public async Task<bool> FormatAsync()
    {
        var tab = _tab;
        if (tab is not { IsCSharp: true })
            return false;

        FlushSync();
        var revision = _revision;
        var path = tab.FilePath;
        var changes = await Task.Run(() => _roslyn.FormatAsync(path, CancellationToken.None));
        if (changes.Count == 0 || revision != _revision || _tab != tab)
            return false;

        var doc = tab.Document;
        using (doc.RunUpdate())
        {
            foreach (var c in changes.OrderByDescending(c => c.Span.Start))
                doc.Replace(c.Span.Start, c.Span.Length, c.NewText ?? "");
        }
        return true;
    }

    public async Task<DefinitionResult?> GoToDefinitionAsync()
    {
        var tab = _tab;
        if (tab is not { IsCSharp: true })
            return null;
        FlushSync();
        var path = tab.FilePath;
        var offset = _editor.CaretOffset;
        return await Task.Run(() =>
            _roslyn.GoToDefinitionAsync(path, offset, CancellationToken.None)
        );
    }

    public async Task<IReadOnlyList<LocationItem>> FindReferencesAsync()
    {
        var tab = _tab;
        if (tab is not { IsCSharp: true })
            return Array.Empty<LocationItem>();
        FlushSync();
        var path = tab.FilePath;
        var offset = _editor.CaretOffset;
        return await Task.Run(() =>
            _roslyn.FindReferencesAsync(path, offset, CancellationToken.None)
        );
    }

    public void Dispose()
    {
        _syncTimer.Stop();
        _hoverTimer.Stop();
        _diagCts?.Cancel();
        _completionCts?.Cancel();
        _sigCts?.Cancel();
        _hoverCts?.Cancel();
        if (_hooked != null)
            _hooked.TextChanged -= OnTextChanged;
    }
}
