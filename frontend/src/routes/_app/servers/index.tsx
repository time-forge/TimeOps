import { Link, createFileRoute } from "@tanstack/react-router"

import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { HealthBadge } from "@/components/shared/status"
import { Card } from "@/components/ui/card"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useGetServerList } from "@/hooks/api/use-server"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/servers/")({
  component: ServersPage,
})

function ServersPage() {
  const { data: servers, isLoading, error } = useGetServerList()
  const { data: clusters = [] } = useGetClusterList()
  const clusterName = (id: string | null) => clusters.find((c) => c.id === id)?.name

  return (
    <div className="space-y-5 p-5">
      <PageHeader
        title="Servers"
        description="Machines TimeOps reaches over SSH to provision clusters."
      />
      <QueryState isLoading={isLoading} error={error} />
      {servers && (
        <Card className="py-0">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Name</TableHead>
                <TableHead>Address</TableHead>
                <TableHead>OS</TableHead>
                <TableHead>Cluster</TableHead>
                <TableHead>Status</TableHead>
                <TableHead className="text-right">Last seen</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {servers.map((server) => (
                <TableRow key={server.id}>
                  <TableCell className="font-medium">{server.name}</TableCell>
                  <TableCell className="font-mono text-xs">
                    {server.user}@{server.host}:{server.port}
                  </TableCell>
                  <TableCell className="text-xs text-muted-foreground">
                    {server.os} · {server.arch}
                  </TableCell>
                  <TableCell>
                    {server.clusterId ? (
                      <Link
                        to="/clusters/$clusterId"
                        params={{ clusterId: server.clusterId }}
                        className="text-primary hover:underline"
                      >
                        {clusterName(server.clusterId) ?? server.clusterId}
                      </Link>
                    ) : (
                      <span className="text-muted-foreground">—</span>
                    )}
                  </TableCell>
                  <TableCell>
                    <HealthBadge status={server.status} />
                  </TableCell>
                  <TableCell className="text-right text-xs text-muted-foreground">
                    {formatAgo(server.lastSeenAt)}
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
