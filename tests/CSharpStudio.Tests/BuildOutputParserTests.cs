using CSharpStudio.Build;
using Xunit;

namespace CSharpStudio.Tests;

public class BuildOutputParserTests
{
    [Fact]
    public void Parses_linux_error_with_project_suffix()
    {
        var d = BuildOutputParser.TryParse(
            "/home/u/App/Program.cs(3,5): error CS1002: ; expected [/home/u/App/App.csproj]");
        Assert.NotNull(d);
        Assert.Equal("/home/u/App/Program.cs", d!.FilePath);
        Assert.Equal(3, d.Line);
        Assert.Equal(5, d.Column);
        Assert.Equal("error", d.Kind);
        Assert.Equal("CS1002", d.Code);
        Assert.Equal("; expected", d.Message);
    }

    [Fact]
    public void Parses_windows_warning_with_end_position()
    {
        var d = BuildOutputParser.TryParse(@"C:\src\App\Foo.cs(10,2,10,9): warning CS8618: Non-nullable field 'x' is uninitialized.");
        Assert.NotNull(d);
        Assert.Equal(@"C:\src\App\Foo.cs", d!.FilePath);
        Assert.True(d.IsWarning);
        Assert.Equal(10, d.Line);
    }

    [Theory]
    [InlineData("Build succeeded.")]
    [InlineData("  Determining projects to restore...")]
    [InlineData("")]
    public void Ignores_non_diagnostic_lines(string line) => Assert.Null(BuildOutputParser.TryParse(line));
}
