using CSharpStudio.Editor;
using Xunit;

namespace CSharpStudio.Tests;

public class BracketMatcherTests
{
    static (int, int)? Find(string text, int caret) =>
        BracketMatcher.Find(i => text[i], text.Length, caret) is { } p ? (p.Bracket, p.Match) : null;

    [Fact]
    public void Matches_opening_bracket_after_caret() =>
        Assert.Equal((0, 4), Find("(a b)", 0));

    [Fact]
    public void Matches_closing_bracket_before_caret() =>
        Assert.Equal((4, 0), Find("(a b)", 5));

    [Fact]
    public void Respects_nesting() =>
        Assert.Equal((0, 5), Find("(a(b))", 0));

    [Fact]
    public void Returns_null_when_unbalanced() =>
        Assert.Null(Find("(a(b)", 0));

    [Fact]
    public void Returns_null_without_brackets() =>
        Assert.Null(Find("abc", 1));
}
