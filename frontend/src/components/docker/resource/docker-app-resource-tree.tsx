import { useMemo } from "react"

import { HealthIcon } from "@/components/apps/detail/health-icon"
import { DockerKindIcon } from "@/components/docker/resource/docker-kind-icon"
import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import {
  APP_ID,
  cpuText,
  type DockerGraphNode,
  matchesSearch,
  memoryText,
  nodeLabel,
  type ResourceTab,
  resourceTabs,
} from "@/lib/docker-app-graph"
import { childrenByParent } from "@/lib/resource-graph"
import { cn } from "@/lib/utils"

const RUNNING = "running"

/**
 * The Docker application's Tree view: the same nodes as the topology, nested under their parents. A network or volume
 * several containers use is listed under each of them.
 */
export function DockerAppResourceTree({
  appName,
  nodes,
  search,
  onOpen,
}: {
  appName: string
  nodes: DockerGraphNode[]
  search: string
  onOpen: (node: DockerGraphNode, tab: ResourceTab) => void
}) {
  const byId = useMemo(() => new Map(nodes.map((n) => [n.id, n])), [nodes])
  const children = useMemo(() => childrenByParent(nodes), [nodes])
  const root = byId.get(APP_ID)

  const level = (parentId: string, depth: number): React.ReactNode => {
    const ids = children.get(parentId) ?? []
    if (ids.length === 0) return null
    return (
      <ul role="group" className={cn("space-y-2", "ml-4 border-l-2 border-border pl-6")}>
        {ids.map((id) => {
          const node = byId.get(id)!
          return (
            <li
              key={`${parentId}>${id}`}
              role="treeitem"
              aria-label={nodeLabel(node)}
              aria-level={depth + 1}
              aria-selected={false}
              className="space-y-2"
            >
              <Row node={node} dimmed={!matchesSearch(node, search)} onOpen={onOpen} />
              {level(id, depth + 1)}
            </li>
          )
        })}
      </ul>
    )
  }

  return (
    <div className="min-h-0 flex-1 space-y-4 overflow-y-auto rounded-lg border bg-card p-6 text-card-foreground">
      <ul role="tree" aria-label={`Resources of ${appName}`} className="space-y-2">
        {root && (
          <li
            role="treeitem"
            aria-label={nodeLabel(root)}
            aria-level={1}
            aria-selected={false}
            className="space-y-2"
          >
            <Row node={root} dimmed={false} onOpen={onOpen} />
            {level(APP_ID, 1)}
          </li>
        )}
      </ul>
    </div>
  )
}

function Row({
  node,
  dimmed,
  onOpen,
}: {
  node: DockerGraphNode
  dimmed: boolean
  onOpen: (node: DockerGraphNode, tab: ResourceTab) => void
}) {
  const c = node.container
  const tabs = resourceTabs(node)
  return (
    <div
      className={cn(
        "flex flex-wrap items-center gap-x-3 gap-y-1 rounded-lg border bg-background/40 px-3 py-2 text-xs transition-opacity",
        dimmed && "opacity-35"
      )}
    >
      <DockerKindIcon kind={node.kind} />
      {tabs.length > 0 ? (
        <Button
          variant="link"
          size="sm"
          className="h-auto p-0 font-mono text-sm"
          onClick={() => onOpen(node, "details")}
        >
          {node.name}
        </Button>
      ) : (
        <span className="font-mono text-sm">{node.name}</span>
      )}
      {node.health && <HealthIcon health={node.health} />}
      {node.running && (
        <span className="text-subtle-foreground">
          {node.running.running}/{node.running.total} running
        </span>
      )}
      {c && c.state !== RUNNING && (
        <span className={c.exitCode === 0 ? "text-muted-foreground" : "text-destructive"}>
          {c.exitCode !== null && c.exitCode !== undefined ? `exit ${c.exitCode}` : c.state}
        </span>
      )}
      {node.usage && (
        <span className="font-mono text-subtle-foreground">
          {cpuText(node.usage.cpuPercent)} · {memoryText(node.usage.memoryUsedBytes)}
        </span>
      )}
      {node.domain && (
        <span className="font-mono text-subtle-foreground">
          {node.domain.https ? "https" : "http"} → :{node.domain.port}
        </span>
      )}
      {tabs.includes("logs") && (
        <span className="ml-auto flex gap-1">
          <Button
            variant="outline"
            size="sm"
            aria-label={`Logs of ${node.name}`}
            onClick={() => onOpen(node, "logs")}
          >
            <Icon name="logs" data-icon="inline-start" />
            Logs
          </Button>
          {c && (
            <Button
              variant="outline"
              size="sm"
              aria-label={`Shell of ${c.name}`}
              disabled={!tabs.includes("shell")}
              onClick={() => onOpen(node, "shell")}
            >
              <Icon name="shell" data-icon="inline-start" />
              Shell
            </Button>
          )}
        </span>
      )}
    </div>
  )
}
