import { cn } from "@/lib/utils"

/** Usage above this percent is shown in the warning colour. */
export const USAGE_WARNING_PERCENT = 80

/** Value above a thin bar (list cells and metric cards). */
export function UsageBar({ value, className }: { value: number; className?: string }) {
  const clamped = Math.min(100, Math.max(0, value))
  return (
    <div className={cn("w-24", className)}>
      <div className="mb-0.5 text-[10px] text-foreground">{Math.round(value * 10) / 10}%</div>
      <UsageTrack value={clamped} />
    </div>
  )
}

export function UsageTrack({ value, className }: { value: number; className?: string }) {
  return (
    <div className={cn("h-1 w-full overflow-hidden rounded-full bg-muted", className)}>
      <div
        className={cn(
          "h-full rounded-full",
          value > USAGE_WARNING_PERCENT ? "bg-warning" : "bg-primary"
        )}
        style={{ width: `${Math.min(100, Math.max(0, value))}%` }}
      />
    </div>
  )
}
