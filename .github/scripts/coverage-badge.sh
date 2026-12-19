#!/usr/bin/env bash
# Draws a coverage badge (shields.io flat style) from ReportGenerator's JsonSummary, for the README (ci.yml).
# The percent is a whole number rounded half up from the exact counts: 95.5 -> 96, 95.45 -> 95, 94.5 -> 95.
# Usage: coverage-badge.sh <Summary.json> line|branch <out.svg>
set -euo pipefail

summary="$1" kind="$2" out="$3"
case "$kind" in
  line)   covered_key=coveredlines    total_key=coverablelines label="line coverage" ;;
  branch) covered_key=coveredbranches total_key=totalbranches  label="branch coverage" ;;
  *) echo "coverage-badge.sh: the kind is line or branch, not '$kind'" >&2; exit 2 ;;
esac
covered="$(jq -er ".summary.$covered_key" "$summary")"
total="$(jq -er ".summary.$total_key" "$summary")"

if (( total == 0 )); then
  value="n/a" color="#9f9f9f"
else
  # Half up in integers: floor(100 * covered / total + 1/2) = (200 * covered + total) / (2 * total).
  percent=$(( (200 * covered + total) / (2 * total) ))
  value="$percent%"
  if   (( percent >= 90 )); then color="#4c1"      # brightgreen
  elif (( percent >= 80 )); then color="#97ca00"   # green
  elif (( percent >= 70 )); then color="#a4a61d"   # yellowgreen
  elif (( percent >= 60 )); then color="#dfb317"   # yellow
  elif (( percent >= 50 )); then color="#fe7d37"   # orange
  else                           color="#e05d44"   # red
  fi
fi

# Width of a text in 11 px Verdana, in tenths of a pixel, character by character (as shields.io measures it); a
# fixed width per character squeezed "96%", whose "%" is almost twice as wide as a digit.
text_width() {
  local text="$1" total=0 i
  for (( i = 0; i < ${#text}; i++ )); do
    case "${text:i:1}" in
      [0-9]) total=$(( total + 70 )) ;;  %) total=$(( total + 119 )) ;;  .) total=$(( total + 35 )) ;;
      ' ') total=$(( total + 39 )) ;;    /) total=$(( total + 49 )) ;;
      a|e|o) total=$(( total + 67 )) ;;  b|d|g|p|q) total=$(( total + 69 )) ;;  h|n|u) total=$(( total + 70 )) ;;
      c|z) total=$(( total + 58 )) ;;    f) total=$(( total + 39 )) ;;  i|l) total=$(( total + 30 )) ;;
      j) total=$(( total + 38 )) ;;      k|v|x|y) total=$(( total + 65 )) ;;  m) total=$(( total + 107 )) ;;
      r) total=$(( total + 47 )) ;;      s) total=$(( total + 57 )) ;;  t) total=$(( total + 43 )) ;;
      w) total=$(( total + 90 )) ;;      *) total=$(( total + 70 )) ;;
    esac
  done
  echo "$total"
}
label_text=$(text_width "$label")
value_text=$(text_width "$value")
# 5 px of padding on each side; textLength (tenths, like the scale(.1) text) keeps the measured width.
label_width=$(( (label_text + 9) / 10 + 10 ))
value_width=$(( (value_text + 9) / 10 + 10 ))
width=$(( label_width + value_width ))
cat > "$out" <<SVG
<svg xmlns="http://www.w3.org/2000/svg" width="$width" height="20" role="img" aria-label="$label: $value"><title>$label: $value</title><linearGradient id="s" x2="0" y2="100%"><stop offset="0" stop-color="#bbb" stop-opacity=".1"/><stop offset="1" stop-opacity=".1"/></linearGradient><clipPath id="r"><rect width="$width" height="20" rx="3" fill="#fff"/></clipPath><g clip-path="url(#r)"><rect width="$label_width" height="20" fill="#555"/><rect x="$label_width" width="$value_width" height="20" fill="$color"/><rect width="$width" height="20" fill="url(#s)"/></g><g fill="#fff" text-anchor="middle" font-family="Verdana,Geneva,DejaVu Sans,sans-serif" font-size="110"><text x="$(( label_width * 5 ))" y="150" fill="#010101" fill-opacity=".3" transform="scale(.1)" textLength="$label_text">$label</text><text x="$(( label_width * 5 ))" y="140" transform="scale(.1)" textLength="$label_text">$label</text><text x="$(( label_width * 10 + value_width * 5 ))" y="150" fill="#010101" fill-opacity=".3" transform="scale(.1)" textLength="$value_text">$value</text><text x="$(( label_width * 10 + value_width * 5 ))" y="140" transform="scale(.1)" textLength="$value_text">$value</text></g></svg>
SVG
echo "$label: $value ($covered of $total)"
