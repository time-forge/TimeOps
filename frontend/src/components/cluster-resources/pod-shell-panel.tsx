import { useState } from "react"

import { IconButton } from "@/components/shared/icon-button"
import { TerminalPanel } from "@/components/terminal/terminal-panel"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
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
  const [container, setContainer] = useState<string | null>(null)
  const containers = [
    { value: DEFAULT_CONTAINER, label: "default container" },
    ...target.containers.map((name) => ({ value: name, label: name })),
  ]

  return (
    <TerminalPanel
      target={{
        kind: "pod",
        clusterId: target.clusterId,
        namespace: target.namespace,
        pod: target.pod,
        container,
      }}
      title={
        <>
          <span className="font-sans font-semibold text-zinc-200">Shell</span> {target.namespace}/
          {target.pod}
        </>
      }
      label={`Shell in pod ${target.pod}`}
      connectingText={`Opening a shell in ${target.pod}…`}
      className="fixed inset-x-0 bottom-0 z-40 h-[45vh] rounded-none border-x-0 border-b-0 shadow-2xl"
      controls={
        target.containers.length > 1 && (
          <Select
            items={containers}
            value={container ?? DEFAULT_CONTAINER}
            onValueChange={(v) => setContainer(v ? v : null)}
          >
            <SelectTrigger className="w-44 font-mono text-xs" aria-label="Container">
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
        )
      }
      actions={<IconButton icon="close" label="Close shell" size="sm" onClick={close} />}
    />
  )
}
