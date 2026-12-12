using Microsoft.CodeAnalysis;

namespace CSharpStudio.Language;

public sealed record DiagnosticItem(
    int Start, int Length, DiagnosticSeverity Severity, string Id, string Message, int Line, int Column);

public sealed record SignatureItem(string Prefix, IReadOnlyList<string> Parameters, string Suffix);

public sealed record SignatureHelpResult(IReadOnlyList<SignatureItem> Items, int ActiveItem, int ActiveParameter);

/// <summary>Result of Go To Definition. Either a source location or an explanatory message.</summary>
public sealed record DefinitionResult(string? FilePath, int Line, int Column, string? Message);
