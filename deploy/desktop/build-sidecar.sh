#!/bin/sh
# Builds what the desktop app bundles for one target (docs/superpowers/specs/2026-11-27-desktop-app-design.md):
#   desktop/src-tauri/binaries/api/            TimeOps.Api, self-contained, UI embedded, sample settings only
#   desktop/src-tauri/binaries/helm-<triple>   helm, version and checksum from deploy/docker/Dockerfile
# Usage (from anywhere): sh deploy/desktop/build-sidecar.sh <target-triple> [version]
# Triples: aarch64-apple-darwin, x86_64-apple-darwin, x86_64-unknown-linux-gnu.
set -eu

triple=${1:-}
version=${2:-0.0.0-dev}
root=$(cd "$(dirname "$0")/../.." && pwd)
out="$root/desktop/src-tauri/binaries"
dockerfile="$root/deploy/docker/Dockerfile"

case "$triple" in
  aarch64-apple-darwin) rid=osx-arm64; helm_os=darwin-arm64; sum_arg=HELM_SHA256_DARWIN_ARM64 ;;
  x86_64-apple-darwin) rid=osx-x64; helm_os=darwin-amd64; sum_arg=HELM_SHA256_DARWIN_AMD64 ;;
  x86_64-unknown-linux-gnu) rid=linux-x64; helm_os=linux-amd64; sum_arg=HELM_SHA256_AMD64 ;;
  *) echo "usage: $0 <aarch64-apple-darwin|x86_64-apple-darwin|x86_64-unknown-linux-gnu> [version]" >&2; exit 2 ;;
esac

dotnet=dotnet
command -v "$dotnet" >/dev/null 2>&1 || dotnet="$HOME/.dotnet/dotnet"

arg() { sed -n "s/^ARG $1=//p" "$dockerfile"; }
helm_version=$(arg HELM_VERSION)
helm_sum=$(arg "$sum_arg")
[ -n "$helm_version" ] && [ -n "$helm_sum" ] || { echo "HELM_VERSION / $sum_arg missing in $dockerfile" >&2; exit 1; }

sha256() { if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1; }

# The UI, embedded into the Api by its build.
(cd "$root/frontend" && pnpm install --frozen-lockfile && pnpm build)

rm -rf "$out/api"
mkdir -p "$out"
"$dotnet" publish "$root/backend/Src/TimeOps.Api" -c Release -r "$rid" --self-contained true \
  -p:Version="$version" -o "$out/api"
# Same rules as the container image: no symbols, settings from the committed sample only.
find "$out/api" -name '*.pdb' -delete
rm -f "$out/api/appsettings.json" "$out/api/appsettings.Development.json" "$out/api/appsettings.Development.local.json"
mv "$out/api/appsettings.Sample.json" "$out/api/appsettings.json"

tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
file="helm-$helm_version-$helm_os.tar.gz"
curl -fsSL -o "$tmp/$file" "https://get.helm.sh/$file"
[ "$(sha256 "$tmp/$file")" = "$helm_sum" ] || { echo "checksum mismatch for $file" >&2; exit 1; }
tar -xzf "$tmp/$file" -C "$tmp"
install -m 0755 "$tmp/$helm_os/helm" "$out/helm-$triple"
echo "built $out/api and $out/helm-$triple ($version)"
