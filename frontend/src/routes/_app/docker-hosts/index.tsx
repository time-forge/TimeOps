import { useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { Container, Plus } from "lucide-react"

import type { DockerHost } from "@/@types/models"
import { AddDockerHostDialog } from "@/components/docker/add-docker-host-dialog"
import { DockerProxyCell } from "@/components/docker/docker-proxy"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { IconButton } from "@/components/shared/icon-button"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useCheckDockerHost,
  useDeleteDockerHost,
  useGetDockerHostList,
} from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"
import { PageHeader, PageCount } from "@/components/shared/page-header"

export const Route = createFileRoute("/_app/docker-hosts/")({
  component: DockerHostsPage,
})

const COLUMNS = 7

function DockerHostsPage() {
  const workspaceId = useWorkspaceId()
  const { data, isLoading, error } = useGetDockerHostList(workspaceId)
  const check = useCheckDockerHost(workspaceId)
  const remove = useDeleteDockerHost(workspaceId)
  const [adding, setAdding] = useState(false)
  const [deleting, setDeleting] = useState<DockerHost | null>(null)
  const hosts = data ?? []

  return (
    <ListPage>
      <PageHeader
        divider={false}
        title="Docker hosts"
        meta={<PageCount>{data ? `${hosts.length} hosts` : "…"}</PageCount>}
        description="Servers running Docker. TimeOps deploys Docker applications to them over SSH, with no agent on the server."
        actions={
          <Button onClick={() => setAdding(true)}>
            <Plus data-icon="inline-start" />
            Add Docker host
          </Button>
        }
      />

      {error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}

      <DataListCard>
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <TableHead className="px-4">Docker host</TableHead>
              <TableHead className="px-4">Server</TableHead>
              <TableHead className="px-4">Docker</TableHead>
              <TableHead className="px-4">Proxy</TableHead>
              <TableHead className="px-4">Last check</TableHead>
              <TableHead className="px-4 text-right">Applications</TableHead>
              <TableHead className="px-4 text-right" />
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              <TableRow className="animate-pulse">
                {Array.from({ length: COLUMNS }).map((_, j) => (
                  <TableCell key={j} className="px-4 py-3.5">
                    <div className="h-4 w-20 rounded-md bg-muted" />
                  </TableCell>
                ))}
              </TableRow>
            ) : hosts.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Container className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No Docker hosts yet</p>
                    <p className="text-xs">
                      Add a server with Docker installed (the{" "}
                      <span className="font-mono">docker</span> provisioning profile installs it).
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              hosts.map((host) => (
                <TableRow key={host.id}>
                  <TableCell className="px-4 py-3 font-semibold">
                    <Link
                      to="/docker-hosts/$hostId/containers"
                      params={{ hostId: host.id }}
                      className="hover:text-primary hover:underline"
                      title="Containers, images and volumes of this host"
                    >
                      {host.name}
                    </Link>
                  </TableCell>
                  <TableCell className="px-4">
                    {host.serverName ?? "—"}
                    {host.serverHost && (
                      <span className="ml-1.5 font-mono text-subtle-foreground">
                        {host.serverHost}
                      </span>
                    )}
                  </TableCell>
                  <TableCell className="px-4 whitespace-normal">
                    {host.checkError ? (
                      <span className="text-destructive">{host.checkError}</span>
                    ) : host.dockerVersion ? (
                      <span className="flex flex-wrap items-center gap-1.5">
                        <ToneBadge tone="success">Docker {host.dockerVersion}</ToneBadge>
                        <ToneBadge tone="muted">Compose {host.composeVersion}</ToneBadge>
                        {host.usesSudo && <ToneBadge tone="warning">sudo</ToneBadge>}
                      </span>
                    ) : (
                      <span className="text-muted-foreground">not checked</span>
                    )}
                  </TableCell>
                  <TableCell className="px-4">
                    <DockerProxyCell workspaceId={workspaceId} host={host} />
                  </TableCell>
                  <TableCell className="px-4 text-muted-foreground">
                    {host.checkedAt ? formatAgo(host.checkedAt) : "never"}
                  </TableCell>
                  <TableCell className="px-4 text-right font-mono">
                    {host.applicationCount}
                  </TableCell>
                  <TableCell className="px-4 text-right">
                    <IconButton
                      icon="testConnection"
                      label={`Check ${host.name}`}
                      loading={check.isPending && check.variables === host.id}
                      onClick={() => check.mutate(host.id)}
                    />
                    <IconButton
                      icon="delete"
                      label={`Delete ${host.name}`}
                      tone="danger"
                      onClick={() => setDeleting(host)}
                    />
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <AddDockerHostDialog open={adding} onOpenChange={setAdding} workspaceId={workspaceId} />
      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        destructive
        title={`Delete ${deleting?.name ?? ""}`}
        description="Removes the Docker host from TimeOps. The server and anything running on it stay. A host with Docker applications cannot be deleted."
        confirmLabel="Delete"
        confirmText={deleting?.name}
        pendingLabel="Deleting…"
        isPending={remove.isPending}
        onConfirm={() =>
          deleting && remove.mutate(deleting.id, { onSuccess: () => setDeleting(null) })
        }
      />
    </ListPage>
  )
}
