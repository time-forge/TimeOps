import { useState } from "react"

import type { DockerVolume } from "@/@types/models"
import { DockerVolumeBackupDialog } from "@/components/docker/docker-volume-backup-dialog"
import { ManagedByBadge } from "@/components/docker/managed-by-badge"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { Skeleton } from "@/components/ui/skeleton"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useDeleteDockerVolume, useGetDockerVolumes } from "@/hooks/api/use-docker"
import { useCopy } from "@/hooks/use-copy"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { managedByLabel } from "@/lib/docker-host"
import { formatAgo, formatBytes } from "@/lib/format"

/**
 * Volumes read from the host on open and on Refresh (no polling: an SSH session per read): a Docker app's (its compose
 * `project`: named volumes, kept ones too after an uninstall, and its containers' bind mounts) or, without `project`,
 * every volume of the host with a Managed by column. Sizes are measured on demand. A volume is deleted (type-to-confirm)
 * when the Api says it can be: no container uses it and it is not TimeOps' own.
 */
export function DockerVolumesTab({
  workspaceId,
  hostId,
  hostName,
  project,
}: {
  workspaceId: string
  hostId: string
  hostName: string | null
  /** An app's compose project; none = every volume of the host. */
  project?: string
}) {
  const hostWide = project === undefined
  const [sizes, setSizes] = useState(false)
  const { data, isLoading, isFetching, error, refetch } = useGetDockerVolumes(
    workspaceId,
    hostId,
    project,
    sizes
  )
  const [deleting, setDeleting] = useState<DockerVolume | null>(null)
  const [backup, setBackup] = useState<string | null>(null)
  const [deleteError, setDeleteError] = useState<string | null>(null)
  const remove = useDeleteDockerVolume(workspaceId, { meta: { skipErrorToast: true } })
  const { copy } = useCopy()

  const confirmDelete = () => {
    if (!deleting) return
    setDeleteError(null)
    remove.mutate(
      { hostId, name: deleting.name },
      {
        onSuccess: () => setDeleting(null),
        onError: (e) => {
          setDeleting(null)
          setDeleteError(getErrorMessage(e))
        },
      }
    )
  }

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <p className="text-xs text-muted-foreground">
          {hostWide ? (
            <>Every volume of </>
          ) : (
            <>
              Volumes of project <span className="font-mono text-subtle-foreground">{project}</span>{" "}
              on{" "}
            </>
          )}
          <span className="font-mono text-subtle-foreground">{hostName ?? "—"}</span>, read from the
          host. They are kept when an app is uninstalled; an app created again with the same name
          uses them again.
        </p>
        <div className="flex items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            disabled={isFetching || sizes}
            onClick={() => setSizes(true)}
          >
            <Icon name="show" data-icon="inline-start" />
            {sizes && isFetching ? "Measuring…" : "Show sizes"}
          </Button>
          <Button variant="outline" size="sm" disabled={isFetching} onClick={() => void refetch()}>
            <Icon
              name="refresh"
              data-icon="inline-start"
              className={isFetching ? "animate-spin" : undefined}
            />
            {isFetching ? "Reading the host…" : "Refresh"}
          </Button>
        </div>
      </div>

      {error && (
        <ErrorBanner
          tone="warning"
          title="Docker host unreachable"
          code={getErrorCode(error) ?? null}
          message={getErrorMessage(error)}
          action={
            <Button variant="outline" size="sm" onClick={() => void refetch()}>
              Retry
            </Button>
          }
        />
      )}
      {deleteError && <ErrorBanner title="The volume was not deleted" message={deleteError} />}

      <div className="overflow-hidden rounded-xl border bg-card">
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead className="px-4">Volume</TableHead>
              {hostWide && <TableHead className="px-4">Managed by</TableHead>}
              <TableHead className="px-4">Service</TableHead>
              <TableHead className="px-4">Path in the container</TableHead>
              <TableHead className="px-4 text-right">Size</TableHead>
              <TableHead className="px-4">Created</TableHead>
              <TableHead className="w-24 px-2">
                <span className="sr-only">Actions</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={hostWide ? 7 : 6} className="px-4 py-3">
                  <Skeleton className="h-5 w-full" />
                </TableCell>
              </TableRow>
            ) : !data || data.volumes.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell
                  colSpan={hostWide ? 7 : 6}
                  className="px-4 py-8 text-center text-sm text-muted-foreground"
                >
                  {error
                    ? "Volumes could not be read."
                    : "No volumes. Volumes appear after the first apply."}
                </TableCell>
              </TableRow>
            ) : (
              data.volumes.map((v) => (
                <TableRow key={v.name}>
                  <TableCell className="px-4 py-3">
                    <div className="flex items-center gap-1">
                      <span className="font-mono text-sm">{v.name}</span>
                      <IconButton
                        icon="copy"
                        label={`Copy ${v.name}`}
                        size="xs"
                        onClick={() => copy(v.name)}
                      />
                    </div>
                    {v.mountpoint && (
                      <div
                        className="max-w-md truncate font-mono text-xs text-muted-foreground"
                        title="Docker's storage on the host (root only)"
                      >
                        {v.mountpoint}
                      </div>
                    )}
                  </TableCell>
                  {hostWide && (
                    <TableCell className="px-4 py-3">
                      <ManagedByBadge owner={v.managedBy} />
                    </TableCell>
                  )}
                  {v.mounts.length === 0 ? (
                    <>
                      <TableCell className="px-4 py-3">
                        <ToneBadge tone="muted">Not mounted</ToneBadge>
                      </TableCell>
                      <TableCell className="px-4 py-3 text-xs text-muted-foreground">
                        {v.volume ? (
                          <>
                            compose volume <span className="font-mono">{v.volume}</span>
                          </>
                        ) : (
                          "—"
                        )}
                      </TableCell>
                    </>
                  ) : (
                    <>
                      <TableCell className="px-4 py-3">
                        <div className="space-y-1">
                          {v.mounts.map((m) => (
                            <div
                              key={`${m.container}:${m.destination}`}
                              className="flex h-6 items-center"
                            >
                              <ToneBadge tone="info">{m.service || m.container}</ToneBadge>
                            </div>
                          ))}
                        </div>
                      </TableCell>
                      <TableCell className="px-4 py-3">
                        <div className="space-y-1">
                          {v.mounts.map((m) => (
                            <div
                              key={`${m.container}:${m.destination}`}
                              className="flex h-6 items-center gap-2"
                            >
                              <span className="font-mono text-xs">{m.destination}</span>
                              {m.readOnly && <ToneBadge tone="muted">read-only</ToneBadge>}
                            </div>
                          ))}
                        </div>
                      </TableCell>
                    </>
                  )}
                  <TableCell className="px-4 py-3 text-right text-xs whitespace-nowrap tabular-nums">
                    {v.sizeBytes != null ? formatBytes(v.sizeBytes) : "—"}
                  </TableCell>
                  <TableCell className="px-4 py-3 text-xs whitespace-nowrap text-muted-foreground">
                    {v.createdAt ? formatAgo(v.createdAt) : "—"}
                  </TableCell>
                  <TableCell className="px-2 py-2 text-right">
                    <DropdownMenu>
                      <DropdownMenuTrigger
                        render={
                          <Button
                            variant="ghost"
                            size="icon-sm"
                            aria-label={`Actions for ${v.name}`}
                          />
                        }
                      >
                        <Icon name="more" />
                      </DropdownMenuTrigger>
                      <DropdownMenuContent align="end" className="w-64">
                        <DropdownMenuItem onClick={() => setBackup(v.name)}>
                          <Icon name="backup" />
                          Backup…
                        </DropdownMenuItem>
                        <DropdownMenuItem
                          variant="destructive"
                          disabled={!v.deletable || remove.isPending}
                          onClick={() => setDeleting(v)}
                          className="items-start"
                        >
                          <Icon name="delete" className="mt-0.5" />
                          <span className="flex flex-col">
                            Delete
                            {!v.deletable && (
                              <span className="text-xs text-muted-foreground">
                                {v.mounts.length > 0
                                  ? "In use: uninstall the app first"
                                  : "TimeOps itself: its database"}
                              </span>
                            )}
                          </span>
                        </DropdownMenuItem>
                      </DropdownMenuContent>
                    </DropdownMenu>
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </div>

      {data && data.binds.length > 0 && (
        <div className="space-y-2">
          <h3 className="text-sm font-medium">Bind mounts</h3>
          <p className="text-xs text-muted-foreground">
            Directories or files of the host mounted into a container. TimeOps never deletes them.
          </p>
          <div className="overflow-hidden rounded-xl border bg-card">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead className="px-4">Service</TableHead>
                  <TableHead className="px-4">Host path</TableHead>
                  <TableHead className="px-4">Container path</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {data.binds.map((b) => (
                  <TableRow key={`${b.container}:${b.destination}`}>
                    <TableCell className="px-4 py-3 text-sm">{b.service}</TableCell>
                    <TableCell className="px-4 py-3">
                      <div className="flex items-center gap-1">
                        <span className="font-mono text-xs">{b.source}</span>
                        <IconButton
                          icon="copy"
                          label={`Copy ${b.source}`}
                          size="xs"
                          onClick={() => copy(b.source)}
                        />
                      </div>
                    </TableCell>
                    <TableCell className="px-4 py-3 font-mono text-xs">
                      {b.destination}
                      {b.readOnly && (
                        <ToneBadge tone="muted" className="ml-2">
                          read-only
                        </ToneBadge>
                      )}
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </div>
        </div>
      )}

      <DockerVolumeBackupDialog
        volume={backup}
        hostName={hostName}
        onOpenChange={(open) => !open && setBackup(null)}
      />
      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        onConfirm={confirmDelete}
        title={`Delete volume ${deleting?.name ?? ""}`}
        description={[
          "Its data is deleted from the host and cannot be recovered. Back it up first if you may need it.",
          deleting && deleting.managedBy.kind !== "none"
            ? `It belongs to ${managedByLabel(deleting.managedBy)}.`
            : null,
        ]
          .filter(Boolean)
          .join(" ")}
        confirmLabel="Delete volume"
        pendingLabel="Deleting…"
        isPending={remove.isPending}
        destructive
        confirmText={deleting?.name}
      />
    </div>
  )
}
