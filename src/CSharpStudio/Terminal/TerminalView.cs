using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using CSharpStudio.Models;
using CSharpStudio.Themes;

namespace CSharpStudio.Terminal;

public sealed class TerminalView : Control
{
    const double PadX = 6,
        PadY = 4;

    readonly object _gate = new();
    readonly StringBuilder _pending = new();
    readonly Dictionary<uint, SolidColorBrush> _brushes = new();
    bool _scheduled;

    TerminalBuffer _buffer = new(100, 24);
    PtySession? _session;
    Typeface _typeface = new(new FontFamily("monospace"));
    Typeface _boldTypeface = new(new FontFamily("monospace"), FontStyle.Normal, FontWeight.Bold);
    double _fontSize = 13,
        _cellW = 8,
        _cellH = 17;
    int _scrollBack;
    (int Line, int Col)? _selA,
        _selB;
    bool _selecting;
    Palette _palette = Palettes.Dark;

    public TerminalView()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Ibeam);
        GotFocus += (_, _) => InvalidateVisual();
        LostFocus += (_, _) => InvalidateVisual();
        MeasureCell();
    }

    public bool IsRunning => _session != null;

    int MaxScroll => _buffer.LineCount - _buffer.Rows;

    // ------------------------------------------------------------------ style & size

    public void ApplyStyle(AppSettings settings)
    {
        _palette = Palettes.For(settings.Theme);
        var family = new FontFamily(settings.FontFamily);
        _typeface = new Typeface(family);
        _boldTypeface = new Typeface(family, FontStyle.Normal, FontWeight.Bold);
        _fontSize = Math.Max(11, settings.FontSize - 1);
        _brushes.Clear();
        MeasureCell();
        InvalidateVisual();
    }

    FormattedText Format(string text, IBrush brush, Typeface face) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, _fontSize, brush);

    void MeasureCell()
    {
        var ft = Format("W", Brushes.White, _typeface);
        _cellW = ft.Width;
        _cellH = Math.Ceiling(ft.Height);
    }

    (int Cols, int Rows) GridSize()
    {
        var cols = Bounds.Width > 0 ? (int)((Bounds.Width - 2 * PadX) / _cellW) : 100;
        var rows = Bounds.Height > 0 ? (int)((Bounds.Height - 2 * PadY) / _cellH) : 24;
        return (Math.Clamp(cols, 20, 400), Math.Clamp(rows, 5, 200));
    }

    SolidColorBrush BrushOf(Color color)
    {
        var key = color.ToUInt32();
        if (!_brushes.TryGetValue(key, out var brush))
            _brushes[key] = brush = new SolidColorBrush(color);
        return brush;
    }

    static Color Rgb(int v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);

    // ------------------------------------------------------------------ session

    /// <summary>Starts a program (or shell) in a fresh terminal. Returns the exit code when it ends.</summary>
    public Task<int> StartAsync(string workingDirectory, string file, IReadOnlyList<string> args)
    {
        Kill();
        var (cols, rows) = GridSize();
        _buffer = new TerminalBuffer(cols, rows);
        _buffer.Reply += reply => _session?.Write(reply);
        _scrollBack = 0;
        _selA = _selB = null;

        var session = PtySession.Start(workingDirectory, file, args, cols, rows, Write);
        _session = session;
        Focus();
        InvalidateVisual();
        return Watch(session);
    }

    async Task<int> Watch(PtySession session)
    {
        var code = await session.Completed;
        if (_session == session)
            _session = null;
        Write($"\r\n\u001b[2m[process exited with code {code}]\u001b[0m\r\n");
        session.Dispose();
        return code;
    }

    public void Kill() => _session?.Kill();

    /// <summary>Thread-safe; output is batched onto the UI thread.</summary>
    public void Write(string text)
    {
        lock (_gate)
        {
            _pending.Append(text);
            if (_scheduled)
                return;
            _scheduled = true;
        }
        Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
    }

    void Flush()
    {
        string text;
        lock (_gate)
        {
            text = _pending.ToString();
            _pending.Clear();
            _scheduled = false;
        }
        var before = _buffer.LineCount;
        _buffer.Feed(text);
        if (_scrollBack > 0)
            _scrollBack = Math.Min(
                MaxScroll,
                _scrollBack + Math.Max(0, _buffer.LineCount - before)
            );
        InvalidateVisual();
    }

    // ------------------------------------------------------------------ rendering

    static bool SameStyle(Cell a, Cell b) =>
        a.Fg == b.Fg
        && a.Bg == b.Bg
        && a.Bold == b.Bold
        && a.Underline == b.Underline
        && a.Inverse == b.Inverse;

    (int sl, int sc, int el, int ec)? NormalizedSelection()
    {
        if (_selA is not { } a || _selB is not { } b)
            return null;
        return (a.Line < b.Line || (a.Line == b.Line && a.Col <= b.Col))
            ? (a.Line, a.Col, b.Line, b.Col)
            : (b.Line, b.Col, a.Line, a.Col);
    }

    public override void Render(DrawingContext ctx)
    {
        var defBg = _palette.EditorBackground;
        var defFg = _palette.EditorForeground;
        ctx.DrawRectangle(BrushOf(defBg), null, new Rect(Bounds.Size));

        var cols = _buffer.Cols;
        var rows = _buffer.Rows;
        var first = _buffer.LineCount - rows - _scrollBack;
        var sel = NormalizedSelection();
        var sb = new StringBuilder();

        for (var r = 0; r < rows; r++)
        {
            var y = PadY + r * _cellH;
            if (y > Bounds.Height)
                break;
            var index = first + r;
            if (index < 0 || index >= _buffer.LineCount)
                continue;
            var line = _buffer.GetLine(index);

            var c = 0;
            while (c < cols)
            {
                var cell = line[c];
                var start = c;
                while (c < cols && SameStyle(line[c], cell))
                    c++;

                var fg = cell.Fg >= 0 ? Rgb(cell.Fg) : defFg;
                Color? bg = cell.Bg >= 0 ? Rgb(cell.Bg) : null;
                if (cell.Inverse)
                {
                    var t = bg ?? defBg;
                    bg = fg;
                    fg = t;
                }

                var x = PadX + start * _cellW;
                var width = (c - start) * _cellW;
                if (bg is { } background)
                    ctx.DrawRectangle(
                        BrushOf(background),
                        null,
                        new Rect(x, y, width + 0.5, _cellH)
                    );

                sb.Clear();
                for (var i = start; i < c; i++)
                    sb.Append(line[i].Ch);
                var text = sb.ToString();
                if (text.Trim().Length > 0)
                {
                    ctx.DrawText(
                        Format(text, BrushOf(fg), cell.Bold ? _boldTypeface : _typeface),
                        new Point(x, y)
                    );
                    if (cell.Underline)
                        ctx.DrawLine(
                            new Pen(BrushOf(fg), 1),
                            new Point(x, y + _cellH - 1.5),
                            new Point(x + width, y + _cellH - 1.5)
                        );
                }
            }

            if (sel is { } s && index >= s.sl && index <= s.el)
            {
                var from = index == s.sl ? s.sc : 0;
                var to = index == s.el ? s.ec : cols - 1;
                ctx.DrawRectangle(
                    BrushOf(_palette.Selection),
                    null,
                    new Rect(PadX + from * _cellW, y, (to - from + 1) * _cellW, _cellH)
                );
            }
        }

        if (_buffer.CursorVisible && _scrollBack == 0)
        {
            var cx = PadX + Math.Min(_buffer.CursorCol, cols - 1) * _cellW;
            var cy = PadY + _buffer.CursorRow * _cellH;
            var accent = _palette.Accent;
            if (IsFocused)
                ctx.DrawRectangle(
                    BrushOf(Color.FromArgb(0xB0, accent.R, accent.G, accent.B)),
                    null,
                    new Rect(cx, cy, _cellW, _cellH)
                );
            else
                ctx.DrawRectangle(
                    null,
                    new Pen(BrushOf(accent), 1),
                    new Rect(cx + 0.5, cy + 0.5, _cellW - 1, _cellH - 1)
                );
        }
    }

    // ------------------------------------------------------------------ keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            if (e.Key == Key.C)
            {
                _ = CopyAsync();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.V)
            {
                _ = PasteAsync();
                e.Handled = true;
                return;
            }
        }

        if (_session == null)
            return;
        var sequence = Translate(e.Key, e.KeyModifiers, _buffer.AppCursorKeys);
        if (sequence == null)
            return;

        _scrollBack = 0;
        _session.Write(sequence);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (_session == null || string.IsNullOrEmpty(e.Text))
            return;
        var sb = new StringBuilder();
        foreach (var ch in e.Text)
            if (ch >= ' ' && ch != '\u007f')
                sb.Append(ch);
        if (sb.Length == 0)
            return;

        _scrollBack = 0;
        _session.Write(sb.ToString());
        e.Handled = true;
        InvalidateVisual();
    }

    static string? Translate(Key key, KeyModifiers mods, bool appCursor)
    {
        var ctrl = mods.HasFlag(KeyModifiers.Control);
        var shift = mods.HasFlag(KeyModifiers.Shift);
        var alt = mods.HasFlag(KeyModifiers.Alt);
        if (alt)
            return null;

        string Arrow(char letter) =>
            ctrl ? $"\u001b[1;5{letter}"
            : appCursor ? $"\u001bO{letter}"
            : $"\u001b[{letter}";

        switch (key)
        {
            case Key.Enter:
                return "\r";
            case Key.Back:
                return "\u007f";
            case Key.Tab:
                return shift ? "\u001b[Z" : "\t";
            case Key.Escape:
                return "\u001b";
            case Key.Up:
                return Arrow('A');
            case Key.Down:
                return Arrow('B');
            case Key.Right:
                return Arrow('C');
            case Key.Left:
                return Arrow('D');
            case Key.Home:
                return "\u001b[H";
            case Key.End:
                return "\u001b[F";
            case Key.Delete:
                return "\u001b[3~";
            case Key.Insert:
                return "\u001b[2~";
            case Key.PageUp:
                return "\u001b[5~";
            case Key.PageDown:
                return "\u001b[6~";
        }

        if (ctrl && !shift)
        {
            // Ctrl+S / Ctrl+Q stay with the IDE (Save) instead of freezing the terminal with XOFF.
            if (key is Key.S or Key.Q)
                return null;
            if (key >= Key.A && key <= Key.Z)
                return ((char)(key - Key.A + 1)).ToString();
            if (key == Key.Space)
                return "\0";
        }
        return null;
    }

    // ------------------------------------------------------------------ mouse, selection, clipboard

    (int Line, int Col) CellAt(Point p)
    {
        var row = Math.Clamp((int)((p.Y - PadY) / _cellH), 0, _buffer.Rows - 1);
        var col = Math.Clamp((int)((p.X - PadX) / _cellW), 0, _buffer.Cols - 1);
        return (_buffer.LineCount - _buffer.Rows - _scrollBack + row, col);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed)
        {
            _ = PasteAsync();
            e.Handled = true;
        }
        else if (props.IsLeftButtonPressed)
        {
            _selA = _selB = CellAt(e.GetPosition(this));
            _selecting = true;
            e.Pointer.Capture(this);
            InvalidateVisual();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (!_selecting)
            return;
        _selB = CellAt(e.GetPosition(this));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (!_selecting)
            return;
        _selecting = false;
        e.Pointer.Capture(null);
        if (_selA == _selB)
        {
            _selA = _selB = null;
            InvalidateVisual();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        _scrollBack = Math.Clamp(_scrollBack + (int)Math.Round(e.Delta.Y * 3), 0, MaxScroll);
        InvalidateVisual();
        e.Handled = true;
    }

    async Task CopyAsync()
    {
        if (NormalizedSelection() is not { } s)
            return;
        var text = _buffer.GetText(s.sl, s.sc, s.el, s.ec);
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null && text.Length > 0)
            await clipboard.SetTextAsync(text);
    }

    async Task PasteAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        var text = clipboard == null ? null : await clipboard.GetTextAsync();
        if (string.IsNullOrEmpty(text) || _session == null)
            return;
        text = text.Replace("\r\n", "\n").Replace('\n', '\r');
        if (_buffer.BracketedPaste)
            text = "\u001b[200~" + text + "\u001b[201~";
        _session.Write(text);
    }
}
