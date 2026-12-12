using CSharpStudio.Services;
using Xunit;

namespace CSharpStudio.Tests;

public class SolutionParserTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "csstudio-" + Guid.NewGuid().ToString("N"));

    public SolutionParserTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Reads_projects_from_sln()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "A"));
        File.WriteAllText(Path.Combine(_dir, "A", "A.csproj"), "<Project/>");
        File.WriteAllText(Path.Combine(_dir, "x.sln"),
            "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"A\", \"A\\A.csproj\", \"{1}\"\r\nEndProject\r\n");

        var projects = SolutionParser.GetProjectFiles(Path.Combine(_dir, "x.sln"));
        Assert.Single(projects);
        Assert.EndsWith("A.csproj", projects[0]);
    }

    [Fact]
    public void Reads_projects_from_slnx()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "B"));
        File.WriteAllText(Path.Combine(_dir, "B", "B.csproj"), "<Project/>");
        File.WriteAllText(Path.Combine(_dir, "x.slnx"), "<Solution><Project Path=\"B/B.csproj\" /></Solution>");

        Assert.Single(SolutionParser.GetProjectFiles(Path.Combine(_dir, "x.slnx")));
    }
}
