import type { ServerStatus } from "@/@types/models"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { cn } from "@/lib/utils"

const statusConfig: Record<
  ServerStatus,
  { label: string; dot: string; text: string; badge: string; pulse?: boolean }
> = {
  ready: {
    label: "Ready",
    dot: "bg-success",
    text: "text-success",
    badge: "border-success/20 bg-success/10",
  },
  warning: {
    label: "Warning",
    dot: "bg-warning",
    text: "text-warning",
    badge: "border-warning/20 bg-warning/10",
    pulse: true,
  },
  unreachable: {
    label: "Unreachable",
    dot: "bg-destructive",
    text: "text-destructive",
    badge: "border-destructive/20 bg-destructive/10",
  },
  unverified: {
    label: "Unverified",
    dot: "bg-muted-foreground",
    text: "text-muted-foreground",
    badge: "border-border bg-muted",
  },
}

/** Dot + label; hovering shows `statusReason` when the Api gives one. */
export function ServerStatusBadge({
  status,
  statusReason,
  className,
}: {
  status: ServerStatus
  statusReason?: string | null
  className?: string
}) {
  const cfg = statusConfig[status] ?? statusConfig.unverified
  const badge = (
    <span
      className={cn(
        "inline-flex items-center gap-1.5 rounded-full border px-2 py-0.5 text-[11px] font-medium",
        cfg.badge,
        className
      )}
    >
      <span
        className={cn("size-1.5 shrink-0 rounded-full", cfg.dot, cfg.pulse && "animate-pulse")}
      />
      <span className={cfg.text}>{cfg.label}</span>
    </span>
  )
  if (!statusReason) return badge

  return (
    <Tooltip>
      <TooltipTrigger render={badge} />
      <TooltipContent className="max-w-64">
        <p className="mb-0.5 font-semibold">{cfg.label} reason</p>
        <p className="leading-normal opacity-90">{statusReason}</p>
      </TooltipContent>
    </Tooltip>
  )
}
