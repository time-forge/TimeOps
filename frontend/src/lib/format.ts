const units: [Intl.RelativeTimeFormatUnit, number][] = [
  ["day", 86_400],
  ["hour", 3_600],
  ["minute", 60],
]

/** "2m ago", "3h ago", "just now" for an ISO timestamp. */
export function formatAgo(iso: string, now = Date.now()): string {
  const seconds = Math.max(0, Math.round((now - new Date(iso).getTime()) / 1000))
  for (const [unit, size] of units) {
    if (seconds >= size) return `${Math.floor(seconds / size)}${unit[0]} ago`
  }
  return "just now"
}

/** Duration between two ISO timestamps, e.g. "4m 12s". */
export function formatDuration(fromIso: string, toIso: string | null, now = Date.now()): string {
  const seconds = Math.max(
    0,
    Math.round(((toIso ? new Date(toIso).getTime() : now) - new Date(fromIso).getTime()) / 1000)
  )
  const minutes = Math.floor(seconds / 60)
  return minutes > 0 ? `${minutes}m ${seconds % 60}s` : `${seconds}s`
}

export const percent = (used: number, total: number) =>
  total > 0 ? Math.round((used / total) * 100) : 0
