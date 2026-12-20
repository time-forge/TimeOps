import { HealthIcon } from "@/components/apps/detail/health-icon"
import { DockerKindIcon } from "@/components/docker/resource/docker-kind-icon"
import { Icon } from "@/components/shared/icons"
import type { GraphCardContext } from "@/components/shared/resource-graph/resource-graph-canvas"
import { ResourceNodeShell } from "@/components/shared/resource-graph/resource-node-shell"
import { ToneBadge } from "@/components/shared/status"
import { DropdownMenuItem, DropdownMenuSeparator } from "@/components/ui/dropdown-menu"
import {
  cpuText,
  DOCKER_NODE_SIZE,
  type DockerGraphNode,
  memoryText,
  nodeLabel,
  type ResourceTab,
  resourceTabs,
  type Usage,
} from "@/lib/docker-app-graph"

/** The card's chips: badges sized down to fit (the application graph may go below text-xs, docs/ui.md). */
const CHIP = "h-4 px-1.5 text-[10px]"
const RUNNING = "running"

type Props = {
  node: DockerGraphNode
  context: GraphCardContext
  /** Opens the resource's panel on a tab. */
  onOpen: (node: DockerGraphNode, tab: ResourceTab) => void
}

/** A node of the Docker application's topology: kind icon, name, health and the numbers that matter for its kind. */
export function DockerResourceNodeCard({ node, context, onOpen }: Props) {
  const tabs = resourceTabs(node)
  return (
    <ResourceNodeShell
      size={DOCKER_NODE_SIZE}
      name={node.name}
      label={nodeLabel(node)}
      {...context}
      onOpen={tabs.length > 0 ? () => onOpen(node, "details") : undefined}
      menu={
        tabs.includes("logs") && (
          <>
            <DropdownMenuItem onClick={() => onOpen(node, "details")}>
              <Icon name="detail" />
              Details
            </DropdownMenuItem>
            <DropdownMenuSeparator />
            <DropdownMenuItem onClick={() => onOpen(node, "logs")}>
              <Icon name="logs" />
              Logs
            </DropdownMenuItem>
            {node.kind === "container" && (
              <DropdownMenuItem
                disabled={!tabs.includes("shell")}
                onClick={() => onOpen(node, "shell")}
              >
                <Icon name="shell" />
                Shell
              </DropdownMenuItem>
            )}
          </>
        )
      }
    >
      <DockerKindIcon kind={node.kind} />
      <div className="min-w-0 flex-1">
        <div className="truncate pr-6 text-xs leading-tight font-bold" title={node.name}>
          {node.name}
        </div>
        <div className="mt-1.5 flex min-w-0 items-center gap-1.5">
          {node.health && <HealthIcon health={node.health} />}
          <div className="flex min-w-0 items-center gap-1 overflow-hidden font-mono">
            <Chips node={node} />
          </div>
        </div>
      </div>
    </ResourceNodeShell>
  )
}

function Chips({ node }: { node: DockerGraphNode }) {
  switch (node.kind) {
    case "container": {
      const c = node.container!
      if (c.state !== RUNNING)
        return (
          <ToneBadge tone={c.exitCode === 0 ? "muted" : "danger"} className={CHIP}>
            {c.exitCode !== null && c.exitCode !== undefined ? `exit ${c.exitCode}` : c.state}
          </ToneBadge>
        )
      return <UsageChips usage={node.usage} />
    }
    case "service":
    case "app":
      return (
        <>
          {node.running && (
            <ToneBadge tone="muted" className={CHIP}>
              <span title={`${node.running.running} of ${node.running.total} containers running`}>
                {node.running.running}/{node.running.total}
              </span>
            </ToneBadge>
          )}
          <UsageChips usage={node.usage} />
        </>
      )
    case "domain":
      return (
        <ToneBadge tone="muted" className={CHIP}>
          {node.domain!.https ? "https" : "http"} → :{node.domain!.port}
        </ToneBadge>
      )
    default:
      return null
  }
}

function UsageChips({ usage }: { usage: Usage | null }) {
  if (!usage) return null
  return (
    <>
      <ToneBadge tone="muted" className={CHIP}>
        {cpuText(usage.cpuPercent)}
      </ToneBadge>
      <ToneBadge tone="muted" className={CHIP}>
        {memoryText(usage.memoryUsedBytes)}
      </ToneBadge>
    </>
  )
}
