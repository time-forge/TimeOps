import { useState } from "react"
import { createFileRoute, useNavigate } from "@tanstack/react-router"
import { ScrollText, Search, X } from "lucide-react"
import { z } from "zod"

import type { AuditEvent } from "@/@types/models"
import { AuditEventSheet } from "@/components/audit/audit-event-sheet"
import { DataListCard, ListPage } from "@/components/shared/data-list"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Spinner } from "@/components/ui/spinner"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetAuditEvents } from "@/hooks/api/use-audit"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useDebouncedSearch } from "@/hooks/use-debounced"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import {
  AUDIT_CATEGORIES,
  AUDIT_PAGE_SIZE,
  AUDIT_RANGES,
  DEFAULT_AUDIT_RANGE,
  SENSITIVE_ACTIONS,
  categoryLabel,
  outcomeTone,
  summarizeDetails,
} from "@/lib/audit"
import { STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"

const searchSchema = z.object({
  q: z.string().optional().catch(undefined),
  category: z.string().optional().catch(undefined),
  clusterId: z.string().optional().catch(undefined),
  range: z.string().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/audit/")({
  validateSearch: searchSchema,
  component: AuditPage,
})

const ALL = "__all__"
const COLUMNS = 5
const SKELETON_ROWS = 6

/**
 * The workspace's audit trail (docs/api/audit.md): newest first, a bounded time range, filters in the URL. Paged with a
 * cursor ("Load more"), so there is no page count: the trail only grows.
 */
function AuditPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const search = Route.useSearch()
  const range = search.range ?? DEFAULT_AUDIT_RANGE
  const days = AUDIT_RANGES.find((r) => r.value === range)?.days ?? Number(DEFAULT_AUDIT_RANGE)
  const { data: clusters } = useGetClusterList(workspaceId)
  const events = useGetAuditEvents(workspaceId, {
    days,
    category: search.category,
    clusterId: search.clusterId,
    search: search.q,
    pageSize: AUDIT_PAGE_SIZE,
  })
  const [selected, setSelected] = useState<AuditEvent | null>(null)
  const rows = events.data?.pages.flatMap((p) => p.items) ?? []
  const filtering = Boolean(search.q || search.category || search.clusterId)

  const setSearch = (next: Partial<z.infer<typeof searchSchema>>) =>
    void navigate({ to: ".", search: (prev) => ({ ...prev, ...next }), replace: true })
  const [text, setText] = useDebouncedSearch(search.q, (q) => setSearch({ q }))

  const categoryItems = [{ value: ALL, label: "All categories" }, ...AUDIT_CATEGORIES]
  const clusterItems = [
    { value: ALL, label: "All clusters" },
    ...(clusters ?? []).map((c) => ({ value: c.id, label: c.name })),
  ]

  return (
    <ListPage>
      <div className="flex shrink-0 flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <h1 className="text-xl font-bold tracking-tight">Audit log</h1>
          <p className="mt-1 text-xs text-muted-foreground">
            Who changed what, and when: changes, deletes, secret reveals and secrets sent to a host.
            Never secret values.
          </p>
        </div>
      </div>

      <div className="flex shrink-0 flex-wrap items-center gap-2.5">
        <Select
          items={AUDIT_RANGES}
          value={range}
          onValueChange={(value) => value && setSearch({ range: value })}
        >
          <SelectTrigger className="w-40" aria-label="Time range">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {AUDIT_RANGES.map((r) => (
              <SelectItem key={r.value} value={r.value}>
                {r.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <Select
          items={categoryItems}
          value={search.category ?? ALL}
          onValueChange={(value) =>
            setSearch({ category: value && value !== ALL ? value : undefined })
          }
        >
          <SelectTrigger className="w-44" aria-label="Category">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {categoryItems.map((c) => (
              <SelectItem key={c.value} value={c.value}>
                {c.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <Select
          items={clusterItems}
          value={search.clusterId ?? ALL}
          onValueChange={(value) =>
            setSearch({ clusterId: value && value !== ALL ? value : undefined })
          }
        >
          <SelectTrigger className="w-44" aria-label="Cluster">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {clusterItems.map((c) => (
              <SelectItem key={c.value} value={c.value}>
                {c.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <InputGroup className="w-full sm:w-72">
          <InputGroupAddon>
            <Search />
          </InputGroupAddon>
          <InputGroupInput
            placeholder="Actor, action or object (exact case)…"
            value={text}
            onChange={(e) => setText(e.target.value)}
          />
        </InputGroup>
        {filtering && (
          <Button
            variant="ghost"
            onClick={() => setSearch({ q: undefined, category: undefined, clusterId: undefined })}
          >
            <X data-icon="inline-start" />
            Reset
          </Button>
        )}
      </div>

      {events.error && (
        <div
          role="alert"
          className="shrink-0 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(events.error)}
        </div>
      )}

      <DataListCard>
        <Table className="text-xs" containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow className="bg-muted/50 text-[11px] hover:bg-muted/50">
              <TableHead className="px-4">When</TableHead>
              <TableHead className="px-4">Actor</TableHead>
              <TableHead className="px-4">Action</TableHead>
              <TableHead className="px-4">Object</TableHead>
              <TableHead className="px-4">Details</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {events.isLoading || !workspaceId ? (
              Array.from({ length: SKELETON_ROWS }).map((_, i) => (
                <TableRow key={i} className="animate-pulse">
                  {Array.from({ length: COLUMNS }).map((__, j) => (
                    <TableCell key={j} className="px-4 py-3.5">
                      <div className="h-4 w-20 rounded-md bg-muted" />
                    </TableCell>
                  ))}
                </TableRow>
              ))
            ) : rows.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <ScrollText className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No events</p>
                    <p className="text-xs">
                      Nothing recorded in this range{filtering ? " for these filters" : ""}.
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              rows.map((event) => (
                <TableRow
                  key={event.id}
                  className="cursor-pointer"
                  onClick={() => setSelected(event)}
                >
                  <TableCell
                    className="px-4 py-2.5 whitespace-nowrap text-muted-foreground"
                    title={new Date(event.occurredAt).toLocaleString()}
                  >
                    {formatAgo(event.occurredAt)}
                  </TableCell>
                  <TableCell className="max-w-48 truncate px-4">{event.actorName}</TableCell>
                  <TableCell className="px-4">
                    <div className="flex items-center gap-1.5">
                      <span className="font-mono">{event.action}</span>
                      {SENSITIVE_ACTIONS.has(event.action) && (
                        <ToneBadge tone="warning">secret</ToneBadge>
                      )}
                      {event.outcome !== "succeeded" && (
                        <ToneBadge tone={outcomeTone[event.outcome] ?? "muted"}>
                          {event.outcome}
                        </ToneBadge>
                      )}
                    </div>
                    <div className="text-[11px] text-muted-foreground">
                      {categoryLabel(event.category)}
                    </div>
                  </TableCell>
                  <TableCell className="max-w-64 px-4">
                    <div className="truncate">
                      <span className="text-muted-foreground">{event.targetType}</span>{" "}
                      {event.targetName}
                    </div>
                    {event.clusterName && (
                      <div className="truncate text-[11px] text-muted-foreground">
                        {event.clusterName}
                      </div>
                    )}
                  </TableCell>
                  <TableCell className="max-w-80 truncate px-4 font-mono text-muted-foreground">
                    {summarizeDetails(event.details)}
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>

      {events.hasNextPage && (
        <div className="flex shrink-0 justify-center">
          <Button
            variant="outline"
            disabled={events.isFetchingNextPage}
            onClick={() => void events.fetchNextPage()}
          >
            {events.isFetchingNextPage && <Spinner data-icon="inline-start" />}
            Load more
          </Button>
        </div>
      )}

      <AuditEventSheet event={selected} onOpenChange={(open) => !open && setSelected(null)} />
    </ListPage>
  )
}
