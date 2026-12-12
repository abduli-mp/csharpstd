namespace CSharpStudio.Models;

/// <summary>A .csproj that is currently open in the IDE.</summary>
public sealed class ProjectItem
{
    public required string Name { get; init; }
    public required string ProjectFile { get; init; }
    public required string Directory { get; init; }

    public override string ToString() => Name;
}
