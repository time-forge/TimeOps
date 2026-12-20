import { useState } from "react"

import type { DockerContainer } from "@/@types/models"
import { DockerContainerLogs } from "@/components/docker/docker-container-logs"
import { DockerContainerShell } from "@/components/docker/docker-container-shell"
import { DockerContainerDetails } from "@/components/docker/resource/docker-container-details"
import { DockerDomainDetails } from "@/components/docker/resource/docker-domain-details"
import { DockerKindIcon } from "@/components/docker/resource/docker-kind-icon"
import { DockerNetworkDetails } from "@/components/docker/resource/docker-network-details"
import { DockerServiceDetails } from "@/components/docker/resource/docker-service-details"
import { DockerVolumeDetails } from "@/components/docker/resource/docker-volume-details"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { PageTabs } from "@/components/shared/page-tabs"
import { Button } from "@/components/ui/button"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import {
  type DockerGraphNode,
  KIND_TITLE,
  type ResourceSelection,
  type ResourceTab,
  resourceTabs,
} from "@/lib/docker-app-graph"

const RUNNING = "running"
const ESCAPE = "escape-key"

const TAB_LABEL: Record<ResourceTab, string> = { details: "Details", logs: "Logs", shell: "Shell" }

type Props = {
  workspaceId: string
  dockerHostId: string
  /** Every node of the application: the panel links a service to its containers and domains. */
  nodes: DockerGraphNode[]
  selected: ResourceSelection | null
  onSelect: (selection: ResourceSelection) => void
  onClose: () => void
}

/**
 * The details of one resource of a Docker application, over the Overview tab: what its kind has to show, and the Logs and
 * Shell of a container. Start / stop / restart and deleting stay on their tabs. Nothing is read before the panel opens.
 */
export function DockerResourceSheet({ nodes, selected, onSelect, onClose, ...host }: Props) {
  const [connected, setConnected] = useState<string | null>(null)
  const node = selected ? nodes.find((n) => n.id === selected.id) : undefined
  const tabs = node ? resourceTabs(node) : []
  // A container that stops while its Shell is open has no Shell any more.
  const tab = selected && tabs.includes(selected.tab) ? selected.tab : "details"
  const inShell = tab === "shell" && connected !== null && connected === node?.id

  const select = (next: ResourceSelection) => {
    setConnected(null)
    onSelect(next)
  }

  return (
    <Sheet
      open={node !== undefined}
      onOpenChange={(open, event) => {
        // Escape is a key of the terminal (vim): it must not end the session.
        if (open || (inShell && event.reason === ESCAPE)) return
        setConnected(null)
        onClose()
      }}
    >
      <SheetContent
        side="right"
        showCloseButton={false}
        className="w-full gap-0 data-[side=right]:w-full data-[side=right]:sm:max-w-4xl"
      >
        {node && (
          <>
            <div className="flex items-center gap-2 border-b px-4 py-3">
              <DockerKindIcon kind={node.kind} />
              <div className="min-w-0 flex-1">
                <SheetTitle className="truncate font-mono text-sm">{node.name}</SheetTitle>
                <SheetDescription className="text-xs">
                  {node.container
                    ? `Container of ${node.container.service}`
                    : KIND_TITLE[node.kind]}
                </SheetDescription>
              </div>
              <IconButton
                icon="close"
                label="Close"
                onClick={() => {
                  setConnected(null)
                  onClose()
                }}
              />
            </div>
            {tabs.length > 1 && (
              <PageTabs
                value={tab}
                onValueChange={(next) => select({ id: node.id, tab: next })}
                tabs={tabs.map((value) => ({ value, label: TAB_LABEL[value] }))}
                className="px-4 pt-2"
              />
            )}
            {tab === "details" && (
              <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4">
                <Details
                  key={node.id}
                  node={node}
                  nodes={nodes}
                  {...host}
                  onOpen={(next) => select({ id: next.id, tab: "details" })}
                />
              </div>
            )}
            {tab === "logs" && (
              <Logs
                key={node.id}
                dockerHostId={host.dockerHostId}
                containers={containersOf(node, nodes)}
              />
            )}
            {tab === "shell" && (
              <Shell
                dockerHostId={host.dockerHostId}
                container={node.name}
                connected={inShell}
                onConnectedChange={(on) => setConnected(on ? node.id : null)}
              />
            )}
          </>
        )}
      </SheetContent>
    </Sheet>
  )
}

const childrenOf = (node: DockerGraphNode, nodes: DockerGraphNode[]) =>
  nodes.filter((n) => n.parentIds.includes(node.id))

/** The containers whose log a node shows: its own, or every one of a service. */
const containersOf = (node: DockerGraphNode, nodes: DockerGraphNode[]) =>
  [node, ...childrenOf(node, nodes)].flatMap((n) => (n.container ? [n.container] : []))

function Details({
  node,
  nodes,
  workspaceId,
  dockerHostId,
  onOpen,
}: {
  node: DockerGraphNode
  nodes: DockerGraphNode[]
  workspaceId: string
  dockerHostId: string
  onOpen: (node: DockerGraphNode) => void
}) {
  const host = { workspaceId, dockerHostId }
  switch (node.kind) {
    case "container":
      return <DockerContainerDetails {...host} container={node.container!} stats={node.stats} />
    case "service": {
      const children = childrenOf(node, nodes)
      return (
        <DockerServiceDetails
          node={node}
          containers={children.filter((n) => n.kind === "container")}
          domains={children.filter((n) => n.kind === "domain")}
          onOpen={onOpen}
        />
      )
    }
    case "domain": {
      const domain = node.domain!
      const target = nodes.find((n) => n.domain && n.domain.id === domain.redirectToId)
      return <DockerDomainDetails domain={domain} redirectTo={target?.domain?.hostname ?? null} />
    }
    case "volume":
      return <DockerVolumeDetails {...host} name={node.name} />
    case "network":
      return <DockerNetworkDetails {...host} name={node.name} />
    default:
      return null
  }
}

function Logs({
  dockerHostId,
  containers,
}: {
  dockerHostId: string
  containers: DockerContainer[]
}) {
  // Kept once chosen: another container starting must not change the log being read.
  const [name, setName] = useState(
    () => (containers.find((c) => c.state === RUNNING) ?? containers[0])?.name
  )
  const active = containers.find((c) => c.name === name) ?? containers[0]
  if (!active) return null
  return (
    <div className="flex min-h-0 flex-1 flex-col">
      <DockerContainerLogs
        // A new viewer per container: its options and Live start fresh.
        key={active.name}
        dockerHostId={dockerHostId}
        container={active.name}
        running={active.state === RUNNING}
        leading={
          containers.length > 1 && (
            <Select
              items={containers.map((c) => ({ value: c.name, label: c.name }))}
              value={active.name}
              onValueChange={(v) => v && setName(v)}
            >
              <SelectTrigger size="sm" className="w-56 font-mono text-xs" aria-label="Container">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {containers.map((c) => (
                  <SelectItem key={c.name} value={c.name} className="font-mono text-xs">
                    {c.name} · {c.state}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          )
        }
      />
    </div>
  )
}

/** Like the Exec tab: nothing is opened (or recorded) before Connect. */
function Shell({
  dockerHostId,
  container,
  connected,
  onConnectedChange,
}: {
  dockerHostId: string
  container: string
  connected: boolean
  onConnectedChange: (connected: boolean) => void
}) {
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4 p-4">
      <div className="flex items-center justify-between gap-4">
        <span className="text-xs text-muted-foreground">
          bash, else sh · opening a shell is recorded in the audit log
        </span>
        {connected ? (
          <Button variant="outline" size="sm" onClick={() => onConnectedChange(false)}>
            <Icon name="close" data-icon="inline-start" />
            Disconnect
          </Button>
        ) : (
          <Button size="sm" onClick={() => onConnectedChange(true)}>
            <Icon name="shell" data-icon="inline-start" />
            Connect
          </Button>
        )}
      </div>
      {connected && (
        <DockerContainerShell
          dockerHostId={dockerHostId}
          container={container}
          className="min-h-0 flex-1"
        />
      )}
    </div>
  )
}
