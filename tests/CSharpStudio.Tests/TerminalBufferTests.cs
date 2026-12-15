using CSharpStudio.Terminal;
using Xunit;

namespace CSharpStudio.Tests;

public class TerminalBufferTests
{
    static string Row(TerminalBuffer b, int r) =>
        new string(b.GetLine(b.ScreenTop + r).Select(c => c.Ch).ToArray()).TrimEnd();

    [Fact]
    public void Wraps_at_the_right_edge()
    {
        var b = new TerminalBuffer(5, 3);
        b.Feed("abcdefg");
        Assert.Equal("abcde", Row(b, 0));
        Assert.Equal("fg", Row(b, 1));
    }

    [Fact]
    public void Erase_line_after_cursor_move()
    {
        var b = new TerminalBuffer(10, 3);
        b.Feed("hello\u001b[1;1H\u001b[K");
        Assert.Equal("", Row(b, 0));
    }

    [Fact]
    public void Applies_and_resets_colors()
    {
        var b = new TerminalBuffer(10, 3);
        b.Feed("\u001b[31mX\u001b[0mY");
        var line = b.GetLine(b.ScreenTop);
        Assert.NotEqual(-1, line[0].Fg);
        Assert.Equal(-1, line[1].Fg);
    }

    [Fact]
    public void Scrolling_keeps_history()
    {
        var b = new TerminalBuffer(10, 3);
        b.Feed("1\r\n2\r\n3\r\n4");
        Assert.Equal("4", Row(b, 2));
        Assert.Equal(4, b.LineCount);
    }

    [Fact]
    public void Answers_cursor_position_requests()
    {
        var b = new TerminalBuffer(10, 3);
        string? reply = null;
        b.Reply += s => reply = s;
        b.Feed("ab\u001b[6n");
        Assert.Equal("\u001b[1;3R", reply);
    }
}