# CSharp Studio

A small C# editor for Linux and Windows. It's built with Avalonia and Roslyn, and I started it because the big IDEs are slow on my laptop.

It's early. Things will be rough.

## What it does

- Open or create C# console projects (`.csproj`, `.sln`)
- Syntax highlighting, completion, error squiggles, go to definition, find references, formatting
- Build and run with a built-in console, including `Console.ReadLine`
- NuGet packages and project references through the `dotnet` CLI
- Dark and light themes, remembers your last session

## Install (Linux)

Download from the [latest release](https://github.com/abduli-mp/csharp-studio/releases/latest):

- **AppImage** (any distro): `chmod +x CSharpStudio-x86_64.AppImage && ./CSharpStudio-x86_64.AppImage`
- **.deb** (Ubuntu, Debian, Mint): `sudo apt install ./csharp-studio_*_amd64.deb`
- **.rpm** (Fedora, RHEL): `sudo dnf install ./csharp-studio-*.x86_64.rpm`

On first start CSharp Studio offers to download the .NET SDK if you don't have it.
If the AppImage won't start on Ubuntu 22.04 or later, install FUSE: `sudo apt install libfuse2t64`.

The installer sets up the system libraries and the .NET SDK if you don't have them. It installs into your home folder, no root needed except for the libraries. `./csharp-studio.run --help` lists the options. To remove it, run `./csharp-studio.run --uninstall`.

Works on Ubuntu, Debian, Fedora, Arch and openSUSE style distros. Alpine isn't supported.

## Build from source

You need the .NET 10 SDK.

```bash
git clone https://github.com/abduli-mp/csharp-studio.git
cd csharp-studio
dotnet run --project src/CSharpStudio
```

Tests: `dotnet test`

## Shortcuts

| | |
|---|---|
| F5 | Run |
| Ctrl+Shift+B | Build |
| F12 | Go to definition |
| Ctrl+Space | Completion |
| Ctrl+F / Ctrl+H | Find / replace |

You can change them in Settings.

## Known gaps

- No debugger.
- The console isn't a real terminal, so `Console.ReadKey` and `Console.Clear` don't work.
- Framework types open as "defined in metadata", there's no decompiler yet.

Made with ❤︎⁠ by Abduli-mp