import { useMemo } from "react"
import { GitFork } from "lucide-react"

import type { AppHealth, AppResourceNode } from "@/@types/models"
import { HealthText } from "@/components/apps/detail/health-icon"
import { AppIcon, KindIcon } from "@/components/apps/detail/kind-icon"
import {
  NODE_ACTION,
  type NodeAction,
  nodeActions,
} from "@/components/apps/detail/use-node-actions"
import { Icon } from "@/components/shared/icons"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { APP_NODE_ID, childrenByParent, compareNodes, matchesSearch, nodeId } from "@/lib/app-tree"
import { cn } from "@/lib/utils"

/** Inline buttons of a row (the reference shows YAML on objects, Logs and Shell on pods). */
const ROW_ACTIONS: NodeAction[] = ["yaml", "logs", "shell"]

type Props = {
  app: { name: string; namespace: string; clusterName: string; health: AppHealth }
  nodes: AppResourceNode[]
  search: string
  onOpen: (node: AppResourceNode | null) => void
  onAction: (action: NodeAction, node: AppResourceNode) => void
}

/** The tree view (reference: ResourceTreeView): the same objects as the graph, nested by owner. */
export function AppResourceTreeView({ app, nodes, search, onOpen, onAction }: Props) {
  const byId = useMemo(() => new Map(nodes.map((n) => [nodeId(n), n])), [nodes])
  const children = useMemo(() => childrenByParent(nodes), [nodes])
  const childrenOf = (id: string) =>
    (children.get(id) ?? []).map((c) => byId.get(c)!).sort(compareNodes)

  const level = (id: string, depth: number): React.ReactNode => {
    const items = childrenOf(id)
    if (items.length === 0) return null
    return (
      <div className={cn("space-y-2", depth > 0 && "ml-4 border-l-2 border-border pl-6")}>
        {items.map((node) => (
          <div key={nodeId(node)} className="space-y-2">
            <Row
              node={node}
              depth={depth}
              dimmed={!matchesSearch(node, search)}
              onOpen={onOpen}
              onAction={onAction}
            />
            {level(nodeId(node), depth + 1)}
          </div>
        ))}
      </div>
    )
  }

  return (
    <div className="h-full min-h-[620px] space-y-4 overflow-y-auto rounded-xl border bg-card p-6 text-card-foreground">
      <div className="flex items-center justify-between border-b pb-3">
        <div>
          <h4 className="flex items-center gap-2 text-sm font-bold">
            <GitFork className="size-4 text-primary" />
            Resource hierarchy
          </h4>
          <p className="text-xs text-muted-foreground">
            The application's objects in the cluster and what they own
          </p>
        </div>
        <Badge variant="outline" className="border-primary/20 bg-primary/10 font-mono text-primary">
          {nodes.length} resources
        </Badge>
      </div>

      <div className="space-y-3 font-mono text-xs">
        <button
          type="button"
          onClick={() => onOpen(null)}
          className="flex w-full items-center justify-between rounded-lg border border-primary/30 bg-primary/5 p-3 text-left"
        >
          <div className="flex items-center gap-3">
            <AppIcon />
            <div>
              <div className="font-bold text-primary">Application: {app.name}</div>
              <div className="text-[11px] text-muted-foreground">
                Namespace: {app.namespace} • Cluster: {app.clusterName}
              </div>
            </div>
          </div>
          <HealthText health={app.health} className="text-[11px]" />
        </button>

        {nodes.length === 0 ? (
          <p className="ml-4 border-l-2 border-border pl-6 text-muted-foreground">
            Nothing is deployed. Apply to create the application's objects.
          </p>
        ) : (
          <div className="ml-4 border-l-2 border-border pl-6">{level(APP_NODE_ID, 0)}</div>
        )}
      </div>
    </div>
  )
}

function Row({
  node,
  depth,
  dimmed,
  onOpen,
  onAction,
}: {
  node: AppResourceNode
  depth: number
  dimmed: boolean
  onOpen: (node: AppResourceNode) => void
  onAction: (action: NodeAction, node: AppResourceNode) => void
}) {
  const actions = nodeActions(node).filter((a) => ROW_ACTIONS.includes(a))
  const detail = [
    node.serviceType &&
      `${node.serviceType}${node.ports.length ? ` (${node.ports.join(", ")})` : ""}`,
    node.kind !== "Pod" && node.ready && `${node.ready} ready`,
    node.revision && `rev:${node.revision}`,
    node.status,
    node.restarts ? `${node.restarts} restarts` : null,
  ].filter(Boolean)

  return (
    <div
      className={cn(
        "flex items-center justify-between gap-3 rounded-lg border p-2.5 transition-opacity",
        depth === 0 ? "bg-muted/40" : "bg-background/40",
        dimmed && "opacity-40"
      )}
    >
      <button
        type="button"
        onClick={() => onOpen(node)}
        className="flex min-w-0 items-center gap-3 text-left"
      >
        <KindIcon kind={node.kind} className="w-8" />
        <div className="min-w-0">
          <span className="font-bold">{node.kind}: </span>
          <span className="break-all">{node.name}</span>
          {detail.length > 0 && (
            <span className="ml-2 text-muted-foreground">{detail.join(" · ")}</span>
          )}
        </div>
      </button>
      <div className="flex shrink-0 items-center gap-2">
        <HealthText health={node.health} className="text-[11px]" />
        {actions.map((action) => (
          <Button
            key={action}
            variant={action === "logs" ? "secondary" : "outline"}
            size="xs"
            className="font-sans"
            onClick={() => onAction(action, node)}
          >
            <Icon name={NODE_ACTION[action].icon} data-icon="inline-start" />
            {action === "yaml" ? "YAML" : NODE_ACTION[action].label}
          </Button>
        ))}
      </div>
    </div>
  )
}
