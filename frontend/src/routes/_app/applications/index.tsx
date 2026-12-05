import { useEffect } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { LayoutGrid, Plus, Search, X } from "lucide-react"
import { z } from "zod"

import { SOURCE_LABELS } from "@/lib/app-form"
import {
  DataListCard,
  ListPage,
  SortableHead,
  TablePagination,
} from "@/components/shared/data-list"
import { AppHealthBadge } from "@/components/health/app-health-badge"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import { EnvironmentBadge } from "@/components/environments/environment-badge"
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
import { useGetAppList } from "@/hooks/api/use-app"
import { useGetAppHealth } from "@/hooks/api/use-app-health"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useGetEnvironmentList } from "@/hooks/api/use-environment"
import { useDebouncedSearch } from "@/hooks/use-debounced"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, MAX_PAGE, STICKY_HEADER, isPageSize } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"

const ALL = "all"
/** `sortBy` values are response field names (the Api sorts by that property). */
const SORT_FIELDS = ["name", "namespace", "revision", "lastAppliedAt", "createdAt"] as const

const searchSchema = z.object({
  q: z.string().optional().catch(undefined),
  clusterId: z.string().optional().catch(undefined),
  environmentId: z.string().optional().catch(undefined),
  page: z.coerce.number().int().min(1).max(MAX_PAGE).optional().catch(undefined),
  pageSize: z.coerce.number().int().refine(isPageSize).optional().catch(undefined),
  sortBy: z.enum(SORT_FIELDS).optional().catch(undefined),
  sortDesc: z.boolean().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/applications/")({
  validateSearch: searchSchema,
  component: ApplicationsPage,
})

const SKELETON_ROWS = 4
const COLUMNS = 9

function ApplicationsPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const search = Route.useSearch()
  const pageSize = search.pageSize ?? DEFAULT_PAGE_SIZE
  const page = search.page ?? 1
  const { data: clusters } = useGetClusterList(workspaceId)
  const { data: environments } = useGetEnvironmentList(workspaceId)
  const { data, isLoading, error } = useGetAppList(workspaceId, {
    page,
    pageSize,
    clusterId: search.clusterId,
    environmentId: search.environmentId,
    search: search.q,
    sortBy: search.sortBy,
    sortDesc: search.sortDesc,
  })
  const visible = data?.items ?? []
  // Stored health of the rows shown (background checks every few minutes, and every page check).
  const { data: health } = useGetAppHealth(
    workspaceId,
    "cluster_application",
    visible.map((app) => app.id)
  )
  const healthById = new Map((health ?? []).map((h) => [h.appId, h]))
  const filtering = Boolean(search.q || search.clusterId || search.environmentId)
  const clusterItems = [
    { value: ALL, label: "All clusters" },
    ...(clusters ?? []).map((c) => ({ value: c.id, label: c.name })),
  ]
  const environmentItems = [
    { value: ALL, label: "All environments" },
    ...(environments ?? []).map((e) => ({ value: e.id, label: e.name })),
  ]

  const setSearch = (next: Partial<z.infer<typeof searchSchema>>, resetPage = true) =>
    void navigate({
      to: ".",
      search: (prev) => ({ ...prev, ...next, ...(resetPage ? { page: undefined } : {}) }),
      replace: true,
    })

  const [text, setText] = useDebouncedSearch(search.q, (q) => setSearch({ q }))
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
            <h1 className="text-page-title">Applications</h1>
            <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-xs text-muted-foreground">
              {data && !filtering
                ? `${data.total} applications`
                : data
                  ? `${data.total} matching`
                  : "…"}
            </span>
          </div>
          <p className="mt-1 text-xs text-muted-foreground">
            Helm charts and YAML that TimeOps deploys to your clusters.
          </p>
        </div>
        <Button render={<Link to="/applications/new" search={{ clusterId: search.clusterId }} />}>
          <Plus data-icon="inline-start" />
          New application
        </Button>
      </div>

      <div className="flex shrink-0 flex-wrap items-center gap-2.5">
        <InputGroup className="w-full sm:w-72">
          <InputGroupAddon>
            <Search />
          </InputGroupAddon>
          <InputGroupInput
            placeholder="Search name or namespace..."
            value={text}
            onChange={(e) => setText(e.target.value)}
          />
        </InputGroup>
        <Select
          items={clusterItems}
          value={search.clusterId ?? ALL}
          onValueChange={(value) =>
            setSearch({ clusterId: value && value !== ALL ? value : undefined })
          }
        >
          <SelectTrigger className="w-48">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {clusterItems.map((item) => (
              <SelectItem key={item.value} value={item.value}>
                {item.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        {(environments?.length ?? 0) > 0 && (
          <Select
            items={environmentItems}
            value={search.environmentId ?? ALL}
            onValueChange={(value) =>
              setSearch({ environmentId: value && value !== ALL ? value : undefined })
            }
          >
            <SelectTrigger className="w-48" aria-label="Environment">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {environmentItems.map((item) => (
                <SelectItem key={item.value} value={item.value}>
                  {item.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        )}
        {filtering && (
          <Button
            variant="ghost"
            onClick={() =>
              setSearch({ q: undefined, clusterId: undefined, environmentId: undefined })
            }
          >
            <X data-icon="inline-start" />
            Reset
          </Button>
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
              noun="applications"
              onPageChange={(next) => setSearch({ page: next }, false)}
              onPageSizeChange={(size) => setSearch({ pageSize: size })}
            />
          )
        }
      >
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <SortableHead field="name" sort={search} onSort={setSearch} className="px-4">
                Application
              </SortableHead>
              <TableHead className="px-4">Health</TableHead>
              <TableHead className="px-4">Environment</TableHead>
              <TableHead className="px-4">Cluster</TableHead>
              <SortableHead field="namespace" sort={search} onSort={setSearch} className="px-4">
                Namespace
              </SortableHead>
              <TableHead className="px-4">Source</TableHead>
              <SortableHead field="revision" sort={search} onSort={setSearch} className="px-4">
                Revision
              </SortableHead>
              <SortableHead field="lastAppliedAt" sort={search} onSort={setSearch} className="px-4">
                Last applied
              </SortableHead>
              <TableHead className="px-4 text-right">Objects</TableHead>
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
                      <LayoutGrid className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">
                      {filtering ? "No matching applications" : "No applications yet"}
                    </p>
                    <p className="text-xs">
                      {filtering
                        ? "No applications match your search or cluster filter."
                        : "Deploy a Helm chart or YAML to one of your clusters."}
                    </p>
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              visible.map((app) => (
                <TableRow
                  key={app.id}
                  className="cursor-pointer"
                  onClick={() =>
                    void navigate({ to: "/applications/$appId", params: { appId: app.id } })
                  }
                >
                  <TableCell className="px-4 py-3 font-semibold">{app.name}</TableCell>
                  <TableCell className="px-4">
                    <AppHealthBadge health={healthById.get(app.id)} />
                  </TableCell>
                  <TableCell className="px-4">
                    {app.environment ? (
                      <EnvironmentBadge environment={app.environment} />
                    ) : (
                      <span className="text-muted-foreground">—</span>
                    )}
                  </TableCell>
                  <TableCell className="px-4">{app.clusterName ?? "—"}</TableCell>
                  <TableCell className="px-4 font-mono">{app.namespace}</TableCell>
                  <TableCell className="px-4">
                    <span className="text-muted-foreground">{SOURCE_LABELS[app.sourceType]}</span>
                    {app.chart && <span className="ml-1.5 font-mono">{app.chart}</span>}
                    {app.version && (
                      <span className="ml-1.5 font-mono text-subtle-foreground">{app.version}</span>
                    )}
                  </TableCell>
                  <TableCell className="px-4">
                    <ToneBadge tone={app.revision > 0 ? "success" : "muted"}>
                      rev {app.revision}
                    </ToneBadge>
                  </TableCell>
                  <TableCell className="px-4 text-muted-foreground">
                    {app.lastAppliedAt ? formatAgo(app.lastAppliedAt) : "never"}
                  </TableCell>
                  <TableCell className="px-4 text-right font-mono">{app.inventoryCount}</TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>
    </ListPage>
  )
}
