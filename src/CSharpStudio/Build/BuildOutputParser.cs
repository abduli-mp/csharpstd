using System.Text.RegularExpressions;
using CSharpStudio.Models;

namespace CSharpStudio.Build;

/// <summary>Parses MSBuild / Roslyn diagnostic lines such as <c>/p/Program.cs(3,5): error CS1002: ; expected [/p/App.csproj]</c>.</summary>
public static class BuildOutputParser
{
    static readonly Regex Diagnostic = new(
        @"^\s*(?<file>.+?)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s+(?<sev>error|warning)\s+(?<code>[A-Za-z]+\d+):\s+(?<msg>.*?)(?:\s+\[[^\]]+\])?\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static LocationItem? TryParse(string line)
    {
        var m = Diagnostic.Match(line);
        if (!m.Success) return null;
        return new LocationItem(
            m.Groups["file"].Value,
            int.Parse(m.Groups["line"].Value),
            int.Parse(m.Groups["col"].Value),
            m.Groups["msg"].Value,
            m.Groups["sev"].Value,
            m.Groups["code"].Value);
    }
}
