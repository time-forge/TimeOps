import { useState } from "react"
import { createFileRoute, useNavigate } from "@tanstack/react-router"
import { Boxes, ChevronDown, FileKey, KeyRound, Plug, Plus, Server, Trash2 } from "lucide-react"
import { toast } from "sonner"

import type { Cluster } from "@/@types/models"
import { Icon } from "@/components/shared/icons"
import { AddClusterDialog } from "@/components/clusters/add-cluster-dialog"
import { ClusterSourceBadges, ClusterStatusBadge } from "@/components/clusters/cluster-status-badge"
import { KubeconfigDialog } from "@/components/clusters/kubeconfig-dialog"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useDeleteCluster, useGetClusterList, useTestCluster } from "@/hooks/api/use-cluster"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/clusters/")({
  component: ClustersPage,
})

const SKELETON_ROWS = 3
const COLUMNS = 7

function ClustersPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data: clusters, isLoading, error } = useGetClusterList(workspaceId)
  const test = useTestCluster(workspaceId)
  const remove = useDeleteCluster(workspaceId)
  const [addOpen, setAddOpen] = useState(false)
  const [importOpen, setImportOpen] = useState(false)
  const [replaceFor, setReplaceFor] = useState<Cluster | null>(null)
  const [toDelete, setToDelete] = useState<Cluster | null>(null)

  const runTest = (cluster: Cluster) =>
    test.mutate(cluster.id, {
      onSuccess: (tested) => toast.success(`${tested.name} is reachable (${tested.kubeVersion})`),
    })

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <div className="flex items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">Clusters</h1>
            <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-[11px] text-muted-foreground">
              {clusters ? `${clusters.length} clusters` : "…"}
            </span>
          </div>
          <p className="mt-1 text-xs text-muted-foreground">
            Kubernetes clusters TimeOps deploys applications to: k3s from a server, or imported from
            a kubeconfig.
          </p>
        </div>
        <DropdownMenu>
          <DropdownMenuTrigger render={<Button />}>
            <Plus data-icon="inline-start" />
            Add cluster
            <ChevronDown data-icon="inline-end" />
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end">
            <DropdownMenuItem onClick={() => setAddOpen(true)}>
              <Server />
              From server
            </DropdownMenuItem>
            <DropdownMenuItem onClick={() => setImportOpen(true)}>
              <FileKey />
              Import kubeconfig
            </DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
      </div>

      {error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}

      <DataListCard>
        <Table className="text-xs" containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow className="bg-muted/50 text-[11px] hover:bg-muted/50">
              <TableHead className="px-4">Cluster</TableHead>
              <TableHead className="px-4">Version</TableHead>
              <TableHead className="px-4">Nodes</TableHead>
              <TableHead className="px-4">Applications</TableHead>
              <TableHead className="px-4">Status</TableHead>
              <TableHead className="px-4">Last checked</TableHead>
              <TableHead className="px-4 text-right">Actions</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              Array.from({ length: SKELETON_ROWS }).map((_, i) => (
                <TableRow key={i} className="animate-pulse">
                  {Array.from({ length: COLUMNS }).map((__, j) => (
                    <TableCell key={j} className="px-4 py-3.5">
                      <div className="h-4 w-20 rounded-md bg-muted" />
                    </TableCell>
                  ))}
                </TableRow>
              ))
            ) : !clusters || clusters.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Boxes className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No clusters yet</p>
                    <p className="text-xs">
                      Install k3s on a server (k3s profile), then add it here as a cluster.
                    </p>
                    <div className="flex justify-center gap-2">
                      <Button onClick={() => setAddOpen(true)}>From server</Button>
                      <Button variant="outline" onClick={() => setImportOpen(true)}>
                        Import kubeconfig
                      </Button>
                    </div>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              clusters.map((cluster) => (
                <TableRow
                  key={cluster.id}
                  className="cursor-pointer"
                  onClick={() =>
                    void navigate({ to: "/clusters/$clusterId", params: { clusterId: cluster.id } })
                  }
                >
                  <TableCell className="px-4 py-3">
                    <div className="flex items-center gap-2">
                      <p className="font-semibold">{cluster.name}</p>
                      <ClusterSourceBadges cluster={cluster} />
                    </div>
                    <p className="font-mono text-[11px] text-muted-foreground">
                      {cluster.source === "kubeconfig"
                        ? cluster.apiServer
                        : cluster.nodes.map((n) => n.serverName ?? n.serverId).join(", ")}
                    </p>
                  </TableCell>
                  <TableCell className="px-4 font-mono">{cluster.kubeVersion ?? "—"}</TableCell>
                  <TableCell className="px-4">{cluster.nodeCount}</TableCell>
                  <TableCell className="px-4">{cluster.applicationCount}</TableCell>
                  <TableCell className="px-4">
                    <ClusterStatusBadge status={cluster.status} />
                    {cluster.statusReason && (
                      <p
                        className="mt-1 max-w-64 truncate text-[11px] text-muted-foreground"
                        title={cluster.statusReason}
                      >
                        {cluster.statusReason}
                      </p>
                    )}
                  </TableCell>
                  <TableCell className="px-4 text-muted-foreground">
                    {cluster.lastCheckedAt ? formatAgo(cluster.lastCheckedAt) : "never"}
                  </TableCell>
                  <TableCell className="px-4 text-right" onClick={(e) => e.stopPropagation()}>
                    <DropdownMenu>
                      <DropdownMenuTrigger
                        render={<Button variant="ghost" size="icon-sm" aria-label="Actions" />}
                      >
                        <Icon name="more" />
                      </DropdownMenuTrigger>
                      <DropdownMenuContent align="end">
                        <DropdownMenuItem
                          disabled={test.isPending}
                          onClick={() => runTest(cluster)}
                        >
                          <Plug />
                          Test connection
                        </DropdownMenuItem>
                        {cluster.source === "kubeconfig" && (
                          <DropdownMenuItem onClick={() => setReplaceFor(cluster)}>
                            <KeyRound />
                            Replace kubeconfig
                          </DropdownMenuItem>
                        )}
                        <DropdownMenuItem
                          variant="destructive"
                          onClick={() => setToDelete(cluster)}
                        >
                          <Trash2 />
                          Delete
                        </DropdownMenuItem>
                      </DropdownMenuContent>
                    </DropdownMenu>
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <AddClusterDialog open={addOpen} onOpenChange={setAddOpen} workspaceId={workspaceId} />
      <KubeconfigDialog open={importOpen} onOpenChange={setImportOpen} workspaceId={workspaceId} />
      <KubeconfigDialog
        key={replaceFor?.id ?? "none"}
        open={Boolean(replaceFor)}
        onOpenChange={(next) => !next && setReplaceFor(null)}
        workspaceId={workspaceId}
        cluster={replaceFor ?? undefined}
      />
      <ConfirmDialog
        open={Boolean(toDelete)}
        onOpenChange={(next) => !next && setToDelete(null)}
        destructive
        title={`Delete cluster ${toDelete?.name ?? ""}`}
        subtitle="TimeOps stops managing this cluster."
        description="Nothing in the cluster changes: everything running on it stays. An imported cluster's stored kubeconfig is deleted. A cluster with applications cannot be deleted."
        confirmLabel="Delete cluster"
        pendingLabel="Deleting…"
        confirmText={toDelete?.name}
        isPending={remove.isPending}
        onConfirm={() =>
          toDelete &&
          remove.mutate(toDelete.id, {
            onSuccess: () => {
              toast.success(`Cluster ${toDelete.name} deleted`)
              setToDelete(null)
            },
          })
        }
      />
    </ListPage>
  )
}
