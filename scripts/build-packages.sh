#!/usr/bin/env bash
# Builds an AppImage, a .deb and an .rpm from one self-contained publish.
# Needs: .NET 10 SDK, curl, ruby + rpm + fpm (sudo gem install fpm).
# Usage: bash scripts/build-packages.sh [version]
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
VERSION="${1:-0.1.2}"
OUT="$ROOT/artifacts"
STAGE="$OUT/pkg-stage"
ICON="$ROOT/src/CSharpStudio/Assets/app.png"
ICON_SVG="$ROOT/packaging/csharp-studio.svg"

rm -rf "$STAGE"
mkdir -p "$STAGE/app" "$OUT"

dotnet publish "$ROOT/src/CSharpStudio/CSharpStudio.csproj" \
  -c Release -r linux-x64 --self-contained true \
  -p:DebugType=none -p:DebugSymbols=false -o "$STAGE/app"
chmod +x "$STAGE/app/CSharpStudio"

# ------------------------------------------------------------------ AppImage
APPDIR="$STAGE/AppDir"
mkdir -p "$APPDIR/usr/lib/csharp-studio"
cp -r "$STAGE/app/." "$APPDIR/usr/lib/csharp-studio/"
cp "$ICON" "$APPDIR/csharp-studio.png"
ln -s csharp-studio.png "$APPDIR/.DirIcon"

cat > "$APPDIR/csharp-studio.desktop" <<'DESKTOP'
[Desktop Entry]
Type=Application
Name=CSharp Studio
Comment=Lightweight C# IDE
Exec=AppRun
Icon=csharp-studio
Terminal=false
Categories=Development;IDE;
StartupWMClass=CSharpStudio
DESKTOP

cat > "$APPDIR/AppRun" <<'APPRUN'
#!/bin/sh
HERE="$(dirname "$(readlink -f "$0")")"
exec "$HERE/usr/lib/csharp-studio/CSharpStudio" "$@"
APPRUN
chmod +x "$APPDIR/AppRun"

TOOL="$STAGE/appimagetool"
curl -fsSL -o "$TOOL" \
  https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage
chmod +x "$TOOL"
APPIMAGE_EXTRACT_AND_RUN=1 ARCH=x86_64 "$TOOL" "$APPDIR" "$OUT/CSharpStudio-$VERSION-x86_64.AppImage"

# ------------------------------------------------------------------ deb + rpm
PKG="$STAGE/pkgroot"
mkdir -p "$PKG/opt/csharp-studio" "$PKG/usr/bin" "$PKG/usr/share/applications" \
         "$PKG/usr/share/icons/hicolor/256x256/apps" "$PKG/usr/share/icons/hicolor/scalable/apps"
cp -r "$STAGE/app/." "$PKG/opt/csharp-studio/"
ln -s /opt/csharp-studio/CSharpStudio "$PKG/usr/bin/csharp-studio"
cp "$ICON" "$PKG/usr/share/icons/hicolor/256x256/apps/csharp-studio.png"
cp "$ICON_SVG" "$PKG/usr/share/icons/hicolor/scalable/apps/csharp-studio.svg"

cat > "$PKG/usr/share/applications/csharp-studio.desktop" <<'DESKTOP'
[Desktop Entry]
Type=Application
Name=CSharp Studio
Comment=Lightweight C# IDE
Exec=csharp-studio
Icon=csharp-studio
Terminal=false
Categories=Development;IDE;
StartupWMClass=CSharpStudio
DESKTOP

BASE=(-s dir -n csharp-studio --description "Lightweight C# IDE" \
      --url "https://github.com/abduli-mp/csharp-studio" --license MIT --maintainer "Abduli-mp")

fpm "${BASE[@]}" -t deb -v "$VERSION" --architecture amd64 \
  -p "$OUT/csharp-studio_${VERSION}_amd64.deb" \
  --depends libx11-6 --depends libice6 --depends libsm6 --depends libfontconfig1 \
  --depends libxi6 --depends libxcursor1 --depends libxrandr2 --depends libgl1 \
  --depends ca-certificates \
  --depends "libicu76 | libicu74 | libicu72 | libicu70 | libicu67" \
  -C "$PKG" opt usr

RPM_VERSION="${VERSION//-/~}"
fpm "${BASE[@]}" -t rpm -v "$RPM_VERSION" --architecture x86_64 \
  -p "$OUT/csharp-studio-${VERSION}.x86_64.rpm" \
  --depends 'libX11.so.6()(64bit)' --depends 'libICE.so.6()(64bit)' --depends 'libSM.so.6()(64bit)' \
  --depends 'libfontconfig.so.1()(64bit)' --depends 'libXi.so.6()(64bit)' \
  --depends 'libXcursor.so.1()(64bit)' --depends 'libXrandr.so.2()(64bit)' \
  --depends /usr/bin/script \
  --rpm-tag 'Recommends: libicu' \
  -C "$PKG" opt usr

echo "Built:"; ls -1 "$OUT"/*.AppImage "$OUT"/*.deb "$OUT"/*.rpm