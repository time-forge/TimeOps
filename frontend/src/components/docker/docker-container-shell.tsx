import { TerminalPanel } from "@/components/terminal/terminal-panel"

/**
 * An interactive shell in a container of a Docker host (any container, by name or id): the shared terminal panel over
 * `OpenDockerContainer` (Docker API over SSH; bash, else sh). The session opens on mount and closes on unmount. The
 * caller gives it its size (`className`).
 */
export function DockerContainerShell({
  dockerHostId,
  container,
  className,
}: {
  dockerHostId: string
  container: string
  className?: string
}) {
  return (
    <TerminalPanel
      target={{ kind: "docker-container", dockerHostId, container }}
      title={container}
      label={`Shell in container ${container}`}
      connectingText={`Opening a shell in ${container}…`}
      className={className}
    />
  )
}
