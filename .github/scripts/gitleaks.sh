#!/usr/bin/env bash
# Scans the whole git history for secrets with Gitleaks; a finding fails the job. Needs a checkout with the full
# history (actions/checkout `fetch-depth: 0`). Findings are printed redacted, never with the secret.
# Known findings (test fixtures, an old development key) are listed by fingerprint in .gitleaksignore, each with why.
# Linux x64 runners only. To update: change the version, take the new checksum from the release's
# gitleaks_<version>_checksums.txt (line linux_x64).
set -euo pipefail

version="8.30.0"
sha256="79a3ab579b53f71efd634f3aaf7e04a0fa0cf206b7ed434638d1547a2470a66e"
archive="gitleaks_${version}_linux_x64.tar.gz"
dir="$(mktemp -d)"

curl -fsSL -o "$dir/$archive" "https://github.com/gitleaks/gitleaks/releases/download/v${version}/${archive}"
echo "$sha256  $dir/$archive" | sha256sum --check --strict
tar -xzf "$dir/$archive" -C "$dir" gitleaks

"$dir/gitleaks" git . --redact --no-banner --verbose --exit-code 1
