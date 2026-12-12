using System.Text.RegularExpressions;

namespace CSharpStudio.Services;

/// <summary>Extracts .csproj paths from .sln and .slnx files without MSBuild.</summary>
public static class SolutionParser
{
    static readonly Regex SlnProject = new(
        "^Project\\(\"\\{[^}]+\\}\"\\)\\s*=\\s*\"[^\"]*\"\\s*,\\s*\"([^\"]+)\"",
        RegexOptions.Multiline | RegexOptions.Compiled);

    static readonly Regex SlnxProject = new("<Project\\s+Path=\"([^\"]+)\"", RegexOptions.Compiled);

    public static IReadOnlyList<string> GetProjectFiles(string solutionPath)
    {
        solutionPath = Path.GetFullPath(solutionPath);
        var dir = Path.GetDirectoryName(solutionPath)!;
        var text = File.ReadAllText(solutionPath);
        var regex = solutionPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) ? SlnxProject : SlnProject;

        return regex.Matches(text)
            .Select(m => m.Groups[1].Value)
            .Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.GetFullPath(Path.Combine(dir, p.Replace('\\', Path.DirectorySeparatorChar))))
            .Where(File.Exists)
            .Distinct()
            .ToList();
    }
}
