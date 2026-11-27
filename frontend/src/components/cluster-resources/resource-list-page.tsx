import { useMemo, useState } from "react"
import { Link, useParams, useSearch } from "@tanstack/react-router"
import type { LucideIcon } from "lucide-react"

import type { ResourceKind, ResourceSummaries } from "@/@types/models"
import {
  BulkDeleteResourcesDialog,
  DeleteResourceDialog,
} from "@/components/cluster-resources/resource-dialogs"
import { NamespaceFilter } from "@/components/cluster-resources/namespace-filter"
import { YamlDialog } from "@/components/cluster-resources/yaml-dialog"
import {
  DataListCard,
  ListPage,
  SortableHead,
  type SortState,
  TablePagination,
} from "@/components/shared/data-list"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { type Tone, ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Input } from "@/components/ui/input"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetResourceList } from "@/hooks/api/use-cluster-resource"
import { useRowSelection } from "@/hooks/use-row-selection"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { KIND_INFO, formatAge } from "@/lib/cluster-resource"
import { DEFAULT_PAGE_SIZE, STICKY_HEADER } from "@/lib/data-list"
import { cn } from "@/lib/utils"
import { useUiStore } from "@/store/ui"

export type ResourceColumn<T> = {
  id: string
  header: string
  cell: (item: T) => React.ReactNode
  /** Makes the column sortable. */
  sort?: (item: T) => string | number
  className?: string
}

type Props<K extends ResourceKind> = {
  kind: K
  title: string
  description: string
  icon: LucideIcon
  columns: ResourceColumn<ResourceSummaries[K]>[]
  /** Tone of the name cell's icon tile (the reference colours it by health). */
  tone?: (item: ResourceSummaries[K]) => Tone
  /** A second line under the name (e.g. a failure reason). */
  subline?: (item: ResourceSummaries[K]) => React.ReactNode
  /** Extra text the search box matches (labels, images, …). */
  searchText?: (item: ResourceSummaries[K]) => string
  /** Quick filter applied before search (e.g. pod status tabs), rendered by `filters`. */
  filter?: (item: ResourceSummaries[K]) => boolean
  filters?: (items: ResourceSummaries[K][]) => React.ReactNode
  /** Actions before YAML and delete (logs, scale, restart). */
  rowActions?: (item: ResourceSummaries[K]) => React.ReactNode
  defaultSort?: SortState<string>
  /** No age column (events show "last seen" instead). */
  hideAge?: boolean
  /** Shown when usage columns exist and metrics-server did not answer. */
  metricsNote?: boolean
}

const SKELETON_ROWS = 6

/** Stable row identity (uid; a recreated object is another row). */
const rowKey = (item: { meta: { uid: string; name: string; namespace: string | null } }) =>
  item.meta.uid || `${item.meta.namespace}/${item.meta.name}`

/** Row icon tile (PodLens): primary while healthy, a state colour only when something needs attention. */
const iconTone: Record<Tone, string> = {
  success: "bg-primary-soft text-primary-text",
  warning: "bg-warning/10 text-warning",
  danger: "bg-destructive/10 text-destructive",
  info: "bg-primary-soft text-primary-text",
  muted: "bg-muted text-muted-foreground",
}

/**
 * A cluster resource page (KubeLens reference views): title with count, search, namespace filter, Live toggle,
 * table with name / namespace / kind columns / age / actions, and paging. The Api returns the whole list (the
 * Kubernetes API cannot search or sort), so search, sort and paging happen here.
 */
export function ResourceListPage<K extends ResourceKind>({
  kind,
  title,
  description,
  icon: KindIcon,
  columns,
  tone,
  subline,
  searchText,
  filter,
  filters,
  rowActions,
  defaultSort = { sortBy: "name" },
  hideAge = false,
  metricsNote = false,
}: Props<K>) {
  const workspaceId = useWorkspaceId()
  const { clusterId } = useParams({ strict: false }) as { clusterId: string }
  const { ns } = useSearch({ strict: false }) as { ns?: string }
  const info = KIND_INFO[kind]
  const namespace = info.namespaced ? ns : undefined
  const { data, isLoading, error, isFetching, refetch } = useGetResourceList(
    workspaceId,
    clusterId,
    kind,
    namespace
  )
  const live = useUiStore((s) => s.livePolling)
  const setLive = useUiStore((s) => s.setLivePolling)

  const [search, setSearch] = useState("")
  const [sort, setSort] = useState<SortState<string>>(defaultSort)
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState<number>(DEFAULT_PAGE_SIZE)
  const [yamlOf, setYamlOf] = useState<ResourceSummaries[K] | null>(null)
  const [deleting, setDeleting] = useState<ResourceSummaries[K] | null>(null)
  const [bulkDeleting, setBulkDeleting] = useState<ResourceSummaries[K][]>([])

  const all = useMemo(() => data?.items ?? [], [data])
  const sortValue = useMemo(() => {
    const builtIn: Record<string, (item: ResourceSummaries[K]) => string | number> = {
      name: (i) => i.meta.name,
      namespace: (i) => i.meta.namespace ?? "",
      age: (i) => (i.meta.createdAt ? -new Date(i.meta.createdAt).getTime() : 0),
    }
    for (const column of columns) if (column.sort) builtIn[column.id] = column.sort
    return builtIn
  }, [columns])

  const visible = useMemo(() => {
    const query = search.trim().toLowerCase()
    const matched = all.filter(
      (item) =>
        (!filter || filter(item)) &&
        (query === "" ||
          `${item.meta.name} ${item.meta.namespace ?? ""} ${searchText?.(item) ?? ""}`
            .toLowerCase()
            .includes(query))
    )
    const by = sort.sortBy ? sortValue[sort.sortBy] : undefined
    if (!by) return matched
    const direction = sort.sortDesc ? -1 : 1
    return [...matched].sort((a, b) => {
      const x = by(a)
      const y = by(b)
      return (
        (typeof x === "number" && typeof y === "number"
          ? x - y
          : String(x).localeCompare(String(y))) * direction
      )
    })
  }, [all, filter, search, searchText, sort, sortValue])

  const pages = Math.max(1, Math.ceil(visible.length / pageSize))
  const currentPage = Math.min(page, pages)
  const rows = visible.slice((currentPage - 1) * pageSize, currentPage * pageSize)
  const selectable = info.delete
  const columnCount =
    columns.length + 3 + (info.namespaced ? 1 : 0) - (hideAge ? 1 : 0) + (selectable ? 1 : 0)
  const noun = title.toLowerCase()
  // Selection covers the rows on screen only (useRowSelection drops rows that leave the page or the filter).
  const selection = useRowSelection(rows.map(rowKey))
  const selectedRows = rows.filter((item) => selection.isSelected(rowKey(item)))

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col justify-between gap-3 sm:flex-row sm:items-center">
        <div>
          <div className="flex items-center gap-2">
            <KindIcon className="size-6 text-primary" />
            <h1 className="text-page-title">
              {title} ({data ? visible.length : "…"})
            </h1>
          </div>
          <p className="mt-1 text-xs text-muted-foreground">{description}</p>
        </div>
        <div className="flex items-center gap-2">
          {filters?.(all)}
          <Button
            variant="outline"
            size="sm"
            onClick={() => setLive(!live)}
            aria-pressed={live}
            title={
              live
                ? "Refreshing every 5 seconds. Click to pause."
                : "Paused. Click to refresh every 5 seconds."
            }
            className={cn(live && "border-success/30 bg-success/10 text-success")}
          >
            <Icon name={live ? "pause" : "play"} data-icon="inline-start" />
            {live ? "Live" : "Paused"}
          </Button>
          <IconButton
            icon="refresh"
            label="Refresh now"
            variant="outline"
            spin={isFetching}
            onClick={() => void refetch()}
          />
        </div>
      </div>

      <div className="flex shrink-0 flex-col items-stretch justify-between gap-3 sm:flex-row sm:items-center">
        <div className="flex flex-1 items-center gap-2">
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
              placeholder={`Filter ${noun} by name${info.namespaced ? ", namespace" : ""}…`}
              className="pl-9 text-xs"
              aria-label={`Filter ${noun}`}
            />
          </div>
          {info.namespaced && <NamespaceFilter clusterId={clusterId} />}
        </div>
        {selectedRows.length > 0 ? (
          <div className="flex items-center gap-2.5">
            <span className="text-xs text-muted-foreground">{selectedRows.length} selected</span>
            <Button variant="ghost" size="sm" onClick={selection.clear}>
              Clear
            </Button>
            <Button
              variant="destructive"
              size="sm"
              onClick={() =>
                selectedRows.length === 1
                  ? setDeleting(selectedRows[0])
                  : setBulkDeleting(selectedRows)
              }
            >
              <Icon name="delete" data-icon="inline-start" />
              Delete ({selectedRows.length})
            </Button>
          </div>
        ) : (
          <div className="font-mono text-xs text-muted-foreground">
            Showing <span className="font-bold text-primary">{visible.length}</span> of {all.length}{" "}
            {noun}
          </div>
        )}
      </div>

      {error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}
      {data?.truncated && (
        <div className="shrink-0 rounded-lg border border-warning/30 bg-warning/10 p-3 text-xs text-warning">
          The cluster has more {noun} than TimeOps lists at once ({all.length} shown). Pick a
          namespace to see the rest.
        </div>
      )}
      {metricsNote && data && !data.metricsAvailable && (
        <div className="shrink-0 text-xs text-muted-foreground">
          CPU and memory usage need metrics-server in the cluster (k3s ships it); it did not answer.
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
            noun={noun}
          />
        }
      >
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              {selectable && (
                <TableHead className="w-10 pr-0">
                  <Checkbox
                    checked={selection.allSelected}
                    indeterminate={selection.someSelected}
                    disabled={rows.length === 0}
                    onCheckedChange={(checked) => selection.toggleAll(checked)}
                    aria-label={`Select all ${noun} on this page`}
                  />
                </TableHead>
              )}
              <SortableHead field="name" sort={sort} onSort={setSort} className="px-4">
                Name
              </SortableHead>
              {info.namespaced && (
                <SortableHead field="namespace" sort={sort} onSort={setSort} className="px-3">
                  Namespace
                </SortableHead>
              )}
              {columns.map((column) =>
                column.sort ? (
                  <SortableHead
                    key={column.id}
                    field={column.id}
                    sort={sort}
                    onSort={setSort}
                    className={cn("px-3", column.className)}
                  >
                    {column.header}
                  </SortableHead>
                ) : (
                  <TableHead key={column.id} className={cn("px-3", column.className)}>
                    {column.header}
                  </TableHead>
                )
              )}
              {!hideAge && (
                <SortableHead field="age" sort={sort} onSort={setSort} className="px-3">
                  Age
                </SortableHead>
              )}
              <TableHead className="px-4 text-right">Actions</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              Array.from({ length: SKELETON_ROWS }).map((_, i) => (
                <TableRow key={i} className="animate-pulse">
                  {Array.from({ length: columnCount }).map((__, j) => (
                    <TableCell key={j} className="px-4 py-3.5">
                      <div className="h-4 w-20 rounded-md bg-muted" />
                    </TableCell>
                  ))}
                </TableRow>
              ))
            ) : rows.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell
                  colSpan={columnCount}
                  className="py-12 text-center text-muted-foreground"
                >
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <KindIcon className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">
                      {all.length === 0 ? `No ${noun}` : `No ${noun} match the filter`}
                    </p>
                    {all.length === 0 && namespace && (
                      <p className="text-xs">
                        Nothing in namespace {namespace}. Pick another namespace or all of them.
                      </p>
                    )}
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              rows.map((item) => (
                <TableRow
                  key={rowKey(item)}
                  className="group"
                  data-state={selection.isSelected(rowKey(item)) ? "selected" : undefined}
                >
                  {selectable && (
                    <TableCell className="w-10 pr-0">
                      <Checkbox
                        checked={selection.isSelected(rowKey(item))}
                        onCheckedChange={(checked) => selection.toggle(rowKey(item), checked)}
                        aria-label={`Select ${item.meta.name}`}
                      />
                    </TableCell>
                  )}
                  <TableCell className="px-4 py-3">
                    <div className="flex items-center gap-2.5">
                      <div
                        className={cn(
                          "flex size-7 shrink-0 items-center justify-center rounded-lg",
                          iconTone[tone?.(item) ?? "info"]
                        )}
                      >
                        <KindIcon className="size-3.5" />
                      </div>
                      <div className="min-w-0">
                        <div className="flex items-center gap-1.5">
                          <span className="truncate font-semibold tracking-tight group-hover:text-primary">
                            {item.meta.name}
                          </span>
                          {item.meta.appId && (
                            <Link
                              to="/applications/$appId"
                              params={{ appId: item.meta.appId }}
                              title="Deployed by a TimeOps application"
                            >
                              <ToneBadge tone="info" className="h-5 px-1.5 text-xs">
                                app
                              </ToneBadge>
                            </Link>
                          )}
                        </div>
                        {subline?.(item)}
                      </div>
                    </div>
                  </TableCell>
                  {info.namespaced && (
                    <TableCell className="px-3 font-mono text-xs text-subtle-foreground">
                      {item.meta.namespace}
                    </TableCell>
                  )}
                  {columns.map((column) => (
                    <TableCell key={column.id} className={cn("px-3", column.className)}>
                      {column.cell(item)}
                    </TableCell>
                  ))}
                  {!hideAge && (
                    <TableCell className="px-3 font-mono text-muted-foreground">
                      {formatAge(item.meta.createdAt)}
                    </TableCell>
                  )}
                  <TableCell className="px-4 text-right">
                    <div className="flex justify-end gap-1">
                      {rowActions?.(item)}
                      {/* Pencil = edit; read-only kinds only view their YAML. */}
                      <IconButton
                        icon={info.edit ? "edit" : "viewYaml"}
                        label={`${info.edit ? "Edit" : "View"} YAML of ${item.meta.name}`}
                        onClick={() => setYamlOf(item)}
                      />
                      {info.delete && (
                        <IconButton
                          icon="delete"
                          label={`Delete ${item.meta.name}`}
                          tone="danger"
                          onClick={() => setDeleting(item)}
                        />
                      )}
                    </div>
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <YamlDialog
        clusterId={clusterId}
        kind={kind}
        target={yamlOf ? { name: yamlOf.meta.name, namespace: yamlOf.meta.namespace } : null}
        onOpenChange={(open) => !open && setYamlOf(null)}
      />
      <DeleteResourceDialog
        clusterId={clusterId}
        kind={kind}
        target={deleting?.meta ?? null}
        onOpenChange={(open) => !open && setDeleting(null)}
        onDeleted={selection.clear}
      />
      <BulkDeleteResourcesDialog
        clusterId={clusterId}
        kind={kind}
        noun={noun}
        targets={bulkDeleting.map((item) => item.meta)}
        onOpenChange={(open) => !open && setBulkDeleting([])}
        onDone={selection.clear}
      />
    </ListPage>
  )
}
