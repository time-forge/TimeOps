import type { HealthStatus, RunStatus } from "@/@types/models"
import { Badge } from "@/components/ui/badge"
import { cn } from "@/lib/utils"

const healthDot: Record<HealthStatus, string> = {
  healthy: "bg-success",
  warning: "bg-warning",
  error: "bg-destructive",
  unknown: "bg-muted-foreground",
}

export function StatusDot({ status, className }: { status: HealthStatus; className?: string }) {
  return (
    <span
      aria-label={status}
      className={cn("inline-block size-2 shrink-0 rounded-full", healthDot[status], className)}
    />
  )
}

const tone = {
  success: "border-success/30 bg-success/10 text-success",
  warning: "border-warning/30 bg-warning/10 text-warning",
  danger: "border-destructive/30 bg-destructive/10 text-destructive",
  info: "border-primary/30 bg-primary/10 text-primary",
  muted: "border-border bg-muted/40 text-muted-foreground",
} as const

export type Tone = keyof typeof tone

export function ToneBadge({
  tone: t,
  children,
  className,
}: {
  tone: Tone
  children: React.ReactNode
  className?: string
}) {
  return (
    <Badge variant="outline" className={cn("font-mono text-[11px]", tone[t], className)}>
      {children}
    </Badge>
  )
}

const runTone: Record<RunStatus, Tone> = {
  queued: "muted",
  running: "info",
  succeeded: "success",
  failed: "danger",
  cancelled: "muted",
  interrupted: "warning",
}

export function RunStatusBadge({ status }: { status: RunStatus }) {
  return <ToneBadge tone={runTone[status]}>{status}</ToneBadge>
}

export function HealthBadge({ status }: { status: HealthStatus }) {
  const t: Tone =
    status === "healthy"
      ? "success"
      : status === "warning"
        ? "warning"
        : status === "error"
          ? "danger"
          : "muted"
  return <ToneBadge tone={t}>{status}</ToneBadge>
}
