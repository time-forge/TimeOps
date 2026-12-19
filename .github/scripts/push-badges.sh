#!/usr/bin/env bash
# Publishes the README's coverage badges: badge_linecoverage.svg and badge_branchcoverage.svg of <dir> become the one
# commit of the branch `badges`, replaced each time (the branch never grows and is never merged anywhere).
# Used by release.yml and badges.yml. Needs GH_TOKEN (contents: write), GITHUB_REPOSITORY and GITHUB_SHA.
# Usage: push-badges.sh <dir with the two badges>
set -euo pipefail

source_dir="$(cd "$1" && pwd)"
work="$(mktemp -d)"
cp "$source_dir/badge_linecoverage.svg" "$source_dir/badge_branchcoverage.svg" "$work/"
cd "$work"
git init -q -b badges
git add badge_linecoverage.svg badge_branchcoverage.svg
git -c user.name="github-actions[bot]" -c user.email="41898282+github-actions[bot]@users.noreply.github.com" \
  commit -q -m "Coverage badges for $GITHUB_SHA"
# The token goes in a header, as actions/checkout does, never in the URL.
auth="$(printf 'x-access-token:%s' "$GH_TOKEN" | base64 -w0)"
git -c http.extraheader="AUTHORIZATION: basic $auth" push --force -q "https://github.com/$GITHUB_REPOSITORY.git" badges
echo "Badges published for $GITHUB_SHA"
