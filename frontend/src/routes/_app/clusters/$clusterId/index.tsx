import { Link, createFileRoute } from "@tanstack/react-router"
import { KeyRound, Plug, Plus, RefreshCw } from "lucide-react"
import { toast } from "sonner"

import { useState } from "react"

import { ClusterSourceBadges, ClusterStatusBadge } from "@/components/clusters/cluster-status-badge"
import { KubeconfigDialog } from "@/components/clusters/kubeconfig-dialog"
import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Card, CardAction, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { useGetAppList } from "@/hooks/api/use-app"
import {
  useGetClusterById,
  useRefreshClusterCredentials,
  useTestCluster,
} from "@/hooks/api/use-cluster"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/clusters/$clusterId/")({
  component: ClusterOverview,
})

/** Applications shown on the overview; the Applications page has the rest. */
const APP_PAGE = 50

function ClusterOverview() {
  const { clusterId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const { data: cluster } = useGetClusterById(workspaceId, clusterId)
  const apps = useGetAppList(workspaceId, { clusterId, pageSize: APP_PAGE })
  const test = useTestCluster(workspaceId)
  const refresh = useRefreshClusterCredentials(workspaceId)
  const [replaceOpen, setReplaceOpen] = useState(false)

  if (!cluster) return null
  const imported = cluster.source === "kubeconfig"

  return (
    <div className="space-y-5 p-5">
      <PageHeader
        title={cluster.name}
        meta={
          <div className="flex items-center gap-2">
            <ClusterStatusBadge status={cluster.status} />
            {!imported && (
              <ToneBadge tone="warning" className="uppercase">
                k3s
              </ToneBadge>
            )}
            <ClusterSourceBadges cluster={cluster} />
          </div>
        }
        description={
          cluster.lastCheckedAt
            ? `${cluster.kubeVersion ?? "version unknown"} · checked ${formatAgo(cluster.lastCheckedAt)}`
            : "Not checked yet"
        }
        actions={
          <>
            {imported ? (
              <Button variant="outline" onClick={() => setReplaceOpen(true)}>
                <KeyRound data-icon="inline-start" />
                Replace kubeconfig
              </Button>
            ) : (
              <Button
                variant="outline"
                disabled={refresh.isPending}
                title="Read the k3s kubeconfig over SSH again (after a reinstall or a certificate rotation)"
                onClick={() =>
                  refresh.mutate(cluster.id, {
                    onSuccess: (refreshed) =>
                      toast.success(`Credentials of ${refreshed.name} refreshed`),
                  })
                }
              >
                <RefreshCw data-icon="inline-start" />
                Refresh credentials
              </Button>
            )}
            <Button
              variant="outline"
              disabled={test.isPending}
              onClick={() =>
                test.mutate(cluster.id, {
                  onSuccess: (tested) =>
                    toast.success(`${tested.name} is reachable (${tested.kubeVersion})`),
                })
              }
            >
              <Plug data-icon="inline-start" />
              Test connection
            </Button>
          </>
        }
      />

      {cluster.statusReason && (
        <div
          role="alert"
          className="rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {cluster.statusReason}
        </div>
      )}

      <div className="grid gap-4 lg:grid-cols-[22rem_1fr]">
        <Card>
          <CardHeader>
            <CardTitle>Nodes</CardTitle>
          </CardHeader>
          <CardContent className="space-y-1">
            {imported && (
              <div className="space-y-1 px-2 py-2 text-sm">
                <p>
                  <span className="font-semibold">{cluster.nodeCount}</span>{" "}
                  <span className="text-muted-foreground">nodes reported by the API</span>
                </p>
                <p className="font-mono text-xs text-muted-foreground">
                  {cluster.apiServer ?? "server from the kubeconfig"} · context {cluster.context}
                </p>
              </div>
            )}
            {cluster.nodes.map((node) => (
              <Link
                key={node.serverId}
                to="/servers/$serverId"
                params={{ serverId: node.serverId }}
                className="flex items-center gap-3 rounded-md px-2 py-2 hover:bg-muted/50"
              >
                <span className="flex-1 truncate text-sm font-medium">
                  {node.serverName ?? node.serverId}
                </span>
                <span className="font-mono text-xs text-subtle-foreground">{node.serverHost}</span>
                <ToneBadge tone="info">{node.role}</ToneBadge>
              </Link>
            ))}
            <p className="px-2 pt-2 text-xs text-muted-foreground">
              {imported
                ? "Imported from a kubeconfig: TimeOps connects to the API directly. Node details come with cluster resources."
                : `TimeOps read the k3s kubeconfig over SSH once and calls the API directly at ${cluster.apiServer ?? "the node's port 6443"}.`}
            </p>
          </CardContent>
        </Card>

        <Card>
          <CardHeader>
            <CardTitle className="self-center">Applications</CardTitle>
            <CardAction>
              <Button size="sm" render={<Link to="/applications/new" search={{ clusterId }} />}>
                <Plus data-icon="inline-start" />
                New application
              </Button>
            </CardAction>
          </CardHeader>
          <CardContent className="space-y-1">
            <QueryState isLoading={apps.isLoading} error={apps.error} rows={3} />
            {apps.data?.items.length === 0 && (
              <p className="px-2 py-4 text-xs text-muted-foreground">
                No applications on this cluster yet.
              </p>
            )}
            {apps.data?.items.map((app) => (
              <Link
                key={app.id}
                to="/applications/$appId"
                params={{ appId: app.id }}
                className="flex items-center gap-3 rounded-md px-2 py-2 hover:bg-muted/50"
              >
                <span className="flex-1 truncate text-sm font-medium">{app.name}</span>
                <span className="font-mono text-xs text-subtle-foreground">{app.namespace}</span>
                <span className="font-mono text-xs text-muted-foreground">
                  {app.chart ?? "yaml"} {app.version}
                </span>
                <ToneBadge tone={app.revision > 0 ? "success" : "muted"}>
                  rev {app.revision}
                </ToneBadge>
              </Link>
            ))}
          </CardContent>
        </Card>
      </div>
      {imported && (
        <KubeconfigDialog
          // Remount after a replace so the form starts from the stored address and context, not the old ones.
          key={`${cluster.apiServer ?? ""}|${cluster.context ?? ""}`}
          open={replaceOpen}
          onOpenChange={setReplaceOpen}
          workspaceId={workspaceId}
          cluster={cluster}
        />
      )}
    </div>
  )
}
