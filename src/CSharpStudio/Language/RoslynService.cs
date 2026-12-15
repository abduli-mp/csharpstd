using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using CSharpStudio.Models;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.QuickInfo;
using Microsoft.CodeAnalysis.Text;

namespace CSharpStudio.Language;

public sealed class CompletionResult
{
    public required Microsoft.CodeAnalysis.Document Document { get; init; }
    public required CompletionService Service { get; init; }
    public required CompletionList List { get; init; }
}

/// <summary>
/// One reusable <see cref="AdhocWorkspace"/> holds every open project. Roslyn is used in-process
/// (no language server). Framework references are loaded once and shared between all projects.
/// Mutations are serialised by a lock; queries run against immutable solution snapshots.
/// </summary>
public sealed class RoslynService : IDisposable
{
    static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        "node_modules",
    };

    static readonly Lazy<IReadOnlyList<MetadataReference>> FrameworkReferences = new(
        LoadFrameworkReferences,
        LazyThreadSafetyMode.ExecutionAndPublication
    );

    const string ImplicitUsingsSource =
        "global using System;\nglobal using System.Collections.Generic;\nglobal using System.IO;\n"
        + "global using System.Linq;\nglobal using System.Net.Http;\nglobal using System.Threading;\n"
        + "global using System.Threading.Tasks;\n";

    readonly object _gate = new();
    readonly Dictionary<string, ProjectId> _projects = new(PathComparer);
    readonly Dictionary<string, DocumentId> _documents = new(PathComparer);
    AdhocWorkspace? _workspace;
    ProjectId? _misc;

    // ---------------------------------------------------------------- workspace plumbing

    AdhocWorkspace WorkspaceLocked()
    {
        if (_workspace != null)
            return _workspace;

        var host = MefHostServices.Create(
            new[]
            {
                Assembly.Load("Microsoft.CodeAnalysis.Workspaces"),
                Assembly.Load("Microsoft.CodeAnalysis.CSharp.Workspaces"),
                Assembly.Load("Microsoft.CodeAnalysis.Features"),
                Assembly.Load("Microsoft.CodeAnalysis.CSharp.Features"),
            }
        );

        return _workspace = new AdhocWorkspace(host);
    }

    /// <summary>Creates the workspace and loads framework references so the first completion is fast.</summary>
    public void WarmUp()
    {
        lock (_gate)
        {
            var ws = WorkspaceLocked();
            MiscLocked(ws);
        }
    }

    ProjectId MiscLocked(AdhocWorkspace ws)
    {
        if (_misc != null)
            return _misc;

        var pid = ProjectId.CreateNewId("Miscellaneous");

        var info = ProjectInfo.Create(
            pid,
            VersionStamp.Create(),
            "Miscellaneous",
            "Miscellaneous",
            LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(
                OutputKind.ConsoleApplication,
                nullableContextOptions: NullableContextOptions.Enable
            ),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            metadataReferences: FrameworkReferences.Value
        );

        ws.AddProject(info);
        return _misc = pid;
    }

    public bool HasProject(string csprojPath)
    {
        lock (_gate)
            return _projects.ContainsKey(Path.GetFullPath(csprojPath));
    }

    public void OpenProject(string csprojPath)
    {
        csprojPath = Path.GetFullPath(csprojPath);

        var projectText = SafeRead(csprojPath);
        var dir = Path.GetDirectoryName(csprojPath)!;
        var files = EnumerateSourceFiles(dir);
        var references = BuildReferences(dir);
        var name = Path.GetFileNameWithoutExtension(csprojPath);

        lock (_gate)
        {
            if (_projects.ContainsKey(csprojPath))
                return;

            var ws = WorkspaceLocked();
            var pid = ProjectId.CreateNewId(name);

            var documents = new List<DocumentInfo>();

            foreach (var f in files)
            {
                var info = CreateDocument(pid, f, SafeRead(f));
                documents.Add(info);
                _documents[f] = info.Id;
            }

            if (
                Regex.IsMatch(
                    projectText,
                    @"<ImplicitUsings>\s*(enable|true)\s*</ImplicitUsings>",
                    RegexOptions.IgnoreCase
                )
            )
            {
                documents.Add(
                    DocumentInfo.Create(
                        DocumentId.CreateNewId(pid),
                        "ImplicitUsings.g.cs",
                        loader: TextLoader.From(
                            TextAndVersion.Create(
                                SourceText.From(ImplicitUsingsSource),
                                VersionStamp.Create()
                            )
                        )
                    )
                );
            }

            var project = ProjectInfo.Create(
                pid,
                VersionStamp.Create(),
                name,
                name,
                LanguageNames.CSharp,
                filePath: csprojPath,
                compilationOptions: CreateOptions(projectText),
                parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
                documents: documents,
                metadataReferences: references
            );

            ws.AddProject(project);
            _projects[csprojPath] = pid;
            LinkProjectReferencesLocked(ws);
        }
    }

    public void CloseProject(string csprojPath)
    {
        csprojPath = Path.GetFullPath(csprojPath);

        lock (_gate)
        {
            if (_workspace == null || !_projects.Remove(csprojPath, out var pid))
                return;

            _workspace.TryApplyChanges(_workspace.CurrentSolution.RemoveProject(pid));

            foreach (
                var key in _documents
                    .Where(kv => kv.Value.ProjectId == pid)
                    .Select(kv => kv.Key)
                    .ToList()
            )
            {
                _documents.Remove(key);
            }
        }
    }

    /// <summary>Re-reads NuGet assets and project references (call after restore / build / package changes).</summary>
    public void RefreshProjectReferences(string csprojPath)
    {
        csprojPath = Path.GetFullPath(csprojPath);

        var refs = BuildReferences(Path.GetDirectoryName(csprojPath)!);

        lock (_gate)
        {
            if (_workspace == null || !_projects.TryGetValue(csprojPath, out var pid))
                return;

            _workspace.TryApplyChanges(
                _workspace.CurrentSolution.WithProjectMetadataReferences(pid, refs)
            );

            LinkProjectReferencesLocked(_workspace);
        }
    }

    void LinkProjectReferencesLocked(AdhocWorkspace ws)
    {
        var solution = ws.CurrentSolution;

        foreach (var (csproj, pid) in _projects)
        {
            var text = SafeRead(csproj);
            var dir = Path.GetDirectoryName(csproj)!;
            var refs = new List<ProjectReference>();

            foreach (
                Match m in Regex.Matches(
                    text,
                    "<ProjectReference\\s+Include=\"([^\"]+)\"",
                    RegexOptions.IgnoreCase
                )
            )
            {
                var path = Path.GetFullPath(
                    Path.Combine(dir, m.Groups[1].Value.Replace('\\', Path.DirectorySeparatorChar))
                );

                if (_projects.TryGetValue(path, out var target) && target != pid)
                    refs.Add(new ProjectReference(target));
            }

            solution = solution.WithProjectReferences(pid, refs);
        }

        ws.TryApplyChanges(solution);
    }

    /// <summary>Pushes the current editor text into the workspace (adds the document if it is new).</summary>
    public void SetText(string path, string text)
    {
        path = Path.GetFullPath(path);

        lock (_gate)
        {
            var ws = WorkspaceLocked();

            if (_documents.TryGetValue(path, out var id))
            {
                if (ws.CurrentSolution.GetDocument(id) != null)
                {
                    ws.TryApplyChanges(
                        ws.CurrentSolution.WithDocumentText(id, SourceText.From(text))
                    );
                    return;
                }

                _documents.Remove(path);
            }

            var owner = FindOwnerProject(path);
            var pid = owner != null && _projects.TryGetValue(owner, out var p) ? p : MiscLocked(ws);

            var info = CreateDocument(pid, path, text);
            ws.TryApplyChanges(ws.CurrentSolution.AddDocument(info));
            _documents[path] = info.Id;
        }
    }

    Microsoft.CodeAnalysis.Document? GetDocument(string path)
    {
        path = Path.GetFullPath(path);

        lock (_gate)
        {
            if (_workspace == null || !_documents.TryGetValue(path, out var id))
                return null;

            return _workspace.CurrentSolution.GetDocument(id);
        }
    }

    static DocumentInfo CreateDocument(ProjectId pid, string path, string text) =>
        DocumentInfo.Create(
            DocumentId.CreateNewId(pid),
            Path.GetFileName(path),
            loader: TextLoader.From(
                TextAndVersion.Create(SourceText.From(text), VersionStamp.Create(), path)
            ),
            filePath: path
        );

    static CSharpCompilationOptions CreateOptions(string projectText)
    {
        var kind = Regex.IsMatch(projectText, @"<OutputType>\s*Library", RegexOptions.IgnoreCase)
            ? OutputKind.DynamicallyLinkedLibrary
            : OutputKind.ConsoleApplication;

        var nullable = Regex.IsMatch(projectText, @"<Nullable>\s*enable", RegexOptions.IgnoreCase)
            ? NullableContextOptions.Enable
            : NullableContextOptions.Disable;

        var allowUnsafe = Regex.IsMatch(
            projectText,
            @"<AllowUnsafeBlocks>\s*true",
            RegexOptions.IgnoreCase
        );

        return new CSharpCompilationOptions(
            kind,
            nullableContextOptions: nullable,
            allowUnsafe: allowUnsafe
        );
    }

    static string SafeRead(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception)
        {
            return "";
        }
    }

    static string? FindOwnerProject(string path)
    {
        var dir = Path.GetDirectoryName(path);

        while (!string.IsNullOrEmpty(dir))
        {
            try
            {
                var cs = Directory.EnumerateFiles(dir, "*.csproj").FirstOrDefault();
                if (cs != null)
                    return Path.GetFullPath(cs);
            }
            catch (Exception)
            { /* unreadable directory */
            }

            dir = Path.GetDirectoryName(dir);
        }

        return null;
    }

    static List<string> EnumerateSourceFiles(string root)
    {
        var result = new List<string>();
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var dir = stack.Pop();

            try
            {
                result.AddRange(Directory.EnumerateFiles(dir, "*.cs"));

                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    var name = Path.GetFileName(sub);

                    if (SkippedDirectories.Contains(name) || name.StartsWith('.'))
                        continue;

                    if (Directory.EnumerateFiles(sub, "*.csproj").Any())
                        continue;

                    stack.Push(sub);
                }
            }
            catch (Exception)
            { /* skip unreadable directories */
            }
        }

        return result;
    }

    // ---------------------------------------------------------------- references

    static IReadOnlyList<MetadataReference> BuildReferences(string projectDirectory)
    {
        var list = new List<MetadataReference>(FrameworkReferences.Value);
        list.AddRange(LoadPackageReferences(projectDirectory));
        return list;
    }

    static IReadOnlyList<MetadataReference> LoadFrameworkReferences()
    {
        var paths = new List<string>();
        var refDir = FindReferencePackDirectory();

        if (refDir != null)
        {
            paths.AddRange(Directory.EnumerateFiles(refDir, "*.dll"));
        }
        else
        {
            var runtimeDir = RuntimeEnvironment.GetRuntimeDirectory();

            foreach (var f in Directory.EnumerateFiles(runtimeDir, "*.dll"))
            {
                var n = Path.GetFileName(f);

                if (
                    n.StartsWith("System.", StringComparison.Ordinal)
                    || n
                        is "netstandard.dll"
                            or "mscorlib.dll"
                            or "Microsoft.CSharp.dll"
                            or "WindowsBase.dll"
                            or "Microsoft.VisualBasic.Core.dll"
                )
                {
                    paths.Add(f);
                }
            }
        }

        var refs = new List<MetadataReference>();

        foreach (var p in paths)
        {
            try
            {
                AssemblyName.GetAssemblyName(p);
                refs.Add(MetadataReference.CreateFromFile(p));
            }
            catch (Exception)
            { /* not a managed assembly */
            }
        }

        return refs;
    }

    static string? FindReferencePackDirectory()
    {
        try
        {
            // The IDE ships its own runtime, so the reference pack lives in the SDK, not next to the IDE.
            var roots = new List<string>();

            // SDK installed privately by CSharpStudio.
            roots.Add(CSharpStudio.Build.DotnetService.PrivateSdkDirectory);

            var env = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (!string.IsNullOrEmpty(env))
                roots.Add(env);

            roots.Add(
                Path.GetFullPath(
                    Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..")
                )
            );

            roots.Add(
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".dotnet"
                )
            );

            if (OperatingSystem.IsWindows())
            {
                roots.Add(
                    Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                        "dotnet"
                    )
                );
            }
            else
            {
                roots.AddRange(
                    new[]
                    {
                        "/usr/lib64/dotnet",
                        "/usr/lib/dotnet",
                        "/usr/share/dotnet",
                        "/opt/dotnet",
                    }
                );
            }

            foreach (var root in roots)
            {
                var packs = Path.Combine(root, "packs", "Microsoft.NETCore.App.Ref");

                if (!Directory.Exists(packs))
                    continue;

                var best = Directory
                    .GetDirectories(packs)
                    .Select(d => (Dir: d, Version: ParseVersion(Path.GetFileName(d))))
                    .OrderByDescending(x => x.Version)
                    .FirstOrDefault();

                if (best.Dir == null)
                    continue;

                var refRoot = Path.Combine(best.Dir, "ref");

                if (!Directory.Exists(refRoot))
                    continue;

                var tfm = Directory
                    .GetDirectories(refRoot)
                    .OrderBy(d => d, StringComparer.Ordinal)
                    .LastOrDefault();

                if (tfm != null)
                    return tfm;
            }
        }
        catch (Exception)
        {
            // Fall through to the runtime-assembly fallback.
        }

        return null;
    }

    static Version ParseVersion(string text)
    {
        var core = text.Split('-')[0];
        return Version.TryParse(core, out var v) ? v : new Version(0, 0);
    }

    static IEnumerable<MetadataReference> LoadPackageReferences(string projectDirectory)
    {
        var result = new List<MetadataReference>();
        var assets = Path.Combine(projectDirectory, "obj", "project.assets.json");

        if (!File.Exists(assets))
            return result;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(assets));
            var root = doc.RootElement;

            var folders = root.GetProperty("packageFolders")
                .EnumerateObject()
                .Select(p => p.Name)
                .ToList();

            var firstTarget = root.GetProperty("targets").EnumerateObject().FirstOrDefault();

            if (firstTarget.Value.ValueKind != JsonValueKind.Object)
                return result;

            var seen = new HashSet<string>(PathComparer);

            foreach (var lib in firstTarget.Value.EnumerateObject())
            {
                var value = lib.Value;

                if (!value.TryGetProperty("type", out var type) || type.GetString() != "package")
                    continue;

                if (!value.TryGetProperty("compile", out var compile))
                    continue;

                var slash = lib.Name.IndexOf('/');
                if (slash < 0)
                    continue;

                var id = lib.Name[..slash].ToLowerInvariant();
                var version = lib.Name[(slash + 1)..];

                foreach (var file in compile.EnumerateObject())
                {
                    if (file.Name.EndsWith("_._", StringComparison.Ordinal))
                        continue;

                    var relative = file.Name.Replace('/', Path.DirectorySeparatorChar);

                    foreach (var folder in folders)
                    {
                        var full = Path.Combine(folder, id, version, relative);

                        if (!File.Exists(full))
                            continue;

                        if (seen.Add(full))
                            result.Add(MetadataReference.CreateFromFile(full));

                        break;
                    }
                }
            }
        }
        catch (Exception)
        {
            // Malformed or in-flight assets file: keep framework references only.
        }

        return result;
    }

    // ---------------------------------------------------------------- language features

    public async Task<IReadOnlyList<DiagnosticItem>> GetDiagnosticsAsync(
        string path,
        CancellationToken ct
    )
    {
        var doc = GetDocument(path);
        if (doc == null)
            return Array.Empty<DiagnosticItem>();

        var model = await doc.GetSemanticModelAsync(ct).ConfigureAwait(false);
        var text = await doc.GetTextAsync(ct).ConfigureAwait(false);

        if (model == null)
            return Array.Empty<DiagnosticItem>();

        var list = new List<DiagnosticItem>();

        foreach (var d in model.GetDiagnostics(cancellationToken: ct))
        {
            if (d.Severity < DiagnosticSeverity.Warning || !d.Location.IsInSource)
                continue;

            var span = d.Location.SourceSpan;
            var start = text.Lines.GetLinePositionSpan(span).Start;

            list.Add(
                new DiagnosticItem(
                    span.Start,
                    span.Length,
                    d.Severity,
                    d.Id,
                    d.GetMessage(),
                    start.Line + 1,
                    start.Character + 1
                )
            );
        }

        return list.OrderBy(d => d.Start).ToList();
    }

    public async Task<CompletionResult?> GetCompletionsAsync(
        string path,
        int offset,
        char? typed,
        bool manual,
        CancellationToken ct
    )
    {
        var doc = GetDocument(path);
        if (doc == null)
            return null;

        var service = CompletionService.GetService(doc);
        if (service == null)
            return null;

        var trigger =
            manual || typed == null
                ? CompletionTrigger.Invoke
                : CompletionTrigger.CreateInsertionTrigger(typed.Value);

        var list = await service
            .GetCompletionsAsync(doc, offset, trigger, cancellationToken: ct)
            .ConfigureAwait(false);

        if (list == null || list.ItemsList.Count == 0)
            return null;

        return new CompletionResult
        {
            Document = doc,
            Service = service,
            List = list,
        };
    }

    public async Task<string?> GetQuickInfoAsync(string path, int offset, CancellationToken ct)
    {
        var doc = GetDocument(path);
        if (doc == null)
            return null;

        var service = QuickInfoService.GetService(doc);
        if (service == null)
            return null;

        var info = await service.GetQuickInfoAsync(doc, offset, ct).ConfigureAwait(false);
        if (info == null)
            return null;

        var text = string.Join(
            "\n",
            info.Sections.Select(s => string.Concat(s.TaggedParts.Select(t => t.Text)))
        );

        return text.Trim().Length == 0 ? null : text.Trim();
    }

    public async Task<DefinitionResult> GoToDefinitionAsync(
        string path,
        int offset,
        CancellationToken ct
    )
    {
        var doc = GetDocument(path);

        if (doc == null)
            return new DefinitionResult(
                null,
                0,
                0,
                "This file is not part of an analysed project."
            );

        var symbol = await SymbolFinder
            .FindSymbolAtPositionAsync(doc, offset, ct)
            .ConfigureAwait(false);

        if (symbol == null)
            return new DefinitionResult(null, 0, 0, "No symbol at the cursor.");

        var location = symbol.Locations.FirstOrDefault(l =>
            l.IsInSource && !string.IsNullOrEmpty(l.SourceTree?.FilePath)
        );

        if (location == null)
        {
            var assembly = symbol.ContainingAssembly?.Name ?? "unknown assembly";

            return new DefinitionResult(
                null,
                0,
                0,
                $"'{symbol.ToDisplayString()}' is defined in metadata ({assembly}); no source is available."
            );
        }

        var pos = location.GetLineSpan().StartLinePosition;

        return new DefinitionResult(
            location.SourceTree!.FilePath,
            pos.Line + 1,
            pos.Character + 1,
            null
        );
    }

    public async Task<IReadOnlyList<LocationItem>> FindReferencesAsync(
        string path,
        int offset,
        CancellationToken ct
    )
    {
        var doc = GetDocument(path);
        if (doc == null)
            return Array.Empty<LocationItem>();

        var symbol = await SymbolFinder
            .FindSymbolAtPositionAsync(doc, offset, ct)
            .ConfigureAwait(false);

        if (symbol == null)
            return Array.Empty<LocationItem>();

        Solution solution;

        lock (_gate)
            solution = _workspace!.CurrentSolution;

        var items = new List<LocationItem>();

        var references = await SymbolFinder
            .FindReferencesAsync(symbol, solution, ct)
            .ConfigureAwait(false);

        foreach (var reference in references)
        {
            foreach (var loc in reference.Locations)
            {
                if (items.Count >= 500)
                    return items;

                var text = await loc.Document.GetTextAsync(ct).ConfigureAwait(false);
                var span = loc.Location.GetLineSpan().StartLinePosition;

                var line =
                    span.Line < text.Lines.Count ? text.Lines[span.Line].ToString().Trim() : "";

                items.Add(
                    new LocationItem(
                        loc.Document.FilePath ?? "",
                        span.Line + 1,
                        span.Character + 1,
                        line,
                        "ref"
                    )
                );
            }
        }

        return items;
    }

    public async Task<IReadOnlyList<TextChange>> FormatAsync(string path, CancellationToken ct)
    {
        var doc = GetDocument(path);
        if (doc == null)
            return Array.Empty<TextChange>();

        var formatted = await Formatter
            .FormatAsync(doc, cancellationToken: ct)
            .ConfigureAwait(false);

        var changes = await formatted.GetTextChangesAsync(doc, ct).ConfigureAwait(false);

        return changes.ToList();
    }

    /// <summary>Signature help for the invocation / object creation enclosing the caret.</summary>
    public async Task<SignatureHelpResult?> GetSignatureHelpAsync(
        string path,
        int offset,
        CancellationToken ct
    )
    {
        var doc = GetDocument(path);
        if (doc == null)
            return null;

        var root = await doc.GetSyntaxRootAsync(ct).ConfigureAwait(false);
        var model = await doc.GetSemanticModelAsync(ct).ConfigureAwait(false);

        if (root == null || model == null)
            return null;

        var probe = Math.Clamp(offset - 1, 0, Math.Max(0, root.FullSpan.End - 1));
        var token = root.FindToken(probe);

        ArgumentListSyntax? args = null;

        for (var n = token.Parent; n != null; n = n.Parent)
        {
            if (
                n is ArgumentListSyntax al
                && offset >= al.OpenParenToken.Span.End
                && (al.CloseParenToken.IsMissing || offset <= al.CloseParenToken.SpanStart)
            )
            {
                args = al;
                break;
            }
        }

        if (args == null)
            return null;

        var methods = new List<IMethodSymbol>();
        ISymbol? chosen = null;

        switch (args.Parent)
        {
            case InvocationExpressionSyntax inv:
                methods.AddRange(model.GetMemberGroup(inv.Expression, ct).OfType<IMethodSymbol>());

                var invInfo = model.GetSymbolInfo(inv, ct);
                chosen = invInfo.Symbol;

                if (methods.Count == 0)
                {
                    if (invInfo.Symbol is IMethodSymbol m)
                        methods.Add(m);

                    methods.AddRange(invInfo.CandidateSymbols.OfType<IMethodSymbol>());
                }

                break;

            case ObjectCreationExpressionSyntax oc:
                AddConstructors(model.GetTypeInfo(oc, ct).Type, methods);
                chosen = model.GetSymbolInfo(oc, ct).Symbol;
                break;

            case ImplicitObjectCreationExpressionSyntax io:
                AddConstructors(model.GetTypeInfo(io, ct).Type, methods);
                chosen = model.GetSymbolInfo(io, ct).Symbol;
                break;
        }

        if (methods.Count == 0)
            return null;

        var distinct = methods
            .GroupBy(m => m.OriginalDefinition.ToDisplayString())
            .Select(g => g.First())
            .OrderBy(m => m.Parameters.Length)
            .ToList();

        var activeParameter = args.Arguments.GetSeparators().Count(s => s.Span.End <= offset);

        var activeItem = distinct.FindIndex(m =>
            chosen != null
            && SymbolEqualityComparer.Default.Equals(
                m.OriginalDefinition,
                chosen.OriginalDefinition
            )
        );

        if (activeItem < 0)
            activeItem = Math.Max(
                0,
                distinct.FindIndex(m => m.Parameters.Length > activeParameter)
            );

        var items = distinct.Select(m => ToItem(m, model, offset)).ToList();

        return new SignatureHelpResult(items, activeItem, activeParameter);
    }

    static void AddConstructors(ITypeSymbol? type, List<IMethodSymbol> target)
    {
        if (type is INamedTypeSymbol named)
        {
            target.AddRange(
                named.InstanceConstructors.Where(c =>
                    c.DeclaredAccessibility != Accessibility.Private
                )
            );
        }
    }

    static SignatureItem ToItem(IMethodSymbol m, SemanticModel model, int position)
    {
        var isCtor = m.MethodKind == MethodKind.Constructor;
        var ret = isCtor ? "" : m.ReturnType.ToMinimalDisplayString(model, position) + " ";
        var container = !isCtor && m.ContainingType != null ? m.ContainingType.Name + "." : "";

        var name = isCtor ? m.ContainingType.Name : m.Name;

        var parameters = m
            .Parameters.Select(p => p.ToMinimalDisplayString(model, position))
            .ToList();

        return new SignatureItem($"{ret}{container}{name}(", parameters, ")");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _workspace?.Dispose();
            _workspace = null;
            _projects.Clear();
            _documents.Clear();
            _misc = null;
        }
    }
}
