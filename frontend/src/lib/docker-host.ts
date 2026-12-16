import type { DockerHost, DockerManagedBy, HealthStatus } from "@/@types/models"

/** Who owns it, in words (tables, dialogs). */
export function managedByLabel(owner: DockerManagedBy): string {
  switch (owner.kind) {
    case "app":
      return owner.appName ?? "a Docker app"
    case "proxy":
      return "the host's proxy"
    case "instance":
      return "TimeOps itself"
    case "docker":
      return "Docker itself (a built-in network)"
    case "project":
      return `compose project ${owner.project ?? ""}`.trim()
    default:
      return "nothing (made by hand or another tool)"
  }
}

/** TimeOps' own container or volume: never stopped, restarted or deleted from TimeOps (the Api refuses too). */
export const isProtected = (owner: DockerManagedBy) => owner.kind === "instance"

/** What stopping or deleting something owned by `owner` does, for the confirmation dialog; null = nothing to add. */
export function ownerConsequence(owner: DockerManagedBy, verb: "stop" | "delete"): string | null {
  switch (owner.kind) {
    case "app":
      return verb === "delete"
        ? `It belongs to the Docker app ${owner.appName}: the app shows Degraded until its next apply, which creates it again.`
        : `It belongs to the Docker app ${owner.appName}: the app shows Degraded until it is started again.`
    case "proxy":
      return "It is the host's proxy: every domain of this host stops answering until it runs again."
    case "project":
      return `It belongs to compose project ${owner.project}, which TimeOps does not manage.`
    default:
      return null
  }
}

/** A container state's badge tone: running green, stopped grey, anything else (restarting, paused, dead) amber. */
export const containerStateTone = (state: string) =>
  state === "running"
    ? ("success" as const)
    : state === "exited" || state === "created"
      ? ("muted" as const)
      : ("warning" as const)

/** The Api's answer for a container that does not exist (deleted, or recreated under another name). */
export const CONTAINER_NOT_FOUND = "DOCKER_CONTAINER_NOT_FOUND"

/** The host's last check as a status-dot health. */
export const dockerHostHealth = (
  host: Pick<DockerHost, "checkedAt" | "checkError">
): HealthStatus => (host.checkError ? "error" : host.checkedAt ? "healthy" : "unknown")
