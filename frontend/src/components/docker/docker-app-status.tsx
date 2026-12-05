import {
  AlertTriangle,
  CheckCircle2,
  CircleDashed,
  OctagonAlert,
  PauseCircle,
  RefreshCw,
  type LucideIcon,
} from "lucide-react"

import type { DockerLastRun } from "@/@types/models"
import { ToneBadge } from "@/components/shared/status"
import { runModeLabel, type DockerAppState } from "@/lib/docker-app"
import { formatAgo } from "@/lib/format"
import { cn } from "@/lib/utils"

type Look = { icon: LucideIcon; label: string; text: string; iconClass: string }

const APP_LOOKS: Record<DockerAppState, Look> = {
  running: {
    icon: CheckCircle2,
    label: "Running",
    text: "text-success",
    iconClass: "text-success",
  },
  degraded: {
    icon: AlertTriangle,
    label: "Degraded",
    text: "text-warning",
    iconClass: "text-warning",
  },
  stopped: {
    icon: PauseCircle,
    label: "Stopped",
    text: "text-subtle-foreground",
    iconClass: "text-muted-foreground",
  },
  error: {
    icon: OctagonAlert,
    label: "Error",
    text: "text-destructive",
    iconClass: "text-destructive",
  },
  draft: {
    icon: CircleDashed,
    label: "Not deployed",
    text: "text-muted-foreground",
    iconClass: "text-muted-foreground",
  },
}

function StatusText({ look, label }: { look: Look; label?: string }) {
  const Icon = look.icon
  return (
    <span
      className={cn(
        "inline-flex items-center gap-1.5 text-xs font-medium whitespace-nowrap",
        look.text
      )}
    >
      <Icon className={cn("size-3.5 shrink-0", look.iconClass)} aria-hidden />
      {label ?? look.label}
    </span>
  )
}

export function AppStateText({ state }: { state: DockerAppState }) {
  return <StatusText look={APP_LOOKS[state]} />
}

/** A container's state and health as `docker compose ps` reports them. */
export function ContainerStateText({ state, health }: { state: string; health: string }) {
  const name = state ? state.charAt(0).toUpperCase() + state.slice(1) : "Unknown"
  if (state === "running" && health === "unhealthy")
    return (
      <StatusText
        look={{
          ...APP_LOOKS.degraded,
          icon: AlertTriangle,
          text: "text-destructive",
          iconClass: "text-destructive",
        }}
        label="Running · unhealthy"
      />
    )
  if (state === "running")
    return (
      <StatusText
        look={health === "starting" ? APP_LOOKS.degraded : APP_LOOKS.running}
        label={health ? `Running · ${health}` : "Running"}
      />
    )
  if (state === "restarting")
    return <StatusText look={{ ...APP_LOOKS.degraded, icon: RefreshCw }} label="Restarting" />
  if (state === "exited" || state === "dead")
    return (
      <StatusText
        look={{
          icon: OctagonAlert,
          label: name,
          text: "text-destructive",
          iconClass: "text-destructive",
        }}
      />
    )
  return <StatusText look={APP_LOOKS.stopped} label={name} />
}

/** The saved configuration is not what the host runs: apply to change it (`needsApply`). */
export function NeedsApplyBadge() {
  return <ToneBadge tone="warning">changes not applied</ToneBadge>
}

const RUN_TEXT: Partial<Record<DockerLastRun["status"], { suffix: string; className: string }>> = {
  queued: { suffix: " queued", className: "text-info" },
  running: { suffix: " running", className: "text-info" },
  failed: { suffix: " failed", className: "text-destructive" },
  interrupted: { suffix: " interrupted", className: "text-warning" },
  cancelled: { suffix: " cancelled", className: "text-muted-foreground" },
}

/** The last run as "Apply · 3h ago" (Dockyard "Last run"); a run that did not succeed says so. */
export function LastRunText({ run }: { run: DockerLastRun | null }) {
  if (!run) return <span className="text-muted-foreground">No runs yet</span>
  const extra = RUN_TEXT[run.status]
  return (
    <span className={extra?.className}>
      {runModeLabel(run.mode)}
      {extra?.suffix} <span className="text-muted-foreground">· {formatAgo(run.at)}</span>
    </span>
  )
}
