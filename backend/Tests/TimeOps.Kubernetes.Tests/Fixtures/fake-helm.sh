#!/bin/sh
# Fake helm for renderer tests: records its arguments and the values file's mode, then prints a fixed render.
# FAKE_HELM_LOG: where to record; FAKE_HELM_EXIT: exit code (stderr message when non-zero); FAKE_HELM_SLEEP: seconds;
# FAKE_HELM_STDERR_FILE: stderr text to print on failure instead of the fixed message; FAKE_HELM_FLOOD: print without end.
log="${FAKE_HELM_LOG:-/dev/null}"
printf '%s\n' "$@" > "$log"
prev=""
for a in "$@"; do
  if [ "$prev" = "-f" ]; then
    printf 'FILE %s\n' "$a" >> "$log"
    printf 'MODE %s\n' "$(stat -c %a "$a" 2>/dev/null || stat -f %Lp "$a")" >> "$log"
    printf 'VALUES %s\n' "$(cat "$a")" >> "$log"
  fi
  prev="$a"
done
if [ -n "$FAKE_HELM_SLEEP" ]; then sleep "$FAKE_HELM_SLEEP"; fi
code="${FAKE_HELM_EXIT:-0}"
if [ "$code" != 0 ]; then
  if [ -n "$FAKE_HELM_STDERR_FILE" ]; then cat "$FAKE_HELM_STDERR_FILE" >&2; else echo 'Error: chart "x" not found' >&2; fi
  exit "$code"
fi
if [ -n "$FAKE_HELM_FLOOD" ]; then exec yes "x: y"; fi
cat "$(dirname "$0")/rendered.yaml"
