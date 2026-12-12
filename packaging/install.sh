#!/usr/bin/env bash
# Per-user install (no root): copies the app to ~/.local/share/csharp-studio and registers a launcher.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEST="$HOME/.local/share/csharp-studio"
mkdir -p "$DEST" "$HOME/.local/bin" "$HOME/.local/share/applications"
cp -r "$HERE/app/." "$DEST/"
chmod +x "$DEST/CSharpStudio"
ln -sf "$DEST/CSharpStudio" "$HOME/.local/bin/csharp-studio"
sed "s#^Exec=.*#Exec=$DEST/CSharpStudio#" "$HERE/csharp-studio.desktop" \
  > "$HOME/.local/share/applications/csharp-studio.desktop"
echo "Installed. Start it from your application menu or run: csharp-studio"
echo "Requirements: .NET 10 runtime/SDK, fontconfig, libX11, libICU (Fedora: sudo dnf install dotnet-sdk-10.0)."
