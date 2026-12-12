#!/usr/bin/env bash
# Builds a Linux x64 release and packages it as a tar.gz (and a .deb when dpkg-deb is available).
# Usage: scripts/publish-linux.sh [--self-contained]
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$ROOT/artifacts/linux-x64"
VERSION="${VERSION:-0.1.0}"
SELF_CONTAINED=false
[[ "${1:-}" == "--self-contained" ]] && SELF_CONTAINED=true

rm -rf "$OUT" && mkdir -p "$OUT/app"
dotnet publish "$ROOT/src/CSharpStudio/CSharpStudio.csproj" \
  -c Release -r linux-x64 --self-contained "$SELF_CONTAINED" \
  -p:DebugType=none -o "$OUT/app"

cp "$ROOT/packaging/csharp-studio.desktop" "$OUT/"
cp "$ROOT/packaging/install.sh" "$OUT/"
chmod +x "$OUT/install.sh" "$OUT/app/CSharpStudio"

tar -C "$OUT" -czf "$ROOT/artifacts/csharp-studio-$VERSION-linux-x64.tar.gz" app csharp-studio.desktop install.sh
echo "Created artifacts/csharp-studio-$VERSION-linux-x64.tar.gz"

if command -v dpkg-deb >/dev/null; then
  PKG="$OUT/deb"
  mkdir -p "$PKG/DEBIAN" "$PKG/opt/csharp-studio" "$PKG/usr/bin" "$PKG/usr/share/applications"
  cp -r "$OUT/app/." "$PKG/opt/csharp-studio/"
  ln -sf /opt/csharp-studio/CSharpStudio "$PKG/usr/bin/csharp-studio"
  sed 's#^Exec=.*#Exec=/opt/csharp-studio/CSharpStudio#' "$ROOT/packaging/csharp-studio.desktop" \
    > "$PKG/usr/share/applications/csharp-studio.desktop"
  cat > "$PKG/DEBIAN/control" <<CONTROL
Package: csharp-studio
Version: $VERSION
Section: devel
Priority: optional
Architecture: amd64
Maintainer: CSharp Studio
Depends: libicu-dev | libicu74 | libicu72 | libicu70, libfontconfig1, libx11-6
Description: Lightweight C# IDE built on Avalonia and Roslyn
CONTROL
  dpkg-deb --build "$PKG" "$ROOT/artifacts/csharp-studio_${VERSION}_amd64.deb"
fi
echo "For Fedora: extract the tar.gz and run ./install.sh (installs to ~/.local, no root needed)."
