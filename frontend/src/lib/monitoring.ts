// Monitoring labels and colours (docs/api/monitoring.md).
import type { MonitoringHealth } from "@/@types/models"
import type { Tone } from "@/components/shared/status"

export const HEALTH_LABEL: Record<MonitoringHealth, string> = {
  healthy: "Healthy",
  progressing: "Progressing",
  degraded: "Degraded",
  not_deployed: "Not deployed",
  no_pods: "No pods",
  unknown: "Unknown",
}

export const HEALTH_TONE: Record<MonitoringHealth, Tone> = {
  healthy: "success",
  progressing: "info",
  degraded: "danger",
  not_deployed: "muted",
  no_pods: "muted",
  unknown: "warning",
}

/** Order of the applications table: problems first. */
export const HEALTH_ORDER: Record<MonitoringHealth, number> = {
  degraded: 0,
  unknown: 1,
  progressing: 2,
  healthy: 3,
  no_pods: 4,
  not_deployed: 5,
}

export const formatCores = (millicores: number) =>
  millicores >= 1000 ? `${(millicores / 1000).toFixed(1)} cores` : `${millicores}m`
