import {
  CheckCircle2,
  CircleHelp,
  Clock,
  Ghost,
  Heart,
  PauseCircle,
  RotateCw,
  TriangleAlert,
  type LucideIcon,
} from "lucide-react"

import type { AppHealth } from "@/@types/models"
import { HEALTH_LABEL } from "@/lib/app-tree"
import { cn } from "@/lib/utils"

const HEALTH_ICON: Record<AppHealth, { icon: LucideIcon; className: string }> = {
  healthy: { icon: Heart, className: "fill-current text-success" },
  suspended: { icon: PauseCircle, className: "text-muted-foreground" },
  progressing: { icon: Clock, className: "animate-spin text-info [animation-duration:3s]" },
  unknown: { icon: CircleHelp, className: "text-muted-foreground" },
  missing: { icon: Ghost, className: "text-warning" },
  degraded: { icon: TriangleAlert, className: "text-destructive" },
}

/** Argo CD style health icon (heart, warning, spinner…); the label is the accessible name. */
export function HealthIcon({
  health,
  className,
  decorative = false,
}: {
  health: AppHealth
  className?: string
  /** Next to the label already: hidden from screen readers (no double announcement). */
  decorative?: boolean
}) {
  const { icon: Glyph, className: tone } = HEALTH_ICON[health]
  return (
    <Glyph
      aria-label={decorative ? undefined : HEALTH_LABEL[health]}
      aria-hidden={decorative || undefined}
      className={cn("size-3.5 shrink-0", tone, className)}
    />
  )
}

/** Health text in its colour, with the icon (status banner, sheets). */
export function HealthText({ health, className }: { health: AppHealth; className?: string }) {
  const tone = HEALTH_ICON[health].className.split(" ").find((c) => c.startsWith("text-"))
  return (
    <span className={cn("inline-flex items-center gap-1.5 font-bold", tone, className)}>
      <HealthIcon health={health} className="size-[1em]" decorative />
      {HEALTH_LABEL[health]}
    </span>
  )
}

/** Sync icon: green check when the cluster runs the current source, amber arrows when an apply is pending. */
export function SyncIcon({ synced, className }: { synced: boolean; className?: string }) {
  return synced ? (
    <CheckCircle2 aria-label="Synced" className={cn("size-3.5 shrink-0 text-success", className)} />
  ) : (
    <RotateCw
      aria-label="Out of sync"
      className={cn("size-3.5 shrink-0 animate-pulse text-warning", className)}
    />
  )
}
