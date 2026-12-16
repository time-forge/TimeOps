// Colours people pick for their own labels (environments today): a theme tone, which follows light and dark, or a
// fixed #rrggbb. Mirrors TimeOps.Domains EnvironmentColors.
import type { CSSProperties } from "react"

import type { Tone } from "@/components/shared/status"

export const TONES: { value: Tone; label: string }[] = [
  { value: "muted", label: "Grey" },
  { value: "info", label: "Violet" },
  { value: "success", label: "Green" },
  { value: "warning", label: "Amber" },
  { value: "danger", label: "Red" },
]

/** Fixed colours offered next to the tones (any other comes from Custom). */
export const PRESET_HEX = [
  "#2563eb",
  "#0891b2",
  "#0d9488",
  "#65a30d",
  "#ca8a04",
  "#ea580c",
  "#db2777",
  "#9333ea",
  "#4f46e5",
  "#475569",
]

/** One of `PRESET_HEX` for an id, always the same one (FNV-1a hash): nothing to store, no random colour per render. */
export function hexOf(id: string) {
  let hash = 0x811c9dc5
  for (let i = 0; i < id.length; i++) hash = Math.imul(hash ^ id.charCodeAt(i), 0x01000193)
  return PRESET_HEX[(hash >>> 0) % PRESET_HEX.length]
}

export const DEFAULT_COLOR: Tone = "muted"
export const HEX = /^#[0-9a-f]{6}$/i

export const isTone = (color: string): color is Tone => TONES.some((t) => t.value === color)

export const toneLabel = (color: string) => TONES.find((t) => t.value === color)?.label

/** Dot / fill class of a tone (theme token). */
export const TONE_FILL: Record<Tone, string> = {
  muted: "bg-muted-foreground",
  info: "bg-info",
  success: "bg-success",
  warning: "bg-warning",
  danger: "bg-destructive",
}

/**
 * Colours of a badge or avatar for a #rrggbb (picked, or `hexOf`) that stay readable in both themes: a light tint for the background and border,
 * and the colour mixed with the theme's text colour for the label. The one place a user colour reaches the UI
 * (.claude/rules/frontend.md "Colours").
 */
export const hexBadgeStyle = (hex: string): CSSProperties => ({
  borderColor: `color-mix(in oklab, ${hex} 40%, transparent)`,
  backgroundColor: `color-mix(in oklab, ${hex} 14%, transparent)`,
  color: `color-mix(in oklab, ${hex} 72%, var(--foreground))`,
})
