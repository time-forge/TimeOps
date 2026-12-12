import { useMemo, useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { Layers } from "lucide-react"
import { toast } from "sonner"

import type { DockerImage } from "@/@types/models"
import { ImageLabels } from "@/components/docker/image-labels"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { DataListCard, ListPage, TablePagination } from "@/components/shared/data-list"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageCount, PageHeader } from "@/components/shared/page-header"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useDeleteDockerImage,
  useGetDockerHostList,
  useGetDockerImages,
  usePruneDockerImages,
} from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, STICKY_HEADER } from "@/lib/data-list"
import { formatAgo, formatBytes } from "@/lib/format"

export const Route = createFileRoute("/_app/docker-hosts/$hostId/images/")({
  component: DockerHostImagesPage,
})

/** `sha256:abc…` → the 12 characters Docker's CLI shows. */
const shortId = (id: string) => id.replace(/^sha256:/, "").slice(0, 12)

/**
 * Every image of the Docker host with the containers using it (an image opens its page: details and tags). Delete one no container uses, or remove every unused
 * image at once (the space they took is reported). Read on open and Refresh only: images change rarely.
 */
function DockerHostImagesPage() {
  const { hostId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const host = useGetDockerHostList(workspaceId).data?.find((h) => h.id === hostId)
  const { data, isLoading, isFetching, error, refetch } = useGetDockerImages(workspaceId, hostId)
  const remove = useDeleteDockerImage(workspaceId)
  const prune = usePruneDockerImages(workspaceId)
  const [search, setSearch] = useState("")
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState<number>(DEFAULT_PAGE_SIZE)
  const [deleting, setDeleting] = useState<DockerImage | null>(null)
  const [pruning, setPruning] = useState(false)

  const all = useMemo(() => data?.items ?? [], [data])
  const unused = all.filter((i) => i.containers.length === 0)
  const visible = useMemo(() => {
    const query = search.trim().toLowerCase()
    return all.filter(
      (i) =>
        !query ||
        `${i.tags.join(" ")} ${i.id} ${Object.entries(i.labels).flat().join(" ")}`
          .toLowerCase()
          .includes(query)
    )
  }, [all, search])
  const pageCount = Math.max(1, Math.ceil(visible.length / pageSize))
  const currentPage = Math.min(page, pageCount)
  const rows = visible.slice((currentPage - 1) * pageSize, currentPage * pageSize)

  return (
    <ListPage>
      <PageHeader
        divider={false}
        icon={<Layers className="size-6 text-primary" />}
        title="Images"
        meta={<PageCount>{data ? visible.length : "…"}</PageCount>}
        description={`Images on ${host?.name ?? "this host"}. An image is in use while a container (running or stopped) is made from it.`}
        actions={
          <>
            <Button
              variant="outline"
              size="sm"
              disabled={!data || unused.length === 0 || prune.isPending}
              onClick={() => setPruning(true)}
            >
              <Icon name="delete" data-icon="inline-start" />
              Remove unused images{data ? ` (${unused.length})` : ""}
            </Button>
            <IconButton
              icon="refresh"
              label="Refresh now"
              variant="outline"
              spin={isFetching}
              onClick={() => void refetch()}
            />
          </>
        }
      />

      <div className="flex shrink-0 items-center gap-2">
        <div className="relative w-full max-w-md">
          <Icon
            name="search"
            className="absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground"
          />
          <Input
            value={search}
            onChange={(e) => {
              setSearch(e.target.value)
              setPage(1)
            }}
            placeholder="Filter images by tag, id or label…"
            className="pl-9 text-xs"
            aria-label="Filter images"
          />
        </div>
      </div>

      {error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}

      <DataListCard
        footer={
          <TablePagination
            page={currentPage}
            pageSize={pageSize}
            total={visible.length}
            onPageChange={setPage}
            onPageSizeChange={(size) => {
              setPageSize(size)
              setPage(1)
            }}
            noun="images"
          />
        }
      >
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <TableHead>Image</TableHead>
              <TableHead>Id</TableHead>
              <TableHead className="text-right">Size</TableHead>
              <TableHead>Created</TableHead>
              <TableHead>Used by</TableHead>
              <TableHead>Labels</TableHead>
              <TableHead className="w-12">
                <span className="sr-only">Actions</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading ? (
              <LoadingSkeleton type="table" columns={7} actions twoLineName={false} />
            ) : rows.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={7} className="py-8 text-center text-sm text-muted-foreground">
                  {error ? "Images could not be read." : "No images."}
                </TableCell>
              </TableRow>
            ) : (
              rows.map((i) => (
                <TableRow key={i.id}>
                  <TableCell className="py-3">
                    <Link
                      to="/docker-hosts/$hostId/images/$imageId"
                      params={{ hostId, imageId: i.id }}
                      className="hover:underline"
                    >
                      {i.tags.length === 0 ? (
                        <ToneBadge tone="muted">untagged</ToneBadge>
                      ) : (
                        <div className="space-y-0.5">
                          {i.tags.map((t) => (
                            <div key={t} className="font-mono text-sm">
                              {t}
                            </div>
                          ))}
                        </div>
                      )}
                    </Link>
                  </TableCell>
                  <TableCell className="font-mono text-xs text-subtle-foreground" title={i.id}>
                    {shortId(i.id)}
                  </TableCell>
                  <TableCell className="text-right text-xs whitespace-nowrap tabular-nums">
                    {formatBytes(i.sizeBytes)}
                  </TableCell>
                  <TableCell className="text-xs whitespace-nowrap text-muted-foreground">
                    {i.createdAt ? formatAgo(i.createdAt) : "—"}
                  </TableCell>
                  <TableCell className="text-xs">
                    {i.containers.length === 0 ? (
                      <ToneBadge tone="muted">Unused</ToneBadge>
                    ) : (
                      <span className="font-mono text-subtle-foreground">
                        {i.containers.join(", ")}
                      </span>
                    )}
                  </TableCell>
                  <TableCell className="text-xs">
                    <ImageLabels labels={i.labels} workspaceId={workspaceId} />
                  </TableCell>
                  <TableCell className="text-right">
                    <IconButton
                      icon="delete"
                      tone="danger"
                      size="sm"
                      label={
                        i.containers.length > 0
                          ? "In use: delete its containers first"
                          : `Delete ${i.tags[0] ?? shortId(i.id)}`
                      }
                      disabled={i.containers.length > 0 || remove.isPending}
                      onClick={() => setDeleting(i)}
                    />
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        onConfirm={() =>
          deleting &&
          remove.mutate({ hostId, id: deleting.id }, { onSettled: () => setDeleting(null) })
        }
        title={`Delete image ${deleting ? (deleting.tags[0] ?? shortId(deleting.id)) : ""}`}
        description="Removes the image and every tag of it from the host. It is pulled again by the next apply that needs it."
        confirmLabel="Delete image"
        pendingLabel="Deleting…"
        isPending={remove.isPending}
        destructive
        confirmText={deleting ? (deleting.tags[0] ?? shortId(deleting.id)) : undefined}
      />
      <ConfirmDialog
        open={pruning}
        onOpenChange={setPruning}
        onConfirm={() =>
          prune.mutate(hostId, {
            onSuccess: (result) =>
              toast.success(
                `Removed ${result.deleted} image${result.deleted === 1 ? "" : "s"}, ${formatBytes(result.reclaimedBytes)} freed`
              ),
            onSettled: () => setPruning(false),
          })
        }
        title="Remove unused images"
        description={`Removes every image no container uses (${unused.length} listed now, tagged ones included). Apps pull what they need again on their next apply.`}
        confirmLabel="Remove unused images"
        pendingLabel="Removing…"
        isPending={prune.isPending}
        destructive
      />
    </ListPage>
  )
}
