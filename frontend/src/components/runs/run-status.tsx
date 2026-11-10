import {
  CheckCircle2,
  CircleDashed,
  CircleDot,
  CircleHelp,
  CircleX,
  Loader2,
  MinusCircle,
  RefreshCcwDot,
} from "lucide-react"

import { cn } from "@/lib/utils"

/** Step status icon: running, ok, changed, failed, skipped (in a plan: would change, would run). */
export function StepStatusIcon({
  status,
  plan = false,
  className,
}: {
  status: string
  plan?: boolean
  className?: string
}) {
  const c = cn("size-4 shrink-0", className)
  switch (status) {
    case "running":
      return <Loader2 className={cn(c, "animate-spin text-primary")} />
    case "ok":
      return <CheckCircle2 className={cn(c, "text-success")} />
    case "changed":
      return plan ? (
        <CircleDot className={cn(c, "text-warning")} />
      ) : (
        // Own shape, not ok's check: color alone reads as "succeeded with a warning".
        <RefreshCcwDot className={cn(c, "text-warning")} />
      )
    case "failed":
      return <CircleX className={cn(c, "text-destructive")} />
    case "skipped":
      return plan ? (
        <CircleHelp className={cn(c, "text-info")} />
      ) : (
        <MinusCircle className={cn(c, "text-muted-foreground")} />
      )
    default:
      return <CircleDashed className={cn(c, "text-muted-foreground")} />
  }
}
