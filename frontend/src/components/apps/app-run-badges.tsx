import type { AppObjectAction, AppRunMode } from "@/@types/models"
import { ToneBadge, type Tone } from "@/components/shared/status"

const ACTION_TONES: Record<AppObjectAction, Tone> = {
  create: "success",
  update: "warning",
  unchanged: "muted",
  conflict: "danger",
  prune: "danger",
  kept: "info",
  delete: "danger",
}

export function ObjectActionBadge({ action }: { action: AppObjectAction }) {
  return <ToneBadge tone={ACTION_TONES[action]}>{action}</ToneBadge>
}

const MODE_TONES: Record<AppRunMode, Tone> = { plan: "info", apply: "muted", uninstall: "warning" }

export function RunModeBadge({ mode }: { mode: AppRunMode }) {
  return <ToneBadge tone={MODE_TONES[mode]}>{mode}</ToneBadge>
}
