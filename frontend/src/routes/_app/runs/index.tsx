import { useEffect, useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { ExternalLink, PlayCircle, Search, Square, Trash2, X } from "lucide-react"
import { toast } from "sonner"
import { z } from "zod"

import type { Run, RunStatus } from "@/@types/models"
import { Icon } from "@/components/shared/icons"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import {
  DataListCard,
  ListPage,
  SortableHead,
  TablePagination,
} from "@/components/shared/data-list"
import { RunStatusBadge, ToneBadge } from "@/components/shared/status"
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
  isActive,
  useCancelRun,
  useDeleteRun,
  useDeleteRuns,
  useGetRunList,
} from "@/hooks/api/use-run"
import { useDebouncedSearch } from "@/hooks/use-debounced"
import { useRowSelection } from "@/hooks/use-row-selection"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, MAX_PAGE, STICKY_HEADER, isPageSize } from "@/lib/data-list"
import { formatAgo, formatDuration, stepCountLabel } from "@/lib/format"

const STATUSES = [
  "queued",
  "running",
  "succeeded",
  "failed",
  "cancelled",
  "interrupted",
] as const satisfies readonly RunStatus[]
const MODES = ["plan", "apply"] as const
/** `sortBy` values are response field names (the Api sorts by that property); without one, newest first. */
const SORT_FIELDS = ["queuedAt", "profile", "serverName", "status"] as const
const ALL = "all"
const COLUMNS = 10
const SKELETON_ROWS = 6

const capitalize = (text: string) => text.charAt(0).toUpperCase() + text.slice(1)

/** Search, filters and page live in the URL (`?q=&status=&mode=&page=&pageSize=`); the Api filters and pages. */
const searchSchema = z.object({
  q: z.string().optional().catch(undefined),
  status: z.enum(STATUSES).optional().catch(undefined),
  mode: z.enum(MODES).optional().catch(undefined),
  page: z.coerce.number().int().min(1).max(MAX_PAGE).optional().catch(undefined),
  pageSize: z.coerce.number().int().refine(isPageSize).optional().catch(undefined),
  sortBy: z.enum(SORT_FIELDS).optional().catch(undefined),
  sortDesc: z.boolean().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/runs/")({
  validateSearch: searchSchema,
  component: RunsPage,
})

const statusItems = [
  { value: ALL, label: "All statuses" },
  ...STATUSES.map((status) => ({ value: status, label: capitalize(status) })),
]
const modeItems = [
  { value: ALL, label: "Plan and apply" },
  ...MODES.map((mode) => ({ value: mode, label: capitalize(mode) })),
]

function RunsPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const search = Route.useSearch()
  const page = search.page ?? 1
  const pageSize = search.pageSize ?? DEFAULT_PAGE_SIZE
  const { data, isLoading, isFetching, error } = useGetRunList(workspaceId, {
    page,
    pageSize,
    status: search.status,
    checkMode: search.mode === undefined ? undefined : search.mode === "plan",
    search: search.q,
    sortBy: search.sortBy,
    sortDesc: search.sortDesc,
  })

  /** Changing what is listed goes back to page 1. */
  const setSearch = (next: Partial<z.infer<typeof searchSchema>>, resetPage = true) =>
    void navigate({
      to: ".",
      search: (prev) => ({ ...prev, ...next, ...(resetPage ? { page: undefined } : {}) }),
      replace: true,
    })

  const [text, setText] = useDebouncedSearch(search.q, (q) => setSearch({ q }))

  const filtering = Boolean(search.q || search.status || search.mode)
  const runs = data?.items ?? []
  // Only finished runs can be deleted: active ones are not selectable.
  const selection = useRowSelection(runs.filter((r) => !isActive(r)).map((r) => r.id))
  const count = selection.selectedIds.length
  const cancelRun = useCancelRun(workspaceId)
  const deleteRun = useDeleteRun(workspaceId)
  const deleteRuns = useDeleteRuns(workspaceId)
  const [toDelete, setToDelete] = useState<Run | null>(null)
  const [bulkOpen, setBulkOpen] = useState(false)

  const confirmDelete = () => {
    if (!toDelete) return
    deleteRun.mutate(toDelete.id, {
      onSuccess: () => {
        toast.success("Run deleted")
        setToDelete(null)
      },
    })
  }

  const confirmBulkDelete = () => {
    const ids = selection.selectedIds
    deleteRuns.mutate(ids, {
      onSuccess: () => {
        toast.success(`${ids.length} runs deleted`)
        setBulkOpen(false)
        selection.clear()
      },
    })
  }
  // A page past the end (runs deleted, filter narrowed in another tab): show the last one.
  const pages = data ? Math.max(1, Math.ceil(data.total / pageSize)) : 1
  useEffect(() => {
    if (data && page > pages) setSearch({ page: pages }, false)
    // eslint-disable-next-line react-hooks/exhaustive-deps -- reacts to the loaded total only
  }, [data, page, pages])

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <div className="flex items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">Runs</h1>
            <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-[11px] text-muted-foreground">
              {data ? `${data.total} ${filtering ? "matching" : "runs"}` : "…"}
            </span>
          </div>
          <p className="mt-1 text-xs text-muted-foreground">
            Profiles applied to servers, with their step results and logs.
          </p>
        </div>
      </div>

      <div className="flex shrink-0 flex-wrap items-center gap-2.5">
        <InputGroup className="w-full sm:w-72">
          <InputGroupAddon>
            <Search />
          </InputGroupAddon>
          <InputGroupInput
            placeholder="Search profile or server..."
            value={text}
            onChange={(e) => setText(e.target.value)}
          />
        </InputGroup>
        <Select
          items={statusItems}
          value={search.status ?? ALL}
          onValueChange={(value) =>
            setSearch({ status: value && value !== ALL ? (value as RunStatus) : undefined })
          }
        >
          <SelectTrigger className="w-44">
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
        <Select
          items={modeItems}
          value={search.mode ?? ALL}
          onValueChange={(value) =>
            setSearch({
              mode: value && value !== ALL ? (value as (typeof MODES)[number]) : undefined,
            })
          }
        >
          <SelectTrigger className="w-40">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {modeItems.map((item) => (
              <SelectItem key={item.value} value={item.value}>
                {item.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        {filtering && (
          <Button
            variant="ghost"
            onClick={() => setSearch({ q: undefined, status: undefined, mode: undefined })}
          >
            <X data-icon="inline-start" />
            Reset
          </Button>
        )}
        <div className="ml-auto flex items-center gap-2.5">
          {isFetching && !isLoading && (
            <span className="text-[11px] text-muted-foreground">Loading…</span>
          )}
          {count > 0 && (
            <>
              <span className="text-xs text-muted-foreground">{count} selected</span>
              <Button variant="ghost" onClick={selection.clear}>
                Clear
              </Button>
              <Button
                variant="destructive"
                onClick={() =>
                  count === 1
                    ? setToDelete(runs.find((r) => r.id === selection.selectedIds[0]) ?? null)
                    : setBulkOpen(true)
                }
              >
                <Trash2 data-icon="inline-start" />
                Delete ({count})
              </Button>
            </>
          )}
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
          data &&
          (data.total > 0 || page > 1) && (
            <TablePagination
              page={page}
              pageSize={pageSize}
              total={data.total}
              noun="runs"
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
                  disabled={!runs.some((r) => !isActive(r))}
                  onCheckedChange={(checked) => selection.toggleAll(checked)}
                  aria-label="Select all finished runs on this page"
                />
              </TableHead>
              <SortableHead field="profile" sort={search} onSort={setSearch} className="px-4">
                Profile
              </SortableHead>
              <SortableHead field="serverName" sort={search} onSort={setSearch} className="px-4">
                Server
              </SortableHead>
              <TableHead className="px-4">Mode</TableHead>
              <SortableHead field="status" sort={search} onSort={setSearch} className="px-4">
                Status
              </SortableHead>
              <TableHead className="px-4">Steps</TableHead>
              <TableHead className="px-4">By</TableHead>
              <SortableHead
                field="queuedAt"
                sort={search}
                onSort={setSearch}
                className="px-4 text-right"
              >
                Queued
              </SortableHead>
              <TableHead className="px-4 text-right">Duration</TableHead>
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
            ) : runs.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <PlayCircle className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">
                      {filtering ? "No matching runs" : "No runs yet"}
                    </p>
                    <p className="text-xs">
                      {filtering
                        ? "No runs match your search or filters."
                        : "Open a server and choose “Run profile”."}
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              runs.map((run) => (
                <TableRow
                  key={run.id}
                  data-state={selection.isSelected(run.id) ? "selected" : undefined}
                >
                  <TableCell className="w-10 pr-0 pl-4">
                    <Checkbox
                      checked={selection.isSelected(run.id)}
                      disabled={isActive(run)}
                      onCheckedChange={(checked) => selection.toggle(run.id, checked)}
                      aria-label={`Select run ${run.profile} on ${run.serverName}`}
                    />
                  </TableCell>
                  <TableCell className="px-4 py-3">
                    <Link
                      to="/runs/$runId"
                      params={{ runId: run.id }}
                      className="font-mono font-medium hover:underline"
                    >
                      {run.profile}
                    </Link>
                  </TableCell>
                  <TableCell className="px-4 py-3 text-sm">{run.serverName}</TableCell>
                  <TableCell className="px-4 py-3">
                    <ToneBadge tone={run.checkMode ? "info" : "muted"}>
                      {run.checkMode ? "plan" : "apply"}
                    </ToneBadge>
                  </TableCell>
                  <TableCell className="px-4 py-3">
                    <RunStatusBadge status={run.status} />
                  </TableCell>
                  <TableCell className="px-4 py-3 font-mono text-muted-foreground">
                    {run.countOk + run.countChanged + run.countFailed + run.countSkipped}/
                    {run.stepCount} · {run.countChanged} {stepCountLabel("changed", run.checkMode)}
                    {run.countFailed > 0 && (
                      <span className="text-destructive"> · {run.countFailed} failed</span>
                    )}
                  </TableCell>
                  <TableCell className="px-4 py-3 text-muted-foreground">
                    {run.triggeredBy}
                  </TableCell>
                  <TableCell className="px-4 py-3 text-right text-muted-foreground">
                    {formatAgo(run.queuedAt)}
                  </TableCell>
                  <TableCell className="px-4 py-3 text-right font-mono">
                    {run.startedAt ? formatDuration(run.startedAt, run.finishedAt) : "—"}
                  </TableCell>
                  <TableCell className="px-4 py-3 text-right">
                    <DropdownMenu>
                      <DropdownMenuTrigger
                        render={
                          <Button
                            variant="ghost"
                            size="icon-sm"
                            aria-label={`Actions for run ${run.profile} on ${run.serverName}`}
                          />
                        }
                      >
                        <Icon name="more" />
                      </DropdownMenuTrigger>
                      <DropdownMenuContent align="end" className="w-32">
                        <DropdownMenuItem
                          onClick={() =>
                            void navigate({ to: "/runs/$runId", params: { runId: run.id } })
                          }
                        >
                          <ExternalLink />
                          View
                        </DropdownMenuItem>
                        {isActive(run) ? (
                          <DropdownMenuItem
                            variant="destructive"
                            onClick={() => cancelRun.mutate(run.id)}
                          >
                            <Square />
                            Cancel
                          </DropdownMenuItem>
                        ) : (
                          <DropdownMenuItem variant="destructive" onClick={() => setToDelete(run)}>
                            <Trash2 />
                            Delete
                          </DropdownMenuItem>
                        )}
                      </DropdownMenuContent>
                    </DropdownMenu>
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      <ConfirmDialog
        open={Boolean(toDelete)}
        onOpenChange={(next) => !next && setToDelete(null)}
        destructive
        title="Delete run"
        subtitle="This action cannot be undone."
        description={
          <>
            Delete the run of{" "}
            <strong className="font-mono font-semibold text-foreground">{toDelete?.profile}</strong>{" "}
            on <strong className="font-semibold text-foreground">{toDelete?.serverName}</strong>?
            Its steps, log and YAML snapshot are deleted. Nothing changes on the server.
          </>
        }
        confirmLabel="Delete run"
        pendingLabel="Deleting…"
        isPending={deleteRun.isPending}
        onConfirm={confirmDelete}
      />
      <ConfirmDialog
        open={bulkOpen}
        onOpenChange={setBulkOpen}
        destructive
        title={`Delete ${count} runs`}
        subtitle="This action cannot be undone."
        description="Their steps, logs and YAML snapshots are deleted. Nothing changes on the servers."
        confirmText={`delete ${count} runs`}
        confirmLabel="Delete runs"
        pendingLabel="Deleting…"
        isPending={deleteRuns.isPending}
        onConfirm={confirmBulkDelete}
      />
    </ListPage>
  )
}
