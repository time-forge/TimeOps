import { createFileRoute } from "@tanstack/react-router"

import { UsageBar } from "@/components/shared/metric-card"
import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Card } from "@/components/ui/card"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetNodes } from "@/hooks/api/use-kube"
import { percent } from "@/lib/format"

export const Route = createFileRoute("/_app/clusters/$clusterId/nodes")({
  component: NodesPage,
})

function NodesPage() {
  const { clusterId } = Route.useParams()
  const { data: nodes, isLoading, error } = useGetNodes(clusterId)

  return (
    <div className="space-y-5 p-5">
      <PageHeader title="Nodes" meta={nodes && <ToneBadge tone="info">{nodes.length}</ToneBadge>} />
      <QueryState isLoading={isLoading} error={error} />
      {nodes && (
        <Card className="py-0">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Name</TableHead>
                <TableHead>Roles</TableHead>
                <TableHead>Status</TableHead>
                <TableHead>Version</TableHead>
                <TableHead className="w-40">CPU</TableHead>
                <TableHead className="w-40">Memory</TableHead>
                <TableHead className="text-right">Pods</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {nodes.map((node) => (
                <TableRow key={node.name}>
                  <TableCell>
                    <p className="font-medium">{node.name}</p>
                    <p className="font-mono text-xs text-muted-foreground">{node.internalIp}</p>
                  </TableCell>
                  <TableCell className="text-xs">{node.roles.join(", ")}</TableCell>
                  <TableCell>
                    <ToneBadge tone={node.status === "Ready" ? "success" : "danger"}>
                      {node.status}
                    </ToneBadge>
                  </TableCell>
                  <TableCell className="font-mono text-xs">{node.kubeletVersion}</TableCell>
                  <TableCell>
                    <Usage
                      text={`${node.cpuUsedCores}/${node.cpuCapacityCores}`}
                      pct={percent(node.cpuUsedCores, node.cpuCapacityCores)}
                    />
                  </TableCell>
                  <TableCell>
                    <Usage
                      text={`${node.memoryUsedGiB}/${node.memoryCapacityGiB} GiB`}
                      pct={percent(node.memoryUsedGiB, node.memoryCapacityGiB)}
                      bar="bg-chart-2"
                    />
                  </TableCell>
                  <TableCell className="text-right font-mono text-xs">
                    {node.pods}/{node.podCapacity}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </Card>
      )}
    </div>
  )
}

function Usage({ text, pct, bar }: { text: string; pct: number; bar?: string }) {
  return (
    <div className="space-y-1">
      <p className="font-mono text-[11px] text-muted-foreground">
        {text} ({pct}%)
      </p>
      <UsageBar value={pct} className={bar} />
    </div>
  )
}
