import type { AppHealthRecord, AppHealthState } from "@/@types/models"
import { ToneBadge, type Tone } from "@/components/shared/status"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { formatAgo } from "@/lib/format"

const TONES: Record<AppHealthState, Tone> = {
  healthy: "success",
  progressing: "info",
  suspended: "muted",
  degraded: "danger",
  missing: "warning",
  not_deployed: "muted",
  stopped: "muted",
  unknown: "warning",
}

const LABELS: Record<AppHealthState, string> = {
  healthy: "healthy",
  progressing: "progressing",
  suspended: "suspended",
  degraded: "degraded",
  missing: "missing",
  not_deployed: "not deployed",
  stopped: "stopped",
  unknown: "unknown",
}

/** How old an application's last health check is ("checked 3m ago"); nothing before the first check. */
export function HealthCheckedAt({ health }: { health: AppHealthRecord | undefined }) {
  if (!health) return null
  return (
    <span className="text-xs text-muted-foreground">checked {formatAgo(health.checkedAt)}</span>
  )
}

/**
 * The stored health of an application, any kind (background checks and page checks): a state badge, the message and failing
 * objects as tooltip, and how old the check is. `undefined` = never checked yet.
 */
export function AppHealthBadge({ health }: { health: AppHealthRecord | undefined }) {
  if (!health) return <span className="text-xs text-muted-foreground">not checked yet</span>
  const objects = health.metadata?.objects ?? []
  return (
    <span className="flex items-center gap-2 whitespace-nowrap">
      <Tooltip>
        <TooltipTrigger render={<span className="cursor-default" />}>
          <ToneBadge tone={TONES[health.state]}>{LABELS[health.state]}</ToneBadge>
        </TooltipTrigger>
        <TooltipContent className="max-w-sm text-xs">
          <div className="font-semibold">{health.reason.replaceAll("_", " ")}</div>
          {health.message && <div className="whitespace-normal">{health.message}</div>}
          {objects.length > 0 && (
            <ul className="mt-1 list-disc pl-4 font-mono">
              {objects.map((o) => (
                <li key={o} className="whitespace-normal">
                  {o}
                </li>
              ))}
            </ul>
          )}
          {health.consecutiveFailures > 1 && (
            <div className="mt-1">{health.consecutiveFailures} checks in a row</div>
          )}
        </TooltipContent>
      </Tooltip>
      <span className="text-xs text-muted-foreground">{formatAgo(health.checkedAt)}</span>
    </span>
  )
}
