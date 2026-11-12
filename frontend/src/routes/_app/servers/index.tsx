import { useEffect, useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { Edit2, ExternalLink, Plus, Search, Server, SquareTerminal, Trash2, X } from "lucide-react"
import { toast } from "sonner"
import { z } from "zod"

import type { ServerMetrics, ServerStatus, ServerSummary } from "@/@types/models"
import { Icon } from "@/components/shared/icons"
import { ConfirmDeleteDialog } from "@/components/servers/confirm-delete-dialog"
import { ServerDialog } from "@/components/servers/server-dialog"
import { ServerStatusBadge } from "@/components/servers/server-status-badge"
import { fullestFilesystem } from "@/components/servers/storage"
import { UsageBar } from "@/components/servers/usage-bar"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import {
  DataListCard,
  ListPage,
  SortableHead,
  TablePagination,
} from "@/components/shared/data-list"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useDeleteServer,
  useDeleteServers,
  useGetServerById,
  useGetServerList,
} from "@/hooks/api/use-server"
import { useDebouncedSearch } from "@/hooks/use-debounced"
import { useRowSelection } from "@/hooks/use-row-selection"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, MAX_PAGE, STICKY_HEADER, isPageSize } from "@/lib/data-list"
import { formatAgo, formatBytes, formatUptime, percent } from "@/lib/format"

const STATUSES = [
  "ready",
  "warning",
  "unreachable",
  "unverified",
] as const satisfies readonly ServerStatus[]
const STATUS_LABELS: Record<ServerStatus, string> = {
  ready: "Ready",
  warning: "Warning",
  unreachable: "Unreachable",
  unverified: "Unverified",
}
const ALL = "all"
/** `sortBy` values are response field names (the Api sorts by that property; a wrong one fails). */
const SORT_FIELDS = ["name", "host", "status", "createdAt"] as const
const statusItems = [
  { value: ALL, label: "All statuses" },
  ...STATUSES.map((status) => ({ value: status, label: STATUS_LABELS[status] })),
]

/**
 * Search, filter, sort and page live in the URL (`?q=&status=&sortBy=&sortDesc=&page=&pageSize=`): a shared link opens
 * the same view. The Api searches, filters, sorts and pages.
 */
const searchSchema = z.object({
  q: z.string().optional().catch(undefined),
  status: z.enum(STATUSES).optional().catch(undefined),
  page: z.coerce.number().int().min(1).max(MAX_PAGE).optional().catch(undefined),
  pageSize: z.coerce.number().int().refine(isPageSize).optional().catch(undefined),
  sortBy: z.enum(SORT_FIELDS).optional().catch(undefined),
  sortDesc: z.boolean().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/servers/")({
  validateSearch: searchSchema,
  component: ServersPage,
})

const DEFAULT_SSH_PORT = 22
const SKELETON_ROWS = 4
const COLUMNS = 10
/** Names listed in the bulk delete dialog; the rest are counted. */
const LISTED_NAMES = 8

function ServersPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const search = Route.useSearch()
  const pageSize = search.pageSize ?? DEFAULT_PAGE_SIZE
  const page = search.page ?? 1
  const { data, isLoading, error } = useGetServerList(workspaceId, {
    page,
    pageSize,
    status: search.status,
    search: search.q,
    sortBy: search.sortBy,
    sortDesc: search.sortDesc,
  })
  const deleteServer = useDeleteServer(workspaceId)
  const deleteServers = useDeleteServers(workspaceId)

  const [isAddOpen, setIsAddOpen] = useState(false)
  const [editId, setEditId] = useState<string | null>(null)
  const [toDelete, setToDelete] = useState<ServerSummary | null>(null)
  const [bulkOpen, setBulkOpen] = useState(false)
  const { data: editServer } = useGetServerById(workspaceId, editId ?? undefined)

  const visible = data?.items ?? []
  const selection = useRowSelection(visible.map((s) => s.id))
  const selectedServers = visible.filter((s) => selection.isSelected(s.id))
  const filtering = Boolean(search.q || search.status)
  const newestSample = visible
    .map((s) => s.metrics?.sampledAt)
    .filter((at): at is string => Boolean(at))
    .sort()
    .at(-1)

  /** Changing what is listed goes back to page 1. */
  const setSearch = (next: Partial<z.infer<typeof searchSchema>>, resetPage = true) =>
    void navigate({
      to: ".",
      search: (prev) => ({ ...prev, ...next, ...(resetPage ? { page: undefined } : {}) }),
      replace: true,
    })

  const [text, setText] = useDebouncedSearch(search.q, (q) => setSearch({ q }))
  // A page past the end (servers deleted, filter narrowed): show the last one.
  const pages = data ? Math.max(1, Math.ceil(data.total / pageSize)) : 1
  useEffect(() => {
    if (data && page > pages) setSearch({ page: pages }, false)
    // eslint-disable-next-line react-hooks/exhaustive-deps -- reacts to the loaded total only
  }, [data, page, pages])

  const open = (serverId: string) =>
    void navigate({ to: "/servers/$serverId", params: { serverId } })

  const confirmDelete = () => {
    if (!toDelete) return
    deleteServer.mutate(toDelete.id, {
      onSuccess: () => {
        toast.success(`Server ${toDelete.name} deleted`)
        setToDelete(null)
      },
    })
  }

  const confirmBulkDelete = () => {
    const ids = selection.selectedIds
    deleteServers.mutate(ids, {
      onSuccess: () => {
        toast.success(`${ids.length} servers deleted`)
        setBulkOpen(false)
        selection.clear()
      },
    })
  }

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <div className="flex items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">Servers</h1>
            <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-[11px] text-muted-foreground">
              {data && !filtering ? `${data.total} servers` : data ? `${data.total} matching` : "…"}
            </span>
            {newestSample && (
              <span className="ml-2 text-[11px] text-muted-foreground">
                updated {formatAgo(newestSample)}
              </span>
            )}
          </div>
          <p className="mt-1 text-xs text-muted-foreground">Machines TimeOps manages over SSH.</p>
        </div>
        <Button onClick={() => setIsAddOpen(true)}>
          <Plus data-icon="inline-start" />
          Add Server
        </Button>
      </div>

      <div className="flex shrink-0 flex-wrap items-center gap-2.5">
        <InputGroup className="w-full sm:w-72">
          <InputGroupAddon>
            <Search />
          </InputGroupAddon>
          <InputGroupInput
            placeholder="Search name or host..."
            value={text}
            onChange={(e) => setText(e.target.value)}
          />
        </InputGroup>
        <Select
          items={statusItems}
          value={search.status ?? ALL}
          onValueChange={(value) =>
            setSearch({
              status: value && value !== ALL ? (value as ServerStatus) : undefined,
            })
          }
        >
          <SelectTrigger className="w-48">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {statusItems.map((item) => (
              <SelectItem key={item.value} value={item.value}>
                {item.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        {filtering && (
          <Button variant="ghost" onClick={() => setSearch({ q: undefined, status: undefined })}>
            <X data-icon="inline-start" />
            Reset
          </Button>
        )}
        {selection.selectedIds.length > 0 && (
          <div className="ml-auto flex items-center gap-2.5">
            <span className="text-xs text-muted-foreground">
              {selection.selectedIds.length} selected
            </span>
            <Button variant="ghost" onClick={selection.clear}>
              Clear
            </Button>
            <Button
              variant="destructive"
              onClick={() =>
                selectedServers.length === 1 ? setToDelete(selectedServers[0]) : setBulkOpen(true)
              }
            >
              <Trash2 data-icon="inline-start" />
              Delete ({selection.selectedIds.length})
            </Button>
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

      <DataListCard
        footer={
          data &&
          (data.total > 0 || page > 1) && (
            <TablePagination
              page={page}
              pageSize={pageSize}
              total={data.total}
              noun="servers"
              onPageChange={(next) => setSearch({ page: next }, false)}
              onPageSizeChange={(size) => setSearch({ pageSize: size })}
            />
          )
        }
      >
        <Table className="text-xs" containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow className="bg-muted/50 text-[11px] hover:bg-muted/50">
              <TableHead className="w-10 pr-0 pl-4">
                <Checkbox
                  checked={selection.allSelected}
                  indeterminate={selection.someSelected}
                  disabled={visible.length === 0}
                  onCheckedChange={(checked) => selection.toggleAll(checked)}
                  aria-label="Select all servers on this page"
                />
              </TableHead>
              <SortableHead field="name" sort={search} onSort={setSearch} className="px-4">
                Server Name
              </SortableHead>
              <TableHead className="px-4">OS &amp; arch</TableHead>
              <SortableHead field="host" sort={search} onSort={setSearch} className="px-4">
                IP Address
              </SortableHead>
              <SortableHead field="status" sort={search} onSort={setSearch} className="px-4">
                Status
              </SortableHead>
              <TableHead className="px-4">CPU Utilization</TableHead>
              <TableHead className="px-4">Memory</TableHead>
              <TableHead className="px-4">Disk</TableHead>
              <TableHead className="px-4">Uptime</TableHead>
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
            ) : visible.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Server className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">
                      {filtering ? "No matching servers" : "No servers yet"}
                    </p>
                    <p className="text-xs">
                      {filtering
                        ? "No servers match your search or status filter."
                        : "Add your first Linux machine to manage it with TimeOps."}
                    </p>
                    {!filtering && <Button onClick={() => setIsAddOpen(true)}>Add server</Button>}
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              visible.map((server) => (
                <ServerRow
                  key={server.id}
                  server={server}
                  selected={selection.isSelected(server.id)}
                  onSelect={(checked) => selection.toggle(server.id, checked)}
                  onEdit={() => setEditId(server.id)}
                  onDelete={() => setToDelete(server)}
                  onView={() => open(server.id)}
                  onTerminal={() =>
                    navigate({ to: "/servers/$serverId/terminal", params: { serverId: server.id } })
                  }
                />
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <ServerDialog open={isAddOpen} onOpenChange={setIsAddOpen} workspaceId={workspaceId} />
      <ServerDialog
        open={Boolean(editId && editServer)}
        onOpenChange={(next) => !next && setEditId(null)}
        workspaceId={workspaceId}
        server={editServer}
      />
      <ConfirmDeleteDialog
        open={Boolean(toDelete)}
        onOpenChange={(next) => !next && setToDelete(null)}
        onConfirm={confirmDelete}
        serverName={toDelete?.name ?? ""}
        isDeleting={deleteServer.isPending}
      />
      <ConfirmDialog
        open={bulkOpen}
        onOpenChange={setBulkOpen}
        destructive
        title={`Delete ${selectedServers.length} servers`}
        subtitle="This action cannot be undone."
        description={
          <>
            TimeOps stops managing these servers and deletes their metrics history, and each
            credential no other server uses. Nothing is changed on the machines.
            <span className="mt-2 block font-mono text-foreground">
              {selectedServers
                .slice(0, LISTED_NAMES)
                .map((s) => s.name)
                .join(", ")}
              {selectedServers.length > LISTED_NAMES &&
                ` and ${selectedServers.length - LISTED_NAMES} more`}
            </span>
          </>
        }
        confirmText={`delete ${selectedServers.length} servers`}
        confirmLabel="Delete servers"
        pendingLabel="Deleting…"
        isPending={deleteServers.isPending}
        onConfirm={confirmBulkDelete}
      />
    </ListPage>
  )
}

function ServerRow({
  server,
  selected,
  onSelect,
  onView,
  onTerminal,
  onEdit,
  onDelete,
}: {
  server: ServerSummary
  selected: boolean
  onSelect: (checked: boolean) => void
  onView: () => void
  onTerminal: () => void
  onEdit: () => void
  onDelete: () => void
}) {
  const m = server.metrics
  const pending = (
    <span className="font-sans text-[11px] text-muted-foreground italic">metrics pending</span>
  )

  return (
    <TableRow className="group" data-state={selected ? "selected" : undefined}>
      <TableCell className="w-10 pr-0 pl-4">
        <Checkbox
          checked={selected}
          onCheckedChange={(checked) => onSelect(checked)}
          aria-label={`Select ${server.name}`}
        />
      </TableCell>
      <TableCell className="px-4 py-3">
        <div className="flex items-center gap-2.5">
          <Server className="size-4 shrink-0 text-primary" />
          <Link
            to="/servers/$serverId"
            params={{ serverId: server.id }}
            className="font-semibold transition-colors group-hover:text-primary hover:underline"
          >
            {server.name}
          </Link>
        </div>
      </TableCell>
      <TableCell className="px-4 py-3">
        {server.os ? (
          <div>
            <span className="font-medium">{server.os}</span>
            <span className="block font-mono text-[10px] text-muted-foreground">
              {server.arch ?? "—"}
            </span>
          </div>
        ) : (
          <span className="text-muted-foreground">—</span>
        )}
      </TableCell>
      <TableCell className="px-4 py-3 font-mono text-muted-foreground">
        {server.port === DEFAULT_SSH_PORT ? server.host : `${server.host}:${server.port}`}
      </TableCell>
      <TableCell className="px-4 py-3">
        <ServerStatusBadge status={server.status} statusReason={server.statusReason} />
      </TableCell>
      <TableCell className="px-4 py-3 font-mono">
        {m ? <UsageBar value={m.cpuPercent} /> : pending}
      </TableCell>
      <TableCell className="px-4 py-3 font-mono">
        {m ? <UsageBar value={percent(m.memoryUsedBytes, m.memoryTotalBytes)} /> : pending}
      </TableCell>
      <TableCell className="px-4 py-3 font-mono">
        {m ? <DiskCell metrics={m} /> : pending}
      </TableCell>
      <TableCell className="px-4 py-3 font-mono text-[11px] text-muted-foreground">
        {m ? formatUptime(m.uptimeSeconds) : "—"}
      </TableCell>
      <TableCell className="px-4 py-3 text-right">
        <DropdownMenu>
          <DropdownMenuTrigger
            render={
              <Button variant="ghost" size="icon-sm" aria-label={`Actions for ${server.name}`} />
            }
          >
            <Icon name="more" />
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end" className="w-32">
            <DropdownMenuItem onClick={onView}>
              <ExternalLink />
              View
            </DropdownMenuItem>
            <DropdownMenuItem onClick={onTerminal}>
              <SquareTerminal />
              Terminal
            </DropdownMenuItem>
            <DropdownMenuItem onClick={onEdit}>
              <Edit2 />
              Edit
            </DropdownMenuItem>
            <DropdownMenuItem variant="destructive" onClick={onDelete}>
              <Trash2 />
              Delete
            </DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
      </TableCell>
    </TableRow>
  )
}

/** The fullest filesystem (not only "/"): its mount point shows when it is not the root. */
function DiskCell({ metrics }: { metrics: ServerMetrics }) {
  const fs = fullestFilesystem(metrics)
  const others = metrics.filesystems.length - 1
  return (
    <Tooltip>
      <TooltipTrigger render={<div className="w-24 cursor-default" />}>
        <UsageBar value={percent(fs.usedBytes, fs.totalBytes)} className="w-full" />
        {fs.mountPoint !== "/" && (
          <span className="block truncate text-[10px] text-muted-foreground">{fs.mountPoint}</span>
        )}
      </TooltipTrigger>
      <TooltipContent className="font-mono">
        Fullest: {fs.mountPoint} · {formatBytes(fs.usedBytes)} of {formatBytes(fs.totalBytes)}
        {others > 0 && ` (+${others} more)`}
      </TooltipContent>
    </Tooltip>
  )
}
