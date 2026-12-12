namespace CSharpStudio.Editor;

/// <summary>
/// Finds the bracket matching the one next to the caret. It works on a char accessor so it never needs
/// to copy the document. Strings and comments are not special-cased; the scan is bounded.
/// </summary>
public static class BracketMatcher
{
    const string Open = "([{";
    const string Close = ")]}";
    const int MaxScan = 40_000;

    /// <summary>Returns (bracketOffset, matchOffset) or null.</summary>
    public static (int Bracket, int Match)? Find(Func<int, char> charAt, int length, int caret)
    {
        foreach (var pos in new[] { caret - 1, caret })
        {
            if (pos < 0 || pos >= length) continue;
            var c = charAt(pos);

            var openIndex = Open.IndexOf(c);
            if (openIndex >= 0)
            {
                var match = Scan(charAt, length, pos, c, Close[openIndex], +1);
                if (match >= 0) return (pos, match);
                continue;
            }

            var closeIndex = Close.IndexOf(c);
            if (closeIndex >= 0)
            {
                var match = Scan(charAt, length, pos, c, Open[closeIndex], -1);
                if (match >= 0) return (pos, match);
            }
        }
        return null;
    }

    static int Scan(Func<int, char> charAt, int length, int from, char self, char other, int step)
    {
        var depth = 0;
        var limit = Math.Min(MaxScan, step > 0 ? length - from : from + 1);
        for (var i = 0; i < limit; i++)
        {
            var pos = from + i * step;
            var c = charAt(pos);
            if (c == self) depth++;
            else if (c == other && --depth == 0) return pos;
        }
        return -1;
    }
}
