# Architecture notes

```
src/CSharpStudio
  Views/        MainWindow (XAML + wiring), Dialogs (code-built modals)
  ViewModels/   MainViewModel (state + non-visual commands), EditorTabViewModel, ProjectNodeViewModel
  Controls/     OutputPanel (read-only live output + stdin line)
  Editor/       EditorController (the one TextEditor), renderers, BracketMatcher, FindReplace
  Language/     RoslynService (single AdhocWorkspace), completion adapter, result records
  Build/        DotnetService, ManagedProcess, BuildOutputParser
  Services/     SettingsService, OutputService, SolutionParser
  Models/       AppSettings, ProjectItem, LocationItem
  Themes/       Studio.axaml (resources + styles), Palettes (colors needed from code)
```

## Decisions
1. **One editor control, many documents.** Tabs own a `TextDocument` (with undo stack); `EditorController` swaps
   `TextEditor.Document`. Memory stays flat regardless of tab count.
2. **Roslyn in-process, one reusable `AdhocWorkspace`.** Framework references come from the installed reference
   pack and are shared by all projects. Package references are read from `obj/project.assets.json`.
   Text is pushed to the workspace lazily (before queries, and on a 350 ms debounce for diagnostics).
3. **No MSBuildWorkspace.** It is heavy and fragile on Linux. Project files are only parsed for what the editor
   needs (output type, nullable, implicit usings, project references); the real build is `dotnet build`.
4. **Processes via `ManagedProcess`.** Raw char chunks (prompts without newline work), kill whole tree,
   `-nodeReuse:false` plus `dotnet build-server shutdown` at exit so nothing stays resident.
5. **Output is coalesced.** `OutputService` batches text and flushes at background priority so chatty programs
   cannot flood the UI thread; the output document is capped (~400k chars).
6. **UI/logic split.** ViewModels know nothing about controls; the window owns dialogs and editor wiring;
   `EditorController` is the only class that touches AvaloniaEdit and Roslyn together.
7. **Visual identity.** Graphite surfaces, a single amber accent (active tab edge, run button, selection),
   warm paper light theme, text-only toolbar, no icons or cards.
8. Colors that AvaloniaEdit needs in code live in `Palettes.cs` and must match `Studio.axaml`.
