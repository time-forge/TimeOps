import type { CatalogKind } from "@/@types/models"
import type { Tone } from "@/components/shared/status"

/** What the UI offers per kind; mirrors the Api's catalog (`ResourceKinds`), which enforces it. */
export const KIND_INFO: Record<
  CatalogKind,
  {
    /** Kubernetes kind, e.g. "Deployment". */
    kind: string
    namespaced: boolean
    edit: boolean
    delete: boolean
    restart: boolean
    scale: boolean
    logs: boolean
  }
> = {
  nodes: {
    kind: "Node",
    namespaced: false,
    edit: false,
    delete: false,
    restart: false,
    scale: false,
    logs: false,
  },
  namespaces: {
    kind: "Namespace",
    namespaced: false,
    edit: false,
    delete: false,
    restart: false,
    scale: false,
    logs: false,
  },
  events: {
    kind: "Event",
    namespaced: true,
    edit: false,
    delete: false,
    restart: false,
    scale: false,
    logs: false,
  },
  deployments: {
    kind: "Deployment",
    namespaced: true,
    edit: true,
    delete: true,
    restart: true,
    scale: true,
    logs: false,
  },
  pods: {
    kind: "Pod",
    namespaced: true,
    edit: true,
    delete: true,
    restart: false,
    scale: false,
    logs: true,
  },
  statefulsets: {
    kind: "StatefulSet",
    namespaced: true,
    edit: true,
    delete: true,
    restart: true,
    scale: true,
    logs: false,
  },
  daemonsets: {
    kind: "DaemonSet",
    namespaced: true,
    edit: true,
    delete: true,
    restart: true,
    scale: false,
    logs: false,
  },
  jobs: {
    kind: "Job",
    namespaced: true,
    edit: true,
    delete: true,
    restart: false,
    scale: false,
    logs: false,
  },
  services: {
    kind: "Service",
    namespaced: true,
    edit: true,
    delete: true,
    restart: false,
    scale: false,
    logs: false,
  },
  ingresses: {
    kind: "Ingress",
    namespaced: true,
    edit: true,
    delete: true,
    restart: false,
    scale: false,
    logs: false,
  },
  configmaps: {
    kind: "ConfigMap",
    namespaced: true,
    edit: true,
    delete: true,
    restart: false,
    scale: false,
    logs: false,
  },
  secrets: {
    kind: "Secret",
    namespaced: true,
    edit: true,
    delete: true,
    restart: false,
    scale: false,
    logs: false,
  },
  pvcs: {
    kind: "PersistentVolumeClaim",
    namespaced: true,
    edit: true,
    delete: true,
    restart: false,
    scale: false,
    logs: false,
  },
  // Read only, no list page: opened from an application's tree (its Deployment is what users change).
  replicasets: {
    kind: "ReplicaSet",
    namespaced: true,
    edit: false,
    delete: false,
    restart: false,
    scale: false,
    logs: false,
  },
}

/** Kubernetes-style age: "45s", "12m", "3h", "5d". */
export function formatAge(iso: string | null | undefined, now = Date.now()): string {
  if (!iso) return "—"
  const seconds = Math.max(0, Math.floor((now - new Date(iso).getTime()) / 1000))
  if (seconds < 60) return `${seconds}s`
  if (seconds < 3_600) return `${Math.floor(seconds / 60)}m`
  if (seconds < 86_400) return `${Math.floor(seconds / 3_600)}h`
  return `${Math.floor(seconds / 86_400)}d`
}

/** Millicores as Kubernetes writes them: 250 → "250m", 1500 → "1.5". */
export function formatCpu(millicores: number | null | undefined): string {
  if (millicores === null || millicores === undefined) return "—"
  return millicores < 1000 ? `${millicores}m` : `${Number((millicores / 1000).toFixed(2))}`
}

/** Bytes in binary units as Kubernetes writes them: "128Mi", "1.5Gi". */
export function formatMemory(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined) return "—"
  const units = ["", "Ki", "Mi", "Gi", "Ti"]
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit++
  }
  return `${Number(value.toFixed(value >= 100 || unit === 0 ? 0 : 1))}${units[unit]}`
}

const POD_OK = new Set(["Running", "Succeeded", "Completed"])
const POD_PENDING = new Set(["Pending", "ContainerCreating", "PodInitializing", "Terminating"])

/** Colour of a pod's STATUS (Running green, Pending amber, failures red). */
export function podTone(status: string): Tone {
  if (POD_OK.has(status)) return "success"
  if (POD_PENDING.has(status) || status.startsWith("Init:")) return "warning"
  return "danger"
}

/** Ready count like "2/3", green when all are ready. */
export const readyTone = (ready: number, total: number): Tone =>
  total > 0 && ready >= total ? "success" : ready === 0 && total > 0 ? "danger" : "warning"

/** Removes ANSI colour / cursor sequences from log text (shown as plain text). */
// eslint-disable-next-line no-control-regex
export const stripAnsi = (text: string) => text.replace(/\u001b\[[0-9;?]*[ -/]*[@-~]/g, "")
