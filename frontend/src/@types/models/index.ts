// Hand-written models used while the Api does not exist yet (mock phase, see docs/ui.md).
// Replace each one with the type generated from OpenAPI (src/@types/api.gen.ts) when its endpoint ships.

export type HealthStatus = "healthy" | "warning" | "error" | "unknown"

export type Server = {
  id: string
  name: string
  host: string
  port: number
  user: string
  os: string
  arch: "amd64" | "arm64"
  status: HealthStatus
  clusterId: string | null
  lastSeenAt: string
}

export type ClusterSource = "provisioned" | "imported"

export type ClusterMetrics = {
  cpuUsedCores: number
  cpuRequestedCores: number
  cpuCapacityCores: number
  memoryUsedGiB: number
  memoryAllocatableGiB: number
  memoryCapacityGiB: number
  pods: number
  podCapacity: number
  storageUsedGiB: number
  storageCapacityGiB: number
  networkRxMBps: number
  networkTxMBps: number
  /** Recent samples, oldest first, for the sparklines. */
  history: { cpu: number[]; memory: number[]; pods: number[]; storage: number[] }
}

export type ControlPlaneHealth = { api: boolean; etcd: boolean; scheduler: boolean; dns: boolean }

export type Cluster = {
  id: string
  name: string
  distribution: "k3s" | "k8s"
  version: string
  source: ClusterSource
  endpoint: string
  location: string
  status: HealthStatus
  nodeCount: number
  counts: { deployments: number; services: number }
  controlPlane: ControlPlaneHealth
  metrics: ClusterMetrics
  createdAt: string
}

export type RunKind = "provision" | "build" | "deploy"
export type RunStatus = "queued" | "running" | "succeeded" | "failed" | "cancelled" | "interrupted"

export type Run = {
  id: string
  kind: RunKind
  target: string
  status: RunStatus
  startedAt: string
  finishedAt: string | null
  steps: { total: number; changed: number; failed: number }
}

export type NodeRole = "control-plane" | "worker"

export type KubeNode = {
  name: string
  roles: NodeRole[]
  internalIp: string
  status: "Ready" | "NotReady"
  kubeletVersion: string
  cpuUsedCores: number
  cpuCapacityCores: number
  memoryUsedGiB: number
  memoryCapacityGiB: number
  pods: number
  podCapacity: number
}

export type PodPhase = "Running" | "Pending" | "Succeeded" | "Failed" | "CrashLoopBackOff"

export type Pod = {
  name: string
  namespace: string
  phase: PodPhase
  ready: string
  restarts: number
  node: string
  createdAt: string
}

export type KubeEvent = {
  id: string
  type: "Normal" | "Warning"
  reason: string
  object: string
  namespace: string
  message: string
  count: number
  lastSeenAt: string
}
