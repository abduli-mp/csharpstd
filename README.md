# CSharp Studio

A lightweight, Linux-first C# IDE written in C# (.NET 10, Avalonia UI, AvaloniaEdit + TextMate, Roslyn).

> **Status: first demo, written without access to a .NET SDK.** The code has not been compiled or run by its
> author. Expect a few compile errors on the first `dotnet build` (API names, package versions). Paste them
> back and they are quick to fix. Everything below describes what the code is designed to do, not what has been verified.

## Requirements
* .NET 10 SDK (the IDE itself and the projects it builds)
* Linux: fontconfig, libX11, libICU (Fedora: `sudo dnf install dotnet-sdk-10.0`; Ubuntu: `sudo apt install dotnet-sdk-10.0`)
* Windows 11: .NET 10 SDK

## Build and run
```bash
dotnet restore
dotnet build
dotnet run --project src/CSharpStudio
dotnet test
```
If restore fails on a package version, change the floating versions in `src/CSharpStudio/CSharpStudio.csproj`
(`Avalonia 11.3.*`, `AvaloniaEdit 11.3.*`, `Microsoft.CodeAnalysis 4.12.0`) to versions that exist on nuget.org.

## Features (by roadmap phase)
| Phase | Implemented in code |
|---|---|
| 1 Core | Main window, lazy explorer tree, AvaloniaEdit + TextMate C# highlighting, tabs, open/save, create console projects, build, run, live stdout/stderr, stop |
| 2 Editor | New C# files, dirty marker, find/replace bar, configurable shortcuts, C# auto-indent, bracket matching, Roslyn formatting |
| 3 Roslyn | Completion, live debounced diagnostics (squiggles + Problems), signature help, hover, go to definition, find references |
| 4 Projects | Open .csproj/.sln/.slnx (several projects at once), NuGet add/remove/list/search via `dotnet`, project references, SDK detection, Debug/Release |
| 5 Execution | Build only, run, stdin line input (Ctrl+D = EOF), stop (kills process tree), build error list |
| 6 Settings | Dark/Light theme, font, size, tab width, shortcuts, recent projects, session restore (`~/.config/CSharpStudio/settings.json`) |
| 7 Platforms | `scripts/publish-linux.sh` (tar.gz, .deb, per-user installer), `scripts/publish-windows.ps1` |

## Default shortcuts
Ctrl+Shift+N new project · Ctrl+Shift+O open · Ctrl+N new file · Ctrl+S / Ctrl+Shift+S save · Ctrl+W close tab ·
Ctrl+F find · Ctrl+H replace · Shift+Alt+F format · F12 definition · Shift+F12 references · Ctrl+Space completion ·
Ctrl+Shift+Space signature help · Ctrl+Shift+B build · F5 run · Shift+F5 stop · Ctrl+, settings

## Known limitations
* IntelliSense uses the newest installed .NET reference pack, not the project's own target framework.
* NuGet types resolve only after a restore (`obj/project.assets.json` must exist); they refresh after each build.
* External file changes are not watched; Roslyn sees what is in the editor or was read when the project opened.
* Go to Definition for framework types reports "defined in metadata" (no decompiler).
* Bracket matching ignores strings and comments.
* No debugger.
