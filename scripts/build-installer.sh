#!/usr/bin/env bash
# Builds a self-extracting Linux installer: artifacts/csharp-studio-<version>-linux-<arch>.run
# Usage: bash scripts/build-installer.sh [--version 0.1.0] [--arch x64|arm64] [--bundle-sdk] [--r2r]
#   --bundle-sdk  embed the .NET SDK so the installer works offline (adds ~150+ MB)
#   --r2r         ReadyToRun compile for faster startup (bigger download)
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
VERSION="0.1.0"; ARCH="x64"; BUNDLE_SDK=0; R2R=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    --version) VERSION="$2"; shift ;;
    --arch) ARCH="$2"; shift ;;
    --bundle-sdk) BUNDLE_SDK=1 ;;
    --r2r) R2R=1 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
  shift
done

RID="linux-$ARCH"
STAGE="$ROOT/artifacts/stage-$ARCH"
OUT="$ROOT/artifacts/csharp-studio-$VERSION-linux-$ARCH.run"

rm -rf "$STAGE"; mkdir -p "$STAGE/payload/app"

R2R_ARGS=()
[[ $R2R == 1 ]] && R2R_ARGS=(-p:PublishReadyToRun=true)

dotnet publish "$ROOT/src/CSharpStudio/CSharpStudio.csproj" \
  -c Release -r "$RID" --self-contained true \
  -p:DebugType=none -p:DebugSymbols=false "${R2R_ARGS[@]}" \
  -o "$STAGE/payload/app"

cp "$ROOT/packaging/csharp-studio.svg" "$STAGE/payload/"

if [[ $BUNDLE_SDK == 1 ]]; then
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$STAGE/dotnet-install.sh"
  bash "$STAGE/dotnet-install.sh" --channel 10.0 --architecture "$ARCH" \
    --install-dir "$STAGE/payload/dotnet" --no-path
fi

tar -C "$STAGE/payload" -czf "$STAGE/payload.tar.gz" .

sed -e "s/@VERSION@/$VERSION/" -e "s/@ARCH@/$ARCH/" "$ROOT/packaging/installer-header.sh" > "$OUT"
cat "$STAGE/payload.tar.gz" >> "$OUT"
chmod +x "$OUT"

( cd "$ROOT/artifacts" && sha256sum "$(basename "$OUT")" > "$(basename "$OUT").sha256" )
echo "Created $OUT ($(du -h "$OUT" | cut -f1))"