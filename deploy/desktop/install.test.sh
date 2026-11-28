#!/bin/sh
# Tests deploy/desktop/install.sh against a local HTTP server laid out like GitHub Releases:
#   sh deploy/desktop/install.test.sh
# The Linux cases run on any host (uname is faked); the macOS install itself (hdiutil) is checked by hand.
set -eu

root=$(cd "$(dirname "$0")/../.." && pwd)
script="$root/deploy/desktop/install.sh"
work=$(mktemp -d)
mkdir -p "$work/www"
port=$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1])')
python3 -m http.server "$port" --bind 127.0.0.1 --directory "$work/www" >/dev/null 2>&1 &
server=$!
trap 'kill $server 2>/dev/null; rm -rf "$work"' EXIT
passed=0
fail() { echo "FAIL: $*" >&2; exit 1; }
ok() { passed=$((passed + 1)); echo "ok - $1"; }

sha256() { if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1; }

# A release: <dir>/TimeOps_<v>_amd64.AppImage with SHA256SUMS.
release() {
  dir="$work/www/$1"; version=$2; content=$3
  mkdir -p "$dir"
  printf '#!/bin/sh\necho %s\n' "$content" > "$dir/TimeOps_${version}_amd64.AppImage"
  printf 'fake dmg' > "$dir/TimeOps_${version}_aarch64.dmg"
  (cd "$dir" && for f in TimeOps_*; do echo "$(sha256 "$f")  $f"; done) > "$dir/SHA256SUMS"
}

# Fake uname: FAKE_OS / FAKE_ARCH.
mkdir -p "$work/bin"
cat > "$work/bin/uname" <<'UNAME'
#!/bin/sh
case "$1" in -s) echo "$FAKE_OS" ;; -m) echo "$FAKE_ARCH" ;; *) echo "$FAKE_OS" ;; esac
UNAME
chmod +x "$work/bin/uname"

run() { # run <os> <arch> <home> [args...]
  os=$1; arch=$2; home=$3; shift 3
  mkdir -p "$home"
  env PATH="$work/bin:$PATH" HOME="$home" FAKE_OS="$os" FAKE_ARCH="$arch" \
    TIMEOPS_RELEASE_BASE="http://127.0.0.1:$port" sh "$script" "$@"
}

release latest/download 0.2.1 latest
release download/v0.2.0 0.2.0 older
for _ in 1 2 3 4 5 6 7 8 9 10; do curl -fs "http://127.0.0.1:$port/latest/download/SHA256SUMS" >/dev/null && break; sleep 0.3; done

# unsupported_platform
for platform in "MINGW64_NT-10.0 x86_64" "Linux aarch64" "FreeBSD amd64"; do
  set -- $platform
  home="$work/home-unsupported-$1-$2"
  if out=$(run "$1" "$2" "$home" 2>&1); then fail "unsupported $platform accepted"; fi
  echo "$out" | grep -q "not supported" || fail "no clear message for $platform: $out"
  [ -z "$(find "$home" -type f)" ] || fail "files written for $platform"
done
ok unsupported_platform

# linux_install
home="$work/home-linux"
run Linux x86_64 "$home" >/dev/null
app="$home/.local/bin/timeops-desktop"
[ -x "$app" ] || fail "AppImage not installed at $app"
[ "$("$app")" = latest ] || fail "not the latest release"
grep -q "^Exec=$app" "$home/.local/share/applications/timeops.desktop" || fail "desktop entry missing or wrong"
ok linux_install

# version_flag
run Linux x86_64 "$home" --version v0.2.0 >/dev/null
[ "$("$app")" = older ] || fail "--version v0.2.0 not installed"
ok version_flag

# reinstall_upgrades
run Linux x86_64 "$home" >/dev/null
[ "$("$app")" = latest ] || fail "re-run did not upgrade"
ok reinstall_upgrades

# checksum_mismatch
release latest/download 0.2.1 latest
echo tampered >> "$work/www/latest/download/TimeOps_0.2.1_amd64.AppImage"
home="$work/home-tampered"
if out=$(run Linux x86_64 "$home" 2>&1); then fail "tampered download installed"; fi
echo "$out" | grep -qi "checksum" || fail "no checksum message: $out"
[ ! -e "$home/.local/bin/timeops-desktop" ] || fail "tampered AppImage left installed"
ok checksum_mismatch

echo "$passed passed"
