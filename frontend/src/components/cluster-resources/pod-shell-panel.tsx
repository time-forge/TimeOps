import { useState } from "react"

import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { TerminalView, type TerminalHandle } from "@/components/terminal/terminal-view"
import { Button } from "@/components/ui/button"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Spinner } from "@/components/ui/spinner"
import { useTerminal } from "@/hooks/use-terminal"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { TERMINAL_STATE_LABEL, terminalClosedMessage } from "@/lib/terminal"
import { cn } from "@/lib/utils"
import { usePodShellStore, type PodShellTarget } from "@/store/pod-shell"

/** Select value meaning "let the server pick" (the pod's default-container annotation, else the first container). */
const DEFAULT_CONTAINER = ""

/**
 * Pod shell (exec) in a panel fixed to the bottom of the window, mounted by the cluster layout so it stays open while
 * moving between the cluster's pages. One shell at a time; the close button ends the session. A first version: the
 * layout (dock, tabs, resize) gets customized later. Always dark, like the server terminal.
 */
export function PodShellPanel({ clusterId }: { clusterId: string }) {
  const target = usePodShellStore((s) => s.target)
  if (!target || target.clusterId !== clusterId) return null
  // A new pod gets a fresh panel (container choice and session).
  return <PodShell key={`${target.namespace}/${target.pod}`} target={target} />
}

function PodShell({ target }: { target: PodShellTarget }) {
  const close = usePodShellStore((s) => s.close)
  const workspaceId = useWorkspaceId()
  const [container, setContainer] = useState<string | null>(null)
  const [view, setView] = useState<TerminalHandle | null>(null)
  const { state, reconnect } = useTerminal(
    workspaceId,
    {
      kind: "pod",
      clusterId: target.clusterId,
      namespace: target.namespace,
      pod: target.pod,
      container,
    },
    view
  )
  const badge = TERMINAL_STATE_LABEL[state.status]
  const containers = [
    { value: DEFAULT_CONTAINER, label: "default container" },
    ...target.containers.map((name) => ({ value: name, label: name })),
  ]

  return (
    <section
      aria-label={`Shell in pod ${target.pod}`}
      className="fixed inset-x-0 bottom-0 z-40 flex h-[45vh] min-h-56 flex-col border-t border-zinc-800 bg-[#09090b] text-zinc-200 shadow-2xl"
    >
      <header className="flex flex-wrap items-center gap-2 border-b border-zinc-800 px-3 py-1.5 text-xs">
        <Icon name="shell" className="size-4 text-zinc-400" />
        <span className="font-semibold">Shell</span>
        <span className="truncate font-mono text-zinc-400">
          {target.namespace}/{target.pod}
        </span>
        <span className="flex items-center gap-1.5 rounded-full border border-zinc-700 px-2 py-0.5 text-[11px]">
          <span className={cn("size-1.5 rounded-full", badge.dot)} />
          {badge.label}
        </span>
        {target.containers.length > 1 && (
          <Select
            items={containers}
            value={container ?? DEFAULT_CONTAINER}
            onValueChange={(v) => setContainer(v ? v : null)}
          >
            <SelectTrigger size="sm" className="h-7 w-44 font-mono text-xs" aria-label="Container">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {containers.map((c) => (
                <SelectItem key={c.value} value={c.value} className="font-mono text-xs">
                  {c.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        )}
        <div className="ml-auto flex items-center gap-1">
          {state.status === "closed" && (
            <IconButton icon="refresh" label="Reconnect" size="sm" onClick={reconnect} />
          )}
          <IconButton icon="close" label="Close shell" size="sm" onClick={close} />
        </div>
      </header>

      <div className="relative min-h-0 flex-1 p-2">
        <TerminalView onReady={setView} />
        {state.status === "connecting" && (
          <div className="absolute inset-0 flex items-center justify-center gap-2 text-xs text-zinc-400">
            <Spinner />
            Opening a shell in {target.pod}…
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
