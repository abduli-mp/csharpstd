#!/bin/sh
# CSharp Studio - self-extracting installer for Linux. Run with --help for options.
set -eu

VERSION="@VERSION@"
PAYLOAD_ARCH="@ARCH@"
SDK_CHANNEL="10.0"

SYSTEM=0; PREFIX=""; NO_DEPS=0; NO_SDK=0; ASSUME_YES=0; UNINSTALL=0
NEED_INVARIANT=0; DOTNET_ROOT_USE=""

say()  { printf '\033[1;36m==>\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33mwarning:\033[0m %s\n' "$*" >&2; }
die()  { printf '\033[1;31merror:\033[0m %s\n' "$*" >&2; exit 1; }

usage() {
  cat <<'USAGE'
CSharp Studio installer

Options:
  --system        Install for all users (/opt/csharp-studio, needs root or sudo)
  --prefix DIR    Install into DIR instead of the default
  --no-deps       Do not install system libraries (X11, fontconfig, ICU ...)
  --no-sdk        Do not install the .NET SDK
  -y, --yes       Do not ask questions
  --uninstall     Remove an existing installation
  -h, --help      Show this help

Default: per-user install into ~/.local (root is only needed for system libraries).
USAGE
}

while [ $# -gt 0 ]; do
  case "$1" in
    --system) SYSTEM=1 ;;
    --prefix) shift; PREFIX="${1:?--prefix needs a directory}" ;;
    --no-deps) NO_DEPS=1 ;;
    --no-sdk) NO_SDK=1 ;;
    -y|--yes) ASSUME_YES=1 ;;
    --uninstall) UNINSTALL=1 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown option: $1" >&2; usage >&2; exit 2 ;;
  esac
  shift
done

confirm() {
  [ "$ASSUME_YES" = 1 ] && return 0
  [ -t 0 ] || return 0
  printf '%s [Y/n] ' "$1"
  read -r answer || return 0
  case "$answer" in n|N|no|NO) return 1 ;; *) return 0 ;; esac
}

as_root() {
  if [ "$(id -u)" -eq 0 ]; then "$@"
  elif command -v sudo >/dev/null 2>&1; then sudo "$@"
  else die "Root privileges are needed for: $* (install sudo or run as root)"
  fi
}
priv() { if [ "$SYSTEM" = 1 ]; then as_root "$@"; else "$@"; fi; }

fetch() {
  if command -v curl >/dev/null 2>&1; then curl -fsSL "$1" -o "$2"
  elif command -v wget >/dev/null 2>&1; then wget -qO "$2" "$1"
  else die "curl or wget is required to download files."
  fi
}

# ---------------------------------------------------------------- platform checks
[ "$(uname -s)" = Linux ] || die "This installer is for Linux only."
case "$(uname -m)" in
  x86_64|amd64) HOST_ARCH=x64 ;;
  aarch64|arm64) HOST_ARCH=arm64 ;;
  *) die "Unsupported CPU architecture: $(uname -m)" ;;
esac
[ "$HOST_ARCH" = "$PAYLOAD_ARCH" ] || die "This installer is for $PAYLOAD_ARCH, but this machine is $HOST_ARCH."

if [ "$SYSTEM" = 1 ]; then
  PREFIX="${PREFIX:-/opt/csharp-studio}"
  BIN_DIR=/usr/local/bin
  APPS_DIR=/usr/share/applications
  ICON_DIR=/usr/share/icons/hicolor/scalable/apps
else
  PREFIX="${PREFIX:-$HOME/.local/share/csharp-studio}"
  BIN_DIR="$HOME/.local/bin"
  APPS_DIR="$HOME/.local/share/applications"
  ICON_DIR="$HOME/.local/share/icons/hicolor/scalable/apps"
fi
APP_DIR="$PREFIX/app"

if [ "$UNINSTALL" = 1 ]; then
  [ -x "$PREFIX/uninstall.sh" ] || die "No installation found in $PREFIX"
  exec "$PREFIX/uninstall.sh"
fi

[ -f "$0" ] || die "Download the installer to a file first (do not pipe it into sh)."

FAMILY=unknown
ids="$( . /etc/os-release 2>/dev/null; printf ' %s %s ' "${ID:-}" "${ID_LIKE:-}" )" || ids=""
PRETTY="$( . /etc/os-release 2>/dev/null; printf '%s' "${PRETTY_NAME:-Linux}" )" || PRETTY=Linux
case "$ids" in
  *" debian "*|*" ubuntu "*) FAMILY=debian ;;
  *" fedora "*|*" rhel "*|*" centos "*) FAMILY=redhat ;;
  *" arch "*) FAMILY=arch ;;
  *" suse "*|*" opensuse "*) FAMILY=suse ;;
esac

say "CSharp Studio $VERSION ($PAYLOAD_ARCH) on $PRETTY [$FAMILY]"

# ---------------------------------------------------------------- unpack payload
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
MARKER_LINE="$(grep -a -n '^__PAYLOAD_BELOW__$' "$0" | head -n1 | cut -d: -f1)"
[ -n "$MARKER_LINE" ] || die "Installer is damaged (payload marker not found)."
say "Unpacking..."
tail -n +"$((MARKER_LINE + 1))" "$0" | tar -xz -C "$TMP"

# ---------------------------------------------------------------- system libraries
have_lib() { PATH="$PATH:/sbin:/usr/sbin" ldconfig -p 2>/dev/null | grep -q "$1"; }

missing_libs() {
  for lib in libX11.so.6 libICE.so.6 libSM.so.6 libfontconfig.so.1 libXi.so.6 libXcursor.so.1 libXrandr.so.2 libicuuc.so; do
    have_lib "$lib" || printf '%s ' "$lib"
  done
}

install_system_libs() {
  missing="$(missing_libs)"
  want_fetch=""
  if ! command -v curl >/dev/null 2>&1 && ! command -v wget >/dev/null 2>&1; then want_fetch=curl; fi
  if [ -z "$missing" ] && [ -z "$want_fetch" ]; then
    say "System libraries are already installed."
    return 0
  fi
  say "Missing: ${missing:-nothing} ${want_fetch:+(and curl)}"

  if [ "$FAMILY" = unknown ]; then
    warn "Unknown distribution. Please install manually: X11, ICE, SM, fontconfig, Xi, Xcursor, Xrandr, Mesa GL and ICU."
    return 0
  fi
  confirm "Install the required packages with your package manager (needs root)?" || { warn "Skipped system libraries."; return 0; }

  case "$FAMILY" in
    debian)
      as_root apt-get update
      as_root env DEBIAN_FRONTEND=noninteractive apt-get install -y ca-certificates $want_fetch \
        libx11-6 libice6 libsm6 libfontconfig1 libxi6 libxcursor1 libxrandr2 libgl1 libfreetype6 zlib1g
      icu="$(apt-cache search --names-only '^libicu[0-9]+$' 2>/dev/null | awk '{print $1}' | sort -V | tail -n1)"
      as_root env DEBIAN_FRONTEND=noninteractive apt-get install -y "${icu:-libicu-dev}" || warn "Could not install ICU."
      ;;
    redhat)
      pm=dnf; command -v dnf >/dev/null 2>&1 || pm=yum
      as_root "$pm" install -y ca-certificates $want_fetch \
        libX11 libICE libSM fontconfig libXi libXcursor libXrandr mesa-libGL freetype
      as_root "$pm" install -y libicu || warn "Could not install ICU."
      ;;
    arch)
      as_root pacman -S --needed --noconfirm ca-certificates $want_fetch \
        libx11 libice libsm fontconfig libxi libxcursor libxrandr mesa freetype2 icu \
        || warn "pacman failed. If your package database is stale, run: sudo pacman -Syu"
      ;;
    suse)
      as_root zypper --non-interactive install ca-certificates $want_fetch \
        libX11-6 libICE6 libSM6 fontconfig libXi6 libXcursor1 libXrandr2 Mesa-libGL1 libfreetype6
      as_root zypper --non-interactive install libicu || warn "Could not install ICU."
      ;;
  esac
}

if [ "$NO_DEPS" = 0 ]; then install_system_libs; else say "Skipping system libraries (--no-deps)."; fi
# The .NET SDK needs ICU unless it runs in invariant mode.
have_lib libicuuc.so || NEED_INVARIANT=1

# ---------------------------------------------------------------- install the app
say "Installing to $PREFIX"
priv mkdir -p "$PREFIX"
priv rm -rf "$APP_DIR"
priv cp -R "$TMP/app" "$APP_DIR"
priv chmod +x "$APP_DIR/CSharpStudio"

# ---------------------------------------------------------------- .NET SDK
find_sdk() {
  for candidate in "$(command -v dotnet 2>/dev/null || true)" "${DOTNET_ROOT:-/nonexistent}/dotnet" \
      "$HOME/.dotnet/dotnet" /usr/lib64/dotnet/dotnet /usr/lib/dotnet/dotnet /usr/share/dotnet/dotnet /opt/dotnet/dotnet; do
    [ -n "$candidate" ] && [ -x "$candidate" ] || continue
    if "$candidate" --list-sdks 2>/dev/null | grep -q '^10\.'; then
      real="$(readlink -f "$candidate" 2>/dev/null || echo "$candidate")"
      DOTNET_ROOT_USE="$(dirname "$real")"
      return 0
    fi
  done
  return 1
}

ensure_sdk() {
  if find_sdk; then say ".NET SDK 10 found in $DOTNET_ROOT_USE"; return 0; fi
  if [ -x "$TMP/dotnet/dotnet" ]; then
    say "Installing the bundled .NET SDK..."
    priv rm -rf "$PREFIX/dotnet"
    priv cp -R "$TMP/dotnet" "$PREFIX/dotnet"
    DOTNET_ROOT_USE="$PREFIX/dotnet"
    return 0
  fi
  confirm "Download the .NET SDK $SDK_CHANNEL from Microsoft into $PREFIX/dotnet?" || { warn "Skipped. CSharp Studio cannot build projects without the .NET SDK."; return 0; }
  command -v bash >/dev/null 2>&1 || die "bash is required to run Microsoft's dotnet-install script."
  say "Downloading the .NET SDK (this can take a few minutes)..."
  fetch "https://dot.net/v1/dotnet-install.sh" "$TMP/dotnet-install.sh"
  priv mkdir -p "$PREFIX/dotnet"
  priv bash "$TMP/dotnet-install.sh" --channel "$SDK_CHANNEL" --install-dir "$PREFIX/dotnet" --no-path
  DOTNET_ROOT_USE="$PREFIX/dotnet"
}

if [ "$NO_SDK" = 0 ]; then ensure_sdk; else say "Skipping the .NET SDK (--no-sdk)."; fi

# ---------------------------------------------------------------- launcher, menu entry, icon, uninstaller
{
  echo '#!/bin/sh'
  echo '# Generated by the CSharp Studio installer'
  if [ -n "$DOTNET_ROOT_USE" ]; then
    echo "export DOTNET_ROOT=\"$DOTNET_ROOT_USE\""
    echo 'export PATH="$DOTNET_ROOT:$PATH"'
  fi
  if [ "$NEED_INVARIANT" = 1 ]; then echo 'export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1'; fi
  echo 'export DOTNET_CLI_TELEMETRY_OPTOUT=1'
  echo 'export DOTNET_NOLOGO=1'
  echo "exec \"$APP_DIR/CSharpStudio\" \"\$@\""
} > "$TMP/launcher"

cat > "$TMP/csharp-studio.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=CSharp Studio
Comment=Lightweight C# IDE
Exec=$BIN_DIR/csharp-studio
Icon=csharp-studio
Terminal=false
Categories=Development;IDE;
StartupWMClass=CSharpStudio
DESKTOP

cat > "$TMP/uninstall.sh" <<'UNINSTALL_SCRIPT'
#!/bin/sh
set -eu
if [ "@SYSTEM@" = 1 ] && [ "$(id -u)" -ne 0 ]; then exec sudo "$0" "$@"; fi
rm -f "@BIN_DIR@/csharp-studio" "@APPS_DIR@/csharp-studio.desktop" "@ICON_DIR@/csharp-studio.svg"
rm -rf "@PREFIX@"
echo "CSharp Studio was removed."
echo "Your settings stay in ~/.config/CSharpStudio (delete that folder if you want them gone too)."
UNINSTALL_SCRIPT
sed -i "s|@SYSTEM@|$SYSTEM|g; s|@BIN_DIR@|$BIN_DIR|g; s|@APPS_DIR@|$APPS_DIR|g; s|@ICON_DIR@|$ICON_DIR|g; s|@PREFIX@|$PREFIX|g" "$TMP/uninstall.sh"

priv install -d "$BIN_DIR" "$APPS_DIR" "$ICON_DIR"
priv install -m 755 "$TMP/launcher" "$BIN_DIR/csharp-studio"
priv install -m 644 "$TMP/csharp-studio.desktop" "$APPS_DIR/csharp-studio.desktop"
priv install -m 644 "$TMP/csharp-studio.svg" "$ICON_DIR/csharp-studio.svg"
priv install -m 755 "$TMP/uninstall.sh" "$PREFIX/uninstall.sh"
if command -v update-desktop-database >/dev/null 2>&1; then priv update-desktop-database "$APPS_DIR" >/dev/null 2>&1 || true; fi

# Diagnostics: native libraries that still cannot be resolved.
for f in libSkiaSharp.so libHarfBuzzSharp.so; do
  if [ -f "$APP_DIR/$f" ] && command -v ldd >/dev/null 2>&1; then
    miss="$(ldd "$APP_DIR/$f" 2>/dev/null | grep 'not found' || true)"
    [ -z "$miss" ] || warn "$f has unresolved libraries: $miss"
  fi
done

say "Done. Start CSharp Studio from your application menu or run: csharp-studio"
case ":$PATH:" in *":$BIN_DIR:"*) ;; *) warn "$BIN_DIR is not in your PATH; use the menu entry or add it to PATH." ;; esac
echo "Uninstall: $PREFIX/uninstall.sh   (or run this installer with --uninstall)"
exit 0
__PAYLOAD_BELOW__