import type { DockerPort } from "@/@types/models"

/**
 * The state of a Docker app as the list and the app page show it (Dockyard mockup), derived from what the Api stores:
 * not deployed = draft; deployed with every container running = running; some = degraded; none = stopped.
 */
export type DockerAppState = "running" | "degraded" | "stopped" | "draft"

export function dockerAppState(app: {
  deployed: boolean
  containerCount: number
  runningCount: number
}): DockerAppState {
  if (!app.deployed) return "draft"
  if (app.containerCount === 0 || app.runningCount === 0) return "stopped"
  return app.runningCount === app.containerCount ? "running" : "degraded"
}

/**
 * Ports as `host:port→container/proto`, exposed-only ones as `container/proto`. Compose lists a port published on IPv4
 * and IPv6 twice; it is shown once.
 */
export function formatPorts(ports: DockerPort[]): string[] {
  const seen = new Set<string>()
  const out: string[] = []
  for (const p of ports) {
    const proto = p.protocol === "tcp" ? "" : `/${p.protocol}`
    const anyAddress = p.hostIp === "" || p.hostIp === "0.0.0.0" || p.hostIp === "::"
    const text =
      p.hostPort === null
        ? `${p.containerPort}${proto}`
        : `${anyAddress ? "" : `${p.hostIp}:`}${p.hostPort}→${p.containerPort}${proto}`
    if (!seen.has(text)) {
      seen.add(text)
      out.push(text)
    }
  }
  return out
}
