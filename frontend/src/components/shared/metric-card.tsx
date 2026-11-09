import { useId } from "react"

import { cn } from "@/lib/utils"

// Ported from the KubeLens reference (MetricCard): value + sparkline + percentage badge + capacity bar.
// Colors come from theme tokens instead of fixed hex values.
export type Accent = "blue" | "purple" | "emerald" | "amber"

const accents: Record<Accent, { text: string; badge: string; bar: string }> = {
  blue: {
    text: "text-chart-1",
    badge: "border-chart-1/20 bg-chart-1/10 text-chart-1",
    bar: "bg-chart-1",
  },
  purple: {
    text: "text-chart-2",
    badge: "border-chart-2/20 bg-chart-2/10 text-chart-2",
    bar: "bg-chart-2",
  },
  emerald: {
    text: "text-chart-3",
    badge: "border-chart-3/20 bg-chart-3/10 text-chart-3",
    bar: "bg-chart-3",
  },
  amber: {
    text: "text-chart-4",
    badge: "border-chart-4/20 bg-chart-4/10 text-chart-4",
    bar: "bg-chart-4",
  },
}

type MetricCardProps = {
  title: string
  currentValue: number | string
  totalValue: number | string
  unit: string
  percentage: number
  history: number[]
  accent?: Accent
  subText?: string
}

export function MetricCard({
  title,
  currentValue,
  totalValue,
  unit,
  percentage,
  history,
  accent = "blue",
  subText,
}: MetricCardProps) {
  const scheme = accents[accent]

  return (
    <div className="flex flex-col justify-between rounded-lg border bg-card p-3.5 shadow-sm">
      <div className="mb-2 flex items-center justify-between">
        <span className="text-xs font-semibold text-foreground/80">{title}</span>
        <span
          className={cn(
            "rounded border px-1.5 py-0.5 font-mono text-[11px] font-medium",
            scheme.badge
          )}
        >
          {percentage.toFixed(0)}%
        </span>
      </div>

      <div className="mb-3 flex items-baseline justify-between">
        <div>
          <div className="flex items-baseline gap-1">
            <span className="font-mono text-xl font-bold tracking-tight tabular-nums">
              {currentValue}
            </span>
            <span className="font-mono text-xs text-muted-foreground">
              / {totalValue} {unit}
            </span>
          </div>
          {subText && <p className="mt-0.5 text-[11px] text-muted-foreground">{subText}</p>}
        </div>

        <Sparkline values={history} className={cn("h-10 w-28 shrink-0", scheme.text)} />
      </div>

      <UsageBar value={percentage} className={scheme.bar} />
    </div>
  )
}

const WIDTH = 160
const HEIGHT = 48
const PADDING = 4

/** Line + gradient area + pulsing last point. Uses `currentColor`, so set the color with a text-* class. */
export function Sparkline({ values, className }: { values: number[]; className?: string }) {
  // useId() contains characters (":", "«") that break a url(#id) reference; keep only safe ones.
  const gradientId = `spark-${useId().replace(/[^a-zA-Z0-9_-]/g, "")}`
  if (values.length === 0) return <div className={className} />

  const min = Math.min(...values, 0)
  const max = Math.max(...values, 1)
  const range = max - min || 1
  const points = values.map((value, i) => {
    const x = PADDING + (i / Math.max(values.length - 1, 1)) * (WIDTH - 2 * PADDING)
    const y = HEIGHT - PADDING - ((value - min) / range) * (HEIGHT - 2 * PADDING)
    return [x, y] as const
  })
  const coords = points.map(([x, y]) => `${x.toFixed(1)},${y.toFixed(1)}`)
  const line = `M ${coords.join(" L ")}`
  const area = `M ${coords[0]} L ${coords.join(" L ")} L ${WIDTH - PADDING},${HEIGHT} L ${PADDING},${HEIGHT} Z`
  const [lastX, lastY] = points[points.length - 1]

  return (
    <div className={className}>
      <svg
        viewBox={`0 0 ${WIDTH} ${HEIGHT}`}
        className="h-full w-full overflow-visible"
        aria-hidden
      >
        <defs>
          <linearGradient id={gradientId} x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stopColor="currentColor" stopOpacity="0.4" />
            <stop offset="100%" stopColor="currentColor" stopOpacity="0" />
          </linearGradient>
        </defs>
        <path d={area} fill={`url(#${gradientId})`} />
        <path
          d={line}
          fill="none"
          stroke="currentColor"
          strokeWidth="1.8"
          strokeLinecap="round"
          strokeLinejoin="round"
        />
        <circle cx={lastX} cy={lastY} r="2.5" fill="currentColor" className="animate-pulse" />
      </svg>
    </div>
  )
}

export function UsageBar({ value, className }: { value: number; className?: string }) {
  const width = Math.min(100, Math.max(0, value))
  return (
    <div
      className="h-1.5 w-full overflow-hidden rounded-full bg-muted"
      role="meter"
      aria-valuenow={Math.round(width)}
      aria-valuemin={0}
      aria-valuemax={100}
    >
      <div
        className={cn("h-full rounded-full bg-primary transition-all duration-500", className)}
        style={{ width: `${width}%` }}
      />
    </div>
  )
}
