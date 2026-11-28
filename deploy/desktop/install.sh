#!/bin/sh
# Installs the TimeOps desktop app from GitHub Releases (docs/user-guide/desktop/install.md):
#   curl -fsSL https://github.com/time-forge/TimeOps/releases/latest/download/install.sh | sh
#   ... | sh -s -- --version v0.2.0
# macOS (Apple Silicon, Intel): TimeOps.app into /Applications (or ~/Applications).
# Linux x64: the AppImage as ~/.local/bin/timeops-desktop, plus a menu entry. Never uses sudo.
# Every download is checked against the release's SHA256SUMS; a mismatch installs nothing.
set -eu

base=${TIMEOPS_RELEASE_BASE:-https://github.com/time-forge/TimeOps/releases}
version=

while [ $# -gt 0 ]; do
  case "$1" in
    --version) version=${2:-}; [ -n "$version" ] || { echo "--version needs a value (vX.Y.Z)" >&2; exit 2; }; shift 2 ;;
    --version=*) version=${1#--version=}; shift ;;
    -h|--help) sed -n '2,8p' "$0" 2>/dev/null || true; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
done

if [ -n "$version" ]; then url="$base/download/$version"; else url="$base/latest/download"; fi

os=$(uname -s)
arch=$(uname -m)
case "$os-$arch" in
  Darwin-arm64) pattern='_aarch64\.dmg$' ;;
  Darwin-x86_64) pattern='_x64\.dmg$' ;;
  Linux-x86_64|Linux-amd64) pattern='_amd64\.AppImage$' ;;
  *) echo "TimeOps desktop is not supported on $os $arch yet (macOS arm64/x86_64, Linux x86_64)." >&2; exit 1 ;;
esac

sha256() { if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1; }

tmp=$(mktemp -d)
mounted=
cleanup() {
  if [ -n "$mounted" ]; then hdiutil detach -quiet "$mounted" || true; fi
  rm -rf "$tmp"
}
trap cleanup EXIT INT TERM

curl -fsSL -o "$tmp/SHA256SUMS" "$url/SHA256SUMS" || { echo "could not download $url/SHA256SUMS" >&2; exit 1; }
line=$(grep -E " [^ ]*$pattern" "$tmp/SHA256SUMS" | head -n 1 || true)
[ -n "$line" ] || { echo "no download for $os $arch in $url/SHA256SUMS" >&2; exit 1; }
expected=${line%% *}
file=${line##* }

echo "Downloading $file"
curl -fSL --progress-bar -o "$tmp/$file" "$url/$file"
[ "$(sha256 "$tmp/$file")" = "$expected" ] || { echo "checksum mismatch for $file: not installed" >&2; exit 1; }

case "$os" in
  Darwin)
    target=/Applications
    [ -w "$target" ] || { target="$HOME/Applications"; mkdir -p "$target"; }
    mounted="$tmp/mount"
    mkdir -p "$mounted"
    hdiutil attach -quiet -nobrowse -readonly -mountpoint "$mounted" "$tmp/$file"
    rm -rf "$target/TimeOps.app"
    # Copied by this script, not a browser: no quarantine flag, so Gatekeeper does not block the first open.
    ditto "$mounted/TimeOps.app" "$target/TimeOps.app"
    echo "Installed $target/TimeOps.app"
    ;;
  Linux)
    bin="$HOME/.local/bin"
    apps="$HOME/.local/share/applications"
    mkdir -p "$bin" "$apps"
    install -m 0755 "$tmp/$file" "$bin/timeops-desktop.new"
    mv -f "$bin/timeops-desktop.new" "$bin/timeops-desktop"
    cat > "$apps/timeops.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=TimeOps
Comment=Self-hosted build, deploy and provisioning
Exec=$bin/timeops-desktop
Icon=timeops-desktop
Categories=Development;
Terminal=false
DESKTOP
    echo "Installed $bin/timeops-desktop"
    case ":$PATH:" in *":$bin:"*) ;; *) echo "Note: $bin is not on PATH; start TimeOps from the app menu." ;; esac
    echo "AppImages need FUSE 2: sudo apt install libfuse2 (Ubuntu 24.04: libfuse2t64)."
    ;;
esac
