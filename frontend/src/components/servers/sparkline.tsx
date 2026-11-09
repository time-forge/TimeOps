/** Percent values (0–100) over time as a line; no chart library. `colorClass` sets the stroke via `text-*`. */
export function Sparkline({
  values: samples,
  colorClass,
}: {
  values: number[]
  colorClass: string
}) {
  if (samples.length === 0) return null
  // One sample is a flat line, not an invisible point.
  const values = samples.length === 1 ? [samples[0], samples[0]] : samples
  const width = 240
  const height = 48
  const points = values.map((value, i) => {
    const x = (i / Math.max(values.length - 1, 1)) * width
    const y = height - (Math.min(100, Math.max(0, value)) / 100) * (height - 8) - 4
    return `${x.toFixed(1)},${y.toFixed(1)}`
  })

  return (
    <svg
      viewBox={`0 0 ${width} ${height}`}
      preserveAspectRatio="none"
      className={`h-12 w-full overflow-visible ${colorClass}`}
      aria-hidden
    >
      <path
        d={`M ${points.join(" L ")}`}
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        vectorEffect="non-scaling-stroke"
      />
    </svg>
  )
}
