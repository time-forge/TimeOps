import type { App, AppHealth, AppResourceNode, CatalogKind } from "@/@types/models"
import type { Tone } from "@/components/shared/status"
import { KIND_INFO } from "@/lib/cluster-resource"

/** Id of the application's own node (the graph's root). */
export const APP_NODE_ID = "app-root"

/** A node's stable id: its uid, or (missing objects, unknown kinds) its identity. */
export const nodeId = (node: AppResourceNode) =>
  node.uid ?? `missing:${node.apiVersion}/${node.kind}/${node.namespace ?? ""}/${node.name}`

/** Short kind label under a node's icon, like Argo CD (`deploy`, `svc`, `rs`). */
const KIND_LABELS: Record<string, string> = {
  Deployment: "deploy",
  StatefulSet: "sts",
  DaemonSet: "ds",
  ReplicaSet: "rs",
  Pod: "pod",
  Service: "svc",
  EndpointSlice: "endpointslice",
  Endpoints: "ep",
  Ingress: "ing",
  ConfigMap: "cm",
  Secret: "secret",
  Job: "job",
  CronJob: "cj",
  PersistentVolumeClaim: "pvc",
  ServiceAccount: "sa",
  Namespace: "ns",
  CustomResourceDefinition: "crd",
}

export const kindLabel = (kind: string) => KIND_LABELS[kind] ?? kind.toLowerCase()

/** Health → tone of badges and icons. */
export const HEALTH_TONE: Record<AppHealth, Tone> = {
  healthy: "success",
  suspended: "muted",
  progressing: "info",
  unknown: "muted",
  missing: "warning",
  degraded: "danger",
}

export const HEALTH_LABEL: Record<AppHealth, string> = {
  healthy: "Healthy",
  suspended: "Suspended",
  progressing: "Progressing",
  unknown: "Unknown",
  missing: "Missing",
  degraded: "Degraded",
}

/** The catalog slug of a node when the cluster pages can open it (YAML, detail). */
export function catalogKind(node: AppResourceNode): CatalogKind | null {
  const slug = node.resourceKind
  return slug && slug in KIND_INFO ? (slug as CatalogKind) : null
}

/** Child node ids by parent id; the application's own objects hang under {@link APP_NODE_ID}. */
export function childrenByParent(nodes: AppResourceNode[]): Map<string, string[]> {
  const ids = new Set(nodes.map(nodeId))
  const result = new Map<string, string[]>()
  const add = (parent: string, child: string) =>
    result.set(parent, [...(result.get(parent) ?? []), child])
  for (const node of nodes) {
    const parents = node.parentUids.filter((p) => ids.has(p))
    if (node.managed || parents.length === 0) add(APP_NODE_ID, nodeId(node))
    else for (const parent of parents) add(parent, nodeId(node))
  }
  return result
}

/** Ids hidden because an ancestor is collapsed. */
export function hiddenByCollapse(
  children: Map<string, string[]>,
  collapsed: Set<string>
): Set<string> {
  const hidden = new Set<string>()
  const hide = (id: string) => {
    for (const child of children.get(id) ?? []) {
      if (hidden.has(child)) continue
      hidden.add(child)
      hide(child)
    }
  }
  for (const id of collapsed) hide(id)
  return hidden
}

/** Kind order inside one level (workloads first, like Argo CD's tree). */
const KIND_ORDER = [
  "Deployment",
  "StatefulSet",
  "DaemonSet",
  "CronJob",
  "Job",
  "ReplicaSet",
  "Pod",
  "Service",
  "EndpointSlice",
  "Ingress",
  "ConfigMap",
  "Secret",
  "PersistentVolumeClaim",
]

export const compareNodes = (a: AppResourceNode, b: AppResourceNode) => {
  const ka = KIND_ORDER.indexOf(a.kind)
  const kb = KIND_ORDER.indexOf(b.kind)
  return (
    (ka < 0 ? KIND_ORDER.length : ka) - (kb < 0 ? KIND_ORDER.length : kb) ||
    a.name.localeCompare(b.name)
  )
}

/** True when the node's name or kind contains the search text (case-insensitive). */
export const matchesSearch = (node: AppResourceNode, search: string) => {
  const q = search.trim().toLowerCase()
  return !q || node.name.toLowerCase().includes(q) || node.kind.toLowerCase().includes(q)
}

/** Desired replicas of a workload from its `ready` text (`2/3` → 3), for the scale dialog (0 when unknown). */
export const desiredReplicas = (node: AppResourceNode) => {
  const desired = Number(node.ready?.split("/")[1])
  return Number.isFinite(desired) ? desired : 0
}

/** What the application deploys, in one line (`podinfo 6.9.2`, `YAML`). */
export const sourceLabel = (app: App) =>
  app.sourceType === "yaml"
    ? "YAML"
    : app.sourceType === "git" && app.git
      ? `${app.git.repositoryName ?? "deleted repository"}/${app.git.path ?? ""} @ ${app.git.revision}`
      : `${app.chart ?? app.repoUrl ?? "chart"} ${app.version ?? ""}`.trim()
