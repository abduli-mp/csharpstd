namespace CSharpStudio.Models;

/// <summary>A navigable location: a diagnostic, build error or reference.</summary>
public sealed record LocationItem(
    string FilePath,
    int Line,
    int Column,
    string Message,
    string Kind,
    string Code = "")
{
    public bool IsError => Kind == "error";
    public bool IsWarning => Kind == "warning";
    public bool IsReference => Kind == "ref";
    public string Where => string.IsNullOrEmpty(FilePath) ? "" : $"{Path.GetFileName(FilePath)}:{Line}";
}
