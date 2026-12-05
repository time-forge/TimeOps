import { useState } from "react"

import { Icon } from "@/components/shared/icons"
import { TerminalView, type TerminalHandle } from "@/components/terminal/terminal-view"
import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import { useTerminal } from "@/hooks/use-terminal"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { TERMINAL_STATE_LABEL, terminalClosedMessage } from "@/lib/terminal"
import { cn } from "@/lib/utils"

/**
 * An interactive shell in a container of a Docker host (any container, by name or id): the shared terminal view over
 * `OpenDockerContainer` (Docker API over SSH; bash, else sh). The session opens on mount and closes on unmount. Always
 * dark, like the server terminal and the pod shell. The caller gives it a height.
 */
export function DockerContainerShell({
  dockerHostId,
  container,
}: {
  dockerHostId: string
  container: string
}) {
  const workspaceId = useWorkspaceId()
  const [view, setView] = useState<TerminalHandle | null>(null)
  const { state, reconnect } = useTerminal(
    workspaceId,
    { kind: "docker-container", dockerHostId, container },
    view
  )
  const badge = TERMINAL_STATE_LABEL[state.status]

  return (
    <section
      aria-label={`Shell in container ${container}`}
      className="flex h-full min-h-56 flex-col overflow-hidden rounded-xl border border-zinc-800 bg-[#09090b] text-zinc-200"
    >
      <header className="flex items-center gap-2 border-b border-zinc-800 px-3 py-1.5 text-xs">
        <Icon name="shell" className="size-4 text-zinc-400" />
        <span className="truncate font-mono text-zinc-400">{container}</span>
        <span className="flex items-center gap-1.5 rounded-full border border-zinc-700 px-2 py-0.5 text-xs">
          <span className={cn("size-1.5 rounded-full", badge.dot)} />
          {badge.label}
        </span>
      </header>
      <div className="relative min-h-0 flex-1 p-2">
        <TerminalView onReady={setView} />
        {state.status === "connecting" && (
          <div className="absolute inset-0 flex items-center justify-center gap-2 text-xs text-zinc-400">
            <Spinner />
            Opening a shell in {container}…
          </div>
        )}
        {state.status === "closed" && (
          <div className="absolute inset-x-0 bottom-0 flex items-center justify-between gap-2 border-t border-zinc-800 bg-zinc-950/95 px-4 py-2 text-sm">
            <span>{terminalClosedMessage(state)}</span>
            <Button size="sm" variant="secondary" onClick={reconnect}>
              <Icon name="refresh" data-icon="inline-start" />
              Reconnect
            </Button>
          </div>
        )}
      </div>
    </section>
  )
}
