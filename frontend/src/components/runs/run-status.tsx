import { CheckCircle2, CircleDashed, CircleX, Loader2, MinusCircle } from "lucide-react"

import { cn } from "@/lib/utils"

/** Step status icon: running, ok, changed, failed, skipped. */
export function StepStatusIcon({ status, className }: { status: string; className?: string }) {
  const c = cn("size-4 shrink-0", className)
  switch (status) {
    case "running":
      return <Loader2 className={cn(c, "animate-spin text-primary")} />
    case "ok":
      return <CheckCircle2 className={cn(c, "text-success")} />
    case "changed":
      return <CheckCircle2 className={cn(c, "text-warning")} />
    case "failed":
      return <CircleX className={cn(c, "text-destructive")} />
    case "skipped":
      return <MinusCircle className={cn(c, "text-muted-foreground")} />
    default:
      return <CircleDashed className={cn(c, "text-muted-foreground")} />
  }
}
