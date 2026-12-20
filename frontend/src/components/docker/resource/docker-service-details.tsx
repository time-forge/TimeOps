import { HealthIcon, HealthText } from "@/components/apps/detail/health-icon"
import { DetailField, DetailList } from "@/components/docker/resource/detail-field"
import { Button } from "@/components/ui/button"
import { cpuText, type DockerGraphNode, memoryText } from "@/lib/docker-app-graph"

/** A compose service: the sum of its running containers, and links to each container and domain under it. */
export function DockerServiceDetails({
  node,
  containers,
  domains,
  onOpen,
}: {
  node: DockerGraphNode
  containers: DockerGraphNode[]
  domains: DockerGraphNode[]
  onOpen: (node: DockerGraphNode) => void
}) {
  const { usage, running } = node
  return (
    <DetailList>
      <DetailField label="Health">{node.health && <HealthText health={node.health} />}</DetailField>
      <DetailField label="Running">
        {running && `${running.running} of ${running.total} containers`}
      </DetailField>
      <DetailField label="CPU">{usage && cpuText(usage.cpuPercent)}</DetailField>
      <DetailField label="Memory">{usage && memoryText(usage.memoryUsedBytes)}</DetailField>
      <NodeLinks label="Containers" nodes={containers} onOpen={onOpen} />
      <NodeLinks label="Domains" nodes={domains} onOpen={onOpen} />
    </DetailList>
  )
}

function NodeLinks({
  label,
  nodes,
  onOpen,
}: {
  label: string
  nodes: DockerGraphNode[]
  onOpen: (node: DockerGraphNode) => void
}) {
  return (
    <DetailField label={label}>
      {nodes.length > 0 ? (
        <ul className="space-y-1">
          {nodes.map((n) => (
            <li key={n.id} className="flex flex-wrap items-center gap-2">
              {n.health && <HealthIcon health={n.health} />}
              <Button
                variant="link"
                size="sm"
                className="h-auto p-0 font-mono text-xs"
                onClick={() => onOpen(n)}
              >
                {n.name}
              </Button>
              {n.usage && (
                <span className="font-mono text-subtle-foreground">
                  {cpuText(n.usage.cpuPercent)} · {memoryText(n.usage.memoryUsedBytes)}
                </span>
              )}
            </li>
          ))}
        </ul>
      ) : undefined}
    </DetailField>
  )
}
