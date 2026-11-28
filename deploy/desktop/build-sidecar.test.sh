#!/bin/sh
# Checks deploy/desktop/build-sidecar.sh for the host's target triple: run from the repository root.
#   sh deploy/desktop/build-sidecar.test.sh
set -eu

root=$(cd "$(dirname "$0")/../.." && pwd)
out="$root/desktop/src-tauri/binaries"
fail() { echo "FAIL: $*" >&2; exit 1; }

case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) triple=aarch64-apple-darwin ;;
  Darwin-x86_64) triple=x86_64-apple-darwin ;;
  Linux-x86_64) triple=x86_64-unknown-linux-gnu ;;
  *) fail "no supported triple for this host" ;;
esac

if sh "$root/deploy/desktop/build-sidecar.sh" not-a-triple >/dev/null 2>&1; then fail "unknown triple accepted"; fi

sh "$root/deploy/desktop/build-sidecar.sh" "$triple" 0.0.0-test

[ -x "$out/api/TimeOps.Api" ] || fail "api/TimeOps.Api missing or not executable"
cmp -s "$out/api/appsettings.json" "$root/backend/Src/TimeOps.Api/appsettings.Sample.json" || fail "appsettings.json is not the sample"
[ ! -e "$out/api/appsettings.Development.json" ] || fail "appsettings.Development.json shipped"
[ -z "$(find "$out/api" -name '*.pdb')" ] || fail "pdb files shipped"
expected=$(sed -n 's/^ARG HELM_VERSION=//p' "$root/deploy/docker/Dockerfile")
"$out/helm-$triple" version --short | grep -q "^$expected" || fail "helm-$triple is not $expected"
echo "OK: build-sidecar.sh ($triple)"
