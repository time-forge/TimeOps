import type { ClusterStatus, HealthStatus } from "@/@types/models"

/** Cluster status as a status-dot health. */
export const clusterHealth = (status: ClusterStatus): HealthStatus =>
  status === "ready" ? "healthy" : status === "unreachable" ? "error" : "unknown"
