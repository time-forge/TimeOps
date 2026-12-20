// The Docker application's resources as a graph (spec 2026-12-20-docker-app-resource-view-design): the application, its
// compose services, their containers, then the networks and named volumes those use and the domains routed to a service.
// Pure: built from what the page already has (stored containers, domains, live stats).
import type {
  AppHealth,
  DockerContainer,
  DockerContainerStats,
  DockerDomain,
} from "@/@types/models"
import { formatBytes } from "@/lib/format"
import type { GraphItem } from "@/lib/resource-graph"

export const APP_ID = "app"

const RUNNING = "running"
const VOLUME = "volume"
const ROOT_PATH = "/"

export type DockerNodeKind = "app" | "service" | "container" | "network" | "volume" | "domain"

export type Usage = { cpuPercent: number; memoryUsedBytes: number }

/** The tabs of a resource's panel. */
export type ResourceTab = "details" | "logs" | "shell"

/** The node whose panel is open, and on which tab. */
export type ResourceSelection = { id: string; tab: ResourceTab }

/** Width and height of a card (the layout reserves this much per node). */
export const DOCKER_NODE_SIZE = { width: 260, height: 68 }

export const KIND_TITLE: Record<DockerNodeKind, string> = {
  app: "Application",
  service: "Service",
  container: "Container",
  network: "Network",
  volume: "Volume",
  domain: "Domain",
}

/** "Container shop-web-1": the accessible name of a node's card and tree row. */
export const nodeLabel = (node: { kind: DockerNodeKind; name: string }) =>
  `${KIND_TITLE[node.kind]} ${node.name}`

export const cpuText = (cpuPercent: number) => `CPU ${cpuPercent.toFixed(1)}%`

export const memoryText = (used: number, limit: number | null = null) =>
  `RAM ${formatBytes(used)}${limit !== null ? ` / ${formatBytes(limit)}` : ""}`

export type DockerGraphNode = GraphItem & {
  kind: DockerNodeKind
  name: string
  /** Null where Docker reports none (networks, volumes). */
  health: AppHealth | null
  /** CPU and memory of the running containers under it; null when none runs or no stats were read. */
  usage: Usage | null
  /** Services: containers running / seen. */
  running?: { running: number; total: number }
  container?: DockerContainer
  stats?: DockerContainerStats
  domain?: DockerDomain
}

/** Worst first: the health a group shows is the worst of its members. */
const HEALTH_RANK: Record<AppHealth, number> = {
  degraded: 5,
  missing: 4,
  progressing: 3,
  unknown: 2,
  suspended: 1,
  healthy: 0,
}

export function worstHealth(values: AppHealth[]): AppHealth {
  return (
    values.reduce<AppHealth | null>(
      (worst, h) => (worst === null || HEALTH_RANK[h] > HEALTH_RANK[worst] ? h : worst),
      null
    ) ?? "unknown"
  )
}

/** A container's state (and health check) as the graph's health. */
export function containerHealth(c: DockerContainer): AppHealth {
  switch (c.state) {
    case RUNNING:
      if (c.health === "unhealthy") return "degraded"
      if (c.health === "starting") return "progressing"
      return "healthy"
    case "restarting":
    case "created":
    case "removing":
      return "progressing"
    case "paused":
      return "suspended"
    case "exited":
      // A one-shot container that finished well is not a failure.
      return c.exitCode === 0 ? "suspended" : "degraded"
    case "dead":
      return "degraded"
    default:
      return "unknown"
  }
}

function domainHealth(d: DockerDomain): AppHealth {
  if (d.routeStatus === "failed" || d.certStatus === "failed" || d.certRenewalOverdue)
    return "degraded"
  if (d.routeStatus === "pending" || d.routeStatus === "waiting_proxy") return "progressing"
  if (d.routeStatus === "inactive") return "suspended"
  return "healthy"
}

export const domainName = (d: DockerDomain) =>
  d.path && d.path !== ROOT_PATH ? `${d.hostname}${d.path}` : d.hostname

export const domainUrl = (d: DockerDomain) => `${d.https ? "https" : "http"}://${domainName(d)}`

/** The tabs a node's panel has; none for the application (the page itself is its details). */
export function resourceTabs(node: DockerGraphNode): ResourceTab[] {
  switch (node.kind) {
    case "app":
      return []
    case "service":
      return ["details", "logs"]
    case "container":
      return node.container?.state === RUNNING ? ["details", "logs", "shell"] : ["details", "logs"]
    default:
      return ["details"]
  }
}

/** The application's total. Limits are never summed: a container without one reports the host's memory. */
export function sumStats(stats: { cpuPercent: number; memoryUsedBytes: number }[]): Usage {
  return {
    cpuPercent: stats.reduce((sum, s) => sum + s.cpuPercent, 0),
    memoryUsedBytes: stats.reduce((sum, s) => sum + s.memoryUsedBytes, 0),
  }
}

const sumOrNull = (stats: DockerContainerStats[]) => (stats.length > 0 ? sumStats(stats) : null)
const byName = (a: string, b: string) => a.localeCompare(b)
const serviceId = (service: string) => `service:${service}`
const containerId = (name: string) => `container:${name}`

export function buildDockerGraph(
  appName: string,
  containers: DockerContainer[],
  domains: DockerDomain[],
  stats: DockerContainerStats[]
): DockerGraphNode[] {
  // Stats of a container that no longer runs may still be cached: only running ones count.
  const live = new Map(
    stats
      .filter((s) => containers.some((c) => c.name === s.container && c.state === RUNNING))
      .map((s) => [s.container, s])
  )
  const services = new Map<string, DockerContainer[]>()
  for (const c of containers) services.set(c.service, [...(services.get(c.service) ?? []), c])
  const serviceNames = [...services.keys()].sort(byName)

  const nodes: DockerGraphNode[] = []
  const networks = new Map<string, string[]>()
  const volumes = new Map<string, string[]>()
  const link = (map: Map<string, string[]>, key: string, parent: string) => {
    const parents = map.get(key) ?? []
    if (!parents.includes(parent)) map.set(key, [...parents, parent])
  }

  for (const service of serviceNames) {
    const list = [...services.get(service)!].sort((a, b) => byName(a.name, b.name))
    const serviceStats = list.flatMap((c) => (live.has(c.name) ? [live.get(c.name)!] : []))
    nodes.push({
      id: serviceId(service),
      parentIds: [APP_ID],
      kind: "service",
      name: service,
      health: worstHealth(list.map(containerHealth)),
      usage: sumOrNull(serviceStats),
      running: { running: list.filter((c) => c.state === RUNNING).length, total: list.length },
    })
    for (const c of list) {
      const own = live.get(c.name)
      nodes.push({
        id: containerId(c.name),
        parentIds: [serviceId(service)],
        kind: "container",
        name: c.name,
        health: containerHealth(c),
        usage: own ? sumStats([own]) : null,
        container: c,
        stats: own,
      })
      for (const n of c.networks ?? []) link(networks, n, containerId(c.name))
      for (const m of c.mounts ?? [])
        if (m.type === VOLUME && m.name) link(volumes, m.name, containerId(c.name))
    }
  }

  for (const d of domains)
    nodes.push({
      id: `domain:${d.id}`,
      parentIds: [services.has(d.service) ? serviceId(d.service) : APP_ID],
      kind: "domain",
      name: domainName(d),
      health: domainHealth(d),
      usage: null,
      domain: d,
    })
  for (const [name, parentIds] of [...networks].sort(([a], [b]) => byName(a, b)))
    nodes.push({
      id: `network:${name}`,
      parentIds,
      kind: "network",
      name,
      health: null,
      usage: null,
    })
  for (const [name, parentIds] of [...volumes].sort(([a], [b]) => byName(a, b)))
    nodes.push({ id: `volume:${name}`, parentIds, kind: "volume", name, health: null, usage: null })

  const app: DockerGraphNode = {
    id: APP_ID,
    parentIds: [],
    kind: "app",
    name: appName,
    health: containers.length > 0 ? worstHealth(containers.map(containerHealth)) : null,
    usage: sumOrNull([...live.values()]),
  }
  return [app, ...nodes]
}

/** Filter: the name, the kind, a container's image; case ignored; an empty search matches everything. */
export function matchesSearch(node: DockerGraphNode, search: string): boolean {
  const q = search.trim().toLowerCase()
  if (!q) return true
  return [node.name, node.kind, node.container?.image ?? ""].some((v) =>
    v.toLowerCase().includes(q)
  )
}
