using CSharpStudio.Language;
using Microsoft.CodeAnalysis;
using Xunit;

namespace CSharpStudio.Tests;

/// <summary>These need a .NET SDK (reference pack) on the machine, which is a prerequisite of the IDE anyway.</summary>
public class RoslynServiceTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "csstudio-" + Guid.NewGuid().ToString("N"));
    readonly RoslynService _roslyn = new();

    public RoslynServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        _roslyn.Dispose();
        Directory.Delete(_dir, true);
    }

    string CreateProject(string source)
    {
        var csproj = Path.Combine(_dir, "App.csproj");
        File.WriteAllText(csproj,
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(_dir, "Program.cs"), source);
        _roslyn.OpenProject(csproj);
        return Path.Combine(_dir, "Program.cs");
    }

    [Fact]
    public async Task Reports_errors_and_accepts_valid_code()
    {
        var file = CreateProject("int x = ;");
        var bad = await _roslyn.GetDiagnosticsAsync(file, CancellationToken.None);
        Assert.Contains(bad, d => d.Severity == DiagnosticSeverity.Error);

        _roslyn.SetText(file, "Console.WriteLine(\"hi\");");
        var good = await _roslyn.GetDiagnosticsAsync(file, CancellationToken.None);
        Assert.DoesNotContain(good, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task Completes_members_after_dot()
    {
        const string source = "Console.";
        var file = CreateProject(source);
        var result = await _roslyn.GetCompletionsAsync(file, source.Length, '.', false, CancellationToken.None);
        Assert.NotNull(result);
        Assert.Contains(result!.List.ItemsList, i => i.DisplayText == "WriteLine");
    }

    [Fact]
    public async Task Goes_to_definition_in_same_project()
    {
        const string source = "Helper.Run();\nclass Helper { public static void Run() {} }";
        var file = CreateProject(source);
        var def = await _roslyn.GoToDefinitionAsync(file, source.IndexOf("Run", StringComparison.Ordinal), CancellationToken.None);
        Assert.Equal(file, def.FilePath);
        Assert.Equal(2, def.Line);
    }

    [Fact]
    public async Task Formats_code()
    {
        var file = CreateProject("class A{void M(){int x=1;}}");
        var changes = await _roslyn.FormatAsync(file, CancellationToken.None);
        Assert.NotEmpty(changes);
    }

    [Fact]
    public async Task Signature_help_lists_overloads()
    {
        const string source = "Console.WriteLine(";
        var file = CreateProject(source);
        var help = await _roslyn.GetSignatureHelpAsync(file, source.Length, CancellationToken.None);
        Assert.NotNull(help);
        Assert.NotEmpty(help!.Items);
    }
}
