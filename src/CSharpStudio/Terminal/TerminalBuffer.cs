using System.Text;

namespace CSharpStudio.Terminal;

public struct Cell
{
    public char Ch;
    public int Fg; // -1 = default, otherwise 0xRRGGBB
    public int Bg;
    public bool Bold,
        Underline,
        Inverse;
}

/// <summary>Small xterm emulator: cursor movement, SGR colors, erase, scroll regions, alt screen, scrollback.</summary>
public sealed class TerminalBuffer
{
    const int MaxScrollback = 5000;

    enum State
    {
        Ground,
        Escape,
        Csi,
        Osc,
        Charset,
    }

    static readonly int[] Ansi16 =
    {
        0x000000,
        0xCD3131,
        0x0DBC79,
        0xE5E510,
        0x2472C8,
        0xBC3FBC,
        0x11A8CD,
        0xE5E5E5,
        0x666666,
        0xF14C4C,
        0x23D18B,
        0xF5F543,
        0x3B8EEA,
        0xD670D6,
        0x29B8DB,
        0xFFFFFF,
    };

    List<Cell[]> _lines = new();
    List<Cell[]>? _mainLines;
    readonly StringBuilder _param = new();
    State _state;
    char _prefix;
    Cell _pen = Blank();
    int _top,
        _bottom;
    int _savedRow,
        _savedCol,
        _altRow,
        _altCol;
    bool _wrapPending;

    public TerminalBuffer(int cols, int rows)
    {
        Cols = cols;
        Rows = rows;
        for (var i = 0; i < rows; i++)
            _lines.Add(NewLine());
        _bottom = rows - 1;
    }

    public int Cols { get; }
    public int Rows { get; }
    public int CursorRow { get; private set; }
    public int CursorCol { get; private set; }
    public bool CursorVisible { get; private set; } = true;
    public bool AppCursorKeys { get; private set; }
    public bool BracketedPaste { get; private set; }
    public bool InAltScreen => _mainLines != null;
    public int LineCount => _lines.Count;
    public int ScreenTop => _lines.Count - Rows;

    /// <summary>Answers to queries such as cursor position requests; send them back to the program.</summary>
    public event Action<string>? Reply;

    public Cell[] GetLine(int index) => _lines[index];

    static Cell Blank() =>
        new()
        {
            Ch = ' ',
            Fg = -1,
            Bg = -1,
        };

    Cell Erased() =>
        new()
        {
            Ch = ' ',
            Fg = -1,
            Bg = _pen.Bg,
        };

    Cell[] NewLine()
    {
        var line = new Cell[Cols];
        Array.Fill(line, Erased());
        return line;
    }

    Cell[] Row(int r) => _lines[ScreenTop + r];

    public void Feed(string text)
    {
        foreach (var c in text)
        {
            switch (_state)
            {
                case State.Ground:
                    Ground(c);
                    break;
                case State.Escape:
                    EscapeChar(c);
                    break;
                case State.Csi:
                    CsiChar(c);
                    break;
                case State.Osc:
                    if (c == '\a')
                        _state = State.Ground;
                    else if (c == '\u001b')
                        _state = State.Escape;
                    break;
                case State.Charset:
                    _state = State.Ground;
                    break;
            }
        }
    }

    void Ground(char c)
    {
        switch (c)
        {
            case '\u001b':
                _state = State.Escape;
                break;
            case '\n':
            case '\v':
            case '\f':
                _wrapPending = false;
                LineFeed();
                break;
            case '\r':
                CursorCol = 0;
                _wrapPending = false;
                break;
            case '\b':
                if (CursorCol > 0)
                    CursorCol--;
                _wrapPending = false;
                break;
            case '\t':
                CursorCol = Math.Min(Cols - 1, (CursorCol / 8 + 1) * 8);
                break;
            default:
                if (char.IsLowSurrogate(c))
                    break;
                if (c >= ' ' && c != '\u007f')
                    Print(char.IsHighSurrogate(c) ? '?' : c);
                break;
        }
    }

    void Print(char c)
    {
        if (_wrapPending)
        {
            CursorCol = 0;
            LineFeed();
            _wrapPending = false;
        }
        var cell = _pen;
        cell.Ch = c;
        Row(CursorRow)[CursorCol] = cell;
        if (CursorCol >= Cols - 1)
            _wrapPending = true;
        else
            CursorCol++;
    }

    void EscapeChar(char c)
    {
        _state = State.Ground;
        switch (c)
        {
            case '[':
                _state = State.Csi;
                _param.Clear();
                _prefix = '\0';
                break;
            case ']':
                _state = State.Osc;
                break;
            case '(':
            case ')':
            case '*':
            case '+':
                _state = State.Charset;
                break;
            case '7':
                SaveCursor();
                break;
            case '8':
                RestoreCursor();
                break;
            case 'M':
                ReverseIndex();
                break;
            case 'D':
                LineFeed();
                break;
            case 'E':
                CursorCol = 0;
                LineFeed();
                break;
            case 'c':
                Reset();
                break;
        }
    }

    void CsiChar(char c)
    {
        if ((c >= '0' && c <= '9') || c == ';' || c == ':')
        {
            _param.Append(c);
            return;
        }
        if (c is '?' or '>' or '=' or '!')
        {
            _prefix = c;
            return;
        }
        if (c is ' ' or '"' or '\'' or '$')
            return;
        if (c == '\u001b')
        {
            _state = State.Escape;
            return;
        }
        if (c >= '@' && c <= '~')
        {
            _state = State.Ground;
            Dispatch(c);
        }
    }

    int[] ParseParams()
    {
        if (_param.Length == 0)
            return Array.Empty<int>();
        var parts = _param.ToString().Split(';', ':');
        var result = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            int.TryParse(parts[i], out result[i]);
        return result;
    }

    static int Arg(int[] a, int i, int def) => i < a.Length && a[i] > 0 ? a[i] : def;

    void Dispatch(char f)
    {
        var a = ParseParams();
        switch (f)
        {
            case 'A':
                MoveTo(CursorRow - Arg(a, 0, 1), CursorCol);
                break;
            case 'B':
            case 'e':
                MoveTo(CursorRow + Arg(a, 0, 1), CursorCol);
                break;
            case 'C':
            case 'a':
                MoveTo(CursorRow, CursorCol + Arg(a, 0, 1));
                break;
            case 'D':
                MoveTo(CursorRow, CursorCol - Arg(a, 0, 1));
                break;
            case 'E':
                MoveTo(CursorRow + Arg(a, 0, 1), 0);
                break;
            case 'F':
                MoveTo(CursorRow - Arg(a, 0, 1), 0);
                break;
            case 'G':
            case '`':
                MoveTo(CursorRow, Arg(a, 0, 1) - 1);
                break;
            case 'H':
            case 'f':
                MoveTo(Arg(a, 0, 1) - 1, Arg(a, 1, 1) - 1);
                break;
            case 'd':
                MoveTo(Arg(a, 0, 1) - 1, CursorCol);
                break;
            case 'J':
                EraseDisplay(a.Length > 0 ? a[0] : 0);
                break;
            case 'K':
                EraseLine(a.Length > 0 ? a[0] : 0);
                break;
            case 'L':
                InsertLines(Arg(a, 0, 1));
                break;
            case 'M':
                DeleteLines(Arg(a, 0, 1));
                break;
            case 'P':
                DeleteChars(Arg(a, 0, 1));
                break;
            case '@':
                InsertChars(Arg(a, 0, 1));
                break;
            case 'X':
                EraseChars(Arg(a, 0, 1));
                break;
            case 'S':
                ScrollUp(Arg(a, 0, 1));
                break;
            case 'T':
                ScrollDown(Arg(a, 0, 1));
                break;
            case 'm':
                Sgr(a);
                break;
            case 'r':
                SetRegion(a);
                break;
            case 's':
                SaveCursor();
                break;
            case 'u':
                RestoreCursor();
                break;
            case 'h':
                Mode(a, true);
                break;
            case 'l':
                Mode(a, false);
                break;
            case 'n':
                if (a.Length > 0 && a[0] == 6)
                    Reply?.Invoke($"\u001b[{CursorRow + 1};{CursorCol + 1}R");
                else if (a.Length > 0 && a[0] == 5)
                    Reply?.Invoke("\u001b[0n");
                break;
            case 'c':
                if (_prefix == '\0')
                    Reply?.Invoke("\u001b[?1;2c");
                break;
        }
    }

    // ------------------------------------------------------------------ cursor & scrolling

    void MoveTo(int row, int col)
    {
        CursorRow = Math.Clamp(row, 0, Rows - 1);
        CursorCol = Math.Clamp(col, 0, Cols - 1);
        _wrapPending = false;
    }

    void SaveCursor()
    {
        _savedRow = CursorRow;
        _savedCol = CursorCol;
    }

    void RestoreCursor() => MoveTo(_savedRow, _savedCol);

    void LineFeed()
    {
        if (CursorRow == _bottom)
            ScrollUp(1);
        else if (CursorRow < Rows - 1)
            CursorRow++;
    }

    void ReverseIndex()
    {
        if (CursorRow == _top)
            ScrollDown(1);
        else if (CursorRow > 0)
            CursorRow--;
    }

    void ScrollUp(int n)
    {
        for (var i = 0; i < n; i++)
        {
            if (_top == 0 && _bottom == Rows - 1 && !InAltScreen)
            {
                _lines.Add(NewLine()); // the top row becomes scrollback
                if (_lines.Count > Rows + MaxScrollback)
                    _lines.RemoveAt(0);
            }
            else
            {
                _lines.RemoveAt(ScreenTop + _top);
                _lines.Insert(ScreenTop + _bottom, NewLine());
            }
        }
    }

    void ScrollDown(int n)
    {
        for (var i = 0; i < n; i++)
        {
            _lines.RemoveAt(ScreenTop + _bottom);
            _lines.Insert(ScreenTop + _top, NewLine());
        }
    }

    void SetRegion(int[] a)
    {
        var top = Arg(a, 0, 1) - 1;
        var bottom = Arg(a, 1, Rows) - 1;
        if (top < bottom && bottom < Rows)
        {
            _top = top;
            _bottom = bottom;
        }
        MoveTo(0, 0);
    }

    // ------------------------------------------------------------------ erase & edit

    void Fill(int row, int from, int to)
    {
        var line = Row(row);
        var e = Erased();
        for (var c = Math.Max(0, from); c <= Math.Min(to, Cols - 1); c++)
            line[c] = e;
    }

    void EraseDisplay(int mode)
    {
        switch (mode)
        {
            case 0:
                Fill(CursorRow, CursorCol, Cols - 1);
                for (var r = CursorRow + 1; r < Rows; r++)
                    Fill(r, 0, Cols - 1);
                break;
            case 1:
                for (var r = 0; r < CursorRow; r++)
                    Fill(r, 0, Cols - 1);
                Fill(CursorRow, 0, CursorCol);
                break;
            case 2:
                for (var r = 0; r < Rows; r++)
                    Fill(r, 0, Cols - 1);
                break;
            case 3:
                _lines.RemoveRange(0, ScreenTop);
                break;
        }
    }

    void EraseLine(int mode)
    {
        if (mode == 0)
            Fill(CursorRow, CursorCol, Cols - 1);
        else if (mode == 1)
            Fill(CursorRow, 0, CursorCol);
        else
            Fill(CursorRow, 0, Cols - 1);
    }

    void InsertLines(int n)
    {
        if (CursorRow < _top || CursorRow > _bottom)
            return;
        for (var i = 0; i < n; i++)
        {
            _lines.RemoveAt(ScreenTop + _bottom);
            _lines.Insert(ScreenTop + CursorRow, NewLine());
        }
    }

    void DeleteLines(int n)
    {
        if (CursorRow < _top || CursorRow > _bottom)
            return;
        for (var i = 0; i < n; i++)
        {
            _lines.RemoveAt(ScreenTop + CursorRow);
            _lines.Insert(ScreenTop + _bottom, NewLine());
        }
    }

    void DeleteChars(int n)
    {
        var line = Row(CursorRow);
        n = Math.Min(n, Cols - CursorCol);
        Array.Copy(line, CursorCol + n, line, CursorCol, Cols - CursorCol - n);
        Fill(CursorRow, Cols - n, Cols - 1);
    }

    void InsertChars(int n)
    {
        var line = Row(CursorRow);
        n = Math.Min(n, Cols - CursorCol);
        Array.Copy(line, CursorCol, line, CursorCol + n, Cols - CursorCol - n);
        Fill(CursorRow, CursorCol, CursorCol + n - 1);
    }

    void EraseChars(int n) => Fill(CursorRow, CursorCol, CursorCol + n - 1);

    void Reset()
    {
        _pen = Blank();
        _lines = new List<Cell[]>();
        for (var i = 0; i < Rows; i++)
            _lines.Add(NewLine());
        _mainLines = null;
        _top = 0;
        _bottom = Rows - 1;
        MoveTo(0, 0);
    }

    // ------------------------------------------------------------------ modes

    void Mode(int[] a, bool on)
    {
        if (_prefix != '?')
            return;
        foreach (var p in a)
        {
            switch (p)
            {
                case 1:
                    AppCursorKeys = on;
                    break;
                case 25:
                    CursorVisible = on;
                    break;
                case 2004:
                    BracketedPaste = on;
                    break;
                case 47:
                case 1047:
                case 1049:
                    SetAltScreen(on);
                    break;
            }
        }
    }

    void SetAltScreen(bool on)
    {
        if (on == InAltScreen)
            return;
        if (on)
        {
            _mainLines = _lines;
            _altRow = CursorRow;
            _altCol = CursorCol;
            _lines = new List<Cell[]>();
            for (var i = 0; i < Rows; i++)
                _lines.Add(NewLine());
            CursorRow = CursorCol = 0;
        }
        else
        {
            _lines = _mainLines!;
            _mainLines = null;
            CursorRow = _altRow;
            CursorCol = _altCol;
        }
        _top = 0;
        _bottom = Rows - 1;
        _wrapPending = false;
    }

    // ------------------------------------------------------------------ colors

    void Sgr(int[] a)
    {
        if (a.Length == 0)
            a = new[] { 0 };
        for (var i = 0; i < a.Length; i++)
        {
            var p = a[i];
            switch (p)
            {
                case 0:
                    _pen = Blank();
                    break;
                case 1:
                    _pen.Bold = true;
                    break;
                case 4:
                    _pen.Underline = true;
                    break;
                case 7:
                    _pen.Inverse = true;
                    break;
                case 22:
                    _pen.Bold = false;
                    break;
                case 24:
                    _pen.Underline = false;
                    break;
                case 27:
                    _pen.Inverse = false;
                    break;
                case 39:
                    _pen.Fg = -1;
                    break;
                case 49:
                    _pen.Bg = -1;
                    break;
                case >= 30 and <= 37:
                    _pen.Fg = Ansi16[p - 30];
                    break;
                case >= 40 and <= 47:
                    _pen.Bg = Ansi16[p - 40];
                    break;
                case >= 90 and <= 97:
                    _pen.Fg = Ansi16[p - 90 + 8];
                    break;
                case >= 100 and <= 107:
                    _pen.Bg = Ansi16[p - 100 + 8];
                    break;
                case 38 or 48:
                    int color;
                    if (i + 2 < a.Length && a[i + 1] == 5)
                    {
                        color = Xterm256(a[i + 2]);
                        i += 2;
                    }
                    else if (i + 4 < a.Length && a[i + 1] == 2)
                    {
                        color = (a[i + 2] << 16) | (a[i + 3] << 8) | a[i + 4];
                        i += 4;
                    }
                    else
                        break;
                    if (p == 38)
                        _pen.Fg = color;
                    else
                        _pen.Bg = color;
                    break;
            }
        }
    }

    static int Xterm256(int n)
    {
        if (n < 16)
            return Ansi16[Math.Max(0, n)];
        if (n < 232)
        {
            n -= 16;
            int Level(int v) => v == 0 ? 0 : 55 + 40 * v;
            return (Level(n / 36) << 16) | (Level(n / 6 % 6) << 8) | Level(n % 6);
        }
        var g = Math.Min(255, 8 + 10 * (n - 232));
        return (g << 16) | (g << 8) | g;
    }

    // ------------------------------------------------------------------ text extraction (copy)

    public string GetText(int startLine, int startCol, int endLine, int endCol)
    {
        var sb = new StringBuilder();
        for (var l = Math.Max(0, startLine); l <= Math.Min(endLine, _lines.Count - 1); l++)
        {
            var line = _lines[l];
            var from = l == startLine ? startCol : 0;
            var to = l == endLine ? Math.Min(endCol, line.Length - 1) : line.Length - 1;
            var row = new StringBuilder();
            for (var c = from; c <= to; c++)
                row.Append(line[c].Ch);
            sb.Append(row.ToString().TrimEnd());
            if (l < endLine)
                sb.Append('\n');
        }
        return sb.ToString();
    }
}
