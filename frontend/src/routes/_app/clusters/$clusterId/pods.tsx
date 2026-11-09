import { createFileRoute } from "@tanstack/react-router"

import type { PodPhase } from "@/@types/models"
import { PageHeader } from "@/components/shared/page-header"
import { EmptyState, QueryState } from "@/components/shared/query-state"
import { ToneBadge, type Tone } from "@/components/shared/status"
import { Card } from "@/components/ui/card"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetPods } from "@/hooks/api/use-kube"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/clusters/$clusterId/pods")({
  component: PodsPage,
})

const phaseTone: Record<PodPhase, Tone> = {
  Running: "success",
  Succeeded: "muted",
  Pending: "info",
  Failed: "danger",
  CrashLoopBackOff: "danger",
}

function PodsPage() {
  const { clusterId } = Route.useParams()
  const { ns } = Route.useSearch()
  const { data: pods, isLoading, error } = useGetPods(clusterId, ns)

  return (
    <div className="space-y-5 p-5">
      <PageHeader
        title="Pods"
        meta={pods && <ToneBadge tone="info">{pods.length}</ToneBadge>}
        description={ns ? `Namespace: ${ns}` : "All namespaces"}
      />
      <QueryState isLoading={isLoading} error={error} />
      {pods?.length === 0 && (
        <EmptyState title="No pods" description="Nothing runs in this namespace." />
      )}
      {pods && pods.length > 0 && (
        <Card className="py-0">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Name</TableHead>
                <TableHead>Namespace</TableHead>
                <TableHead>Status</TableHead>
                <TableHead>Ready</TableHead>
                <TableHead className="text-right">Restarts</TableHead>
                <TableHead>Node</TableHead>
                <TableHead className="text-right">Age</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {pods.map((pod) => (
                <TableRow key={`${pod.namespace}/${pod.name}`}>
                  <TableCell className="font-mono text-xs">{pod.name}</TableCell>
                  <TableCell className="text-xs">{pod.namespace}</TableCell>
                  <TableCell>
                    <ToneBadge tone={phaseTone[pod.phase]}>{pod.phase}</ToneBadge>
                  </TableCell>
                  <TableCell className="font-mono text-xs">{pod.ready}</TableCell>
                  <TableCell
                    className={`text-right font-mono text-xs ${pod.restarts > 5 ? "text-destructive" : ""}`}
                  >
                    {pod.restarts}
                  </TableCell>
                  <TableCell className="text-xs text-muted-foreground">{pod.node}</TableCell>
                  <TableCell className="text-right text-xs text-muted-foreground">
                    {formatAgo(pod.createdAt)}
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
