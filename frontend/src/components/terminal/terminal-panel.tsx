import { useState } from "react"

import { Icon } from "@/components/shared/icons"
import { TerminalView, type TerminalHandle } from "@/components/terminal/terminal-view"
import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import { useTerminal, type TerminalState, type TerminalTarget } from "@/hooks/use-terminal"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { TERMINAL_STATE_LABEL, terminalClosedMessage } from "@/lib/terminal"
import { cn } from "@/lib/utils"

type ClosedState = Extract<TerminalState, { status: "closed" }>

/**
 * The one interactive terminal frame (server terminal, pod shell, Docker container shell): a header (icon, `title`,
 * state badge, the caller's `controls` and `actions`), the shared `TerminalView`, a "connecting" overlay and a bar with
 * Reconnect when the session ends. The session opens on mount and closes on unmount (`useTerminal`). Always dark
 * (docs/ui.md). **The caller decides the size** through `className`: `flex-1` to fill a flex column, `h-[45vh]`, a fixed
 * position…; the frame itself only keeps a minimum height.
 */
export function TerminalPanel({
  target,
  title,
  label,
  connectingText,
  controls,
  actions,
  closedActions,
  className,
}: {
  target: TerminalTarget
  /** Next to the icon: what the shell runs in (`user@host`, `namespace/pod`, a container). */
  title: React.ReactNode
  /** Accessible name of the panel. */
  label: string
  /** The overlay text while the session opens. */
  connectingText: string
  /** After the state badge (e.g. the pod's container select). */
  controls?: React.ReactNode
  /** Right end of the header (e.g. a close button). */
  actions?: React.ReactNode
  /** Extra buttons next to Reconnect when the session ended (e.g. "Review server" on a host key mismatch). */
  closedActions?: (state: ClosedState) => React.ReactNode
  /** Size and placement, chosen by the caller; also rounding and borders to override. */
  className?: string
}) {
  const workspaceId = useWorkspaceId()
  const [view, setView] = useState<TerminalHandle | null>(null)
  const { state, reconnect } = useTerminal(workspaceId, target, view)
  const badge = TERMINAL_STATE_LABEL[state.status]

  return (
    <section
      aria-label={label}
      className={cn(
        "flex min-h-56 flex-col overflow-hidden rounded-xl border border-zinc-800 bg-[#09090b] text-zinc-200",
        className
      )}
    >
      <header className="flex flex-wrap items-center gap-2 border-b border-zinc-800 px-3 py-1.5 text-xs">
        <Icon name="shell" className="size-4 text-zinc-400" />
        <span className="truncate font-mono text-zinc-400">{title}</span>
        <span className="flex items-center gap-1.5 rounded-full border border-zinc-700 px-2 py-0.5 text-xs">
          <span className={cn("size-1.5 rounded-full", badge.dot)} />
          {badge.label}
        </span>
        {controls}
        {actions && <div className="ml-auto flex items-center gap-1">{actions}</div>}
      </header>
      <div className="relative min-h-0 flex-1 p-2">
        <TerminalView onReady={setView} />
        {state.status === "connecting" && (
          <div className="absolute inset-0 flex items-center justify-center gap-2 text-xs text-zinc-400">
            <Spinner />
            {connectingText}
          </div>
        )}
        {state.status === "closed" && (
          <div className="absolute inset-x-0 bottom-0 flex flex-col gap-2 border-t border-zinc-800 bg-zinc-950/95 px-4 py-2 text-sm sm:flex-row sm:items-center sm:justify-between">
            <span>{terminalClosedMessage(state)}</span>
            <div className="flex gap-2">
              {closedActions?.(state)}
              <Button size="sm" variant="secondary" onClick={reconnect}>
                <Icon name="refresh" data-icon="inline-start" />
                Reconnect
              </Button>
            </div>
          </div>
        )}
      </div>
    </section>
  )
}
