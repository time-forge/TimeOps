import { useEffect } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { Container } from "lucide-react"
import { z } from "zod"

import {
  DataListCard,
  ListPage,
  SortableHead,
  TablePagination,
} from "@/components/shared/data-list"
import { Icon } from "@/components/shared/icons"
import { AppStateText, LastRunText, NeedsApplyBadge } from "@/components/docker/docker-app-status"
import { DockerAppLogo } from "@/components/docker/template-logo"
import { AppHealthBadge, HealthCheckedAt } from "@/components/health/app-health-badge"
import { dockerAppState } from "@/lib/docker-app"
import { Button } from "@/components/ui/button"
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
  useGetDockerAppList,
  useGetDockerHostList,
  useGetDockerTemplateList,
} from "@/hooks/api/use-docker"
import { useGetEnvironmentList } from "@/hooks/api/use-environment"
import { useGetAppHealth } from "@/hooks/api/use-app-health"
import { useDebouncedSearch } from "@/hooks/use-debounced"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, MAX_PAGE, STICKY_HEADER, isPageSize } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"
import { PageHeader } from "@/components/shared/page-header"
import { EnvironmentBadge } from "@/components/environments/environment-badge"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"

const ALL = "all"
/** `sortBy` values are response field names (the Api sorts by that property). */
const SORT_FIELDS = ["name", "createdAt"] as const

const searchSchema = z.object({
  q: z.string().optional().catch(undefined),
  dockerHostId: z.string().optional().catch(undefined),
  environmentId: z.string().optional().catch(undefined),
  page: z.coerce.number().int().min(1).max(MAX_PAGE).optional().catch(undefined),
  pageSize: z.coerce.number().int().refine(isPageSize).optional().catch(undefined),
  sortBy: z.enum(SORT_FIELDS).optional().catch(undefined),
  sortDesc: z.boolean().optional().catch(undefined),
})

export const Route = createFileRoute("/_app/docker-apps/")({
  validateSearch: searchSchema,
  component: DockerAppsPage,
})

const SKELETON_ROWS = 4
const COLUMNS = 7

function DockerAppsPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const search = Route.useSearch()
  const pageSize = search.pageSize ?? DEFAULT_PAGE_SIZE
  const page = search.page ?? 1
  const { data: hosts } = useGetDockerHostList(workspaceId)
  const { data: environments } = useGetEnvironmentList(workspaceId)
  const { data: templates } = useGetDockerTemplateList(workspaceId, true)
  const templateTitle = (name: string) => templates?.find((t) => t.name === name)?.title ?? name
  const templateIcon = (name: string | null) =>
    (name && templates?.find((t) => t.name === name)?.icon) || null
  const { data, isLoading, error } = useGetDockerAppList(workspaceId, {
    page,
    pageSize,
    dockerHostId: search.dockerHostId,
    environmentId: search.environmentId,
    search: search.q,
    sortBy: search.sortBy,
    sortDesc: search.sortDesc,
  })
  const visible = data?.items ?? []
  // Stored health (background Refresh every few minutes, runs, Refresh): the age of the check, and an unreachable host.
  const { data: health } = useGetAppHealth(
    workspaceId,
    "docker_application",
    visible.map((app) => app.id)
  )
  const healthById = new Map((health ?? []).map((h) => [h.appId, h]))
  const filtering = Boolean(search.q || search.dockerHostId || search.environmentId)
  const hostItems = [
    { value: ALL, label: "All Docker hosts" },
    ...(hosts ?? []).map((h) => ({ value: h.id, label: h.name })),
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

  const clearFilters = () =>
    setSearch({ q: undefined, dockerHostId: undefined, environmentId: undefined })

  const [text, setText] = useDebouncedSearch(search.q, (q) => setSearch({ q }))
  const pages = data ? Math.max(1, Math.ceil(data.total / pageSize)) : 1
  useEffect(() => {
    if (data && page > pages) setSearch({ page: pages }, false)
    // eslint-disable-next-line react-hooks/exhaustive-deps -- reacts to the loaded total only
  }, [data, page, pages])

  return (
    <ListPage>
      <PageHeader
        divider={false}
        title="Docker apps"
        description="Docker Compose projects that TimeOps deploys to your Docker hosts."
        actions={
          <Button
            render={<Link to="/docker-apps/new" search={{ dockerHostId: search.dockerHostId }} />}
          >
            <Icon name="add" data-icon="inline-start" />
            New Docker app
          </Button>
        }
      />

      <div className="flex shrink-0 flex-wrap items-center gap-2.5">
        <InputGroup className="w-full sm:w-72">
          <InputGroupAddon>
            <Icon name="search" />
          </InputGroupAddon>
          <InputGroupInput
            placeholder="Search apps..."
            value={text}
            onChange={(e) => setText(e.target.value)}
          />
        </InputGroup>
        <Select
          items={hostItems}
          value={search.dockerHostId ?? ALL}
          onValueChange={(value) =>
            setSearch({ dockerHostId: value && value !== ALL ? value : undefined })
          }
        >
          <SelectTrigger className="w-48" aria-label="Docker host">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {hostItems.map((item) => (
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
          <Button variant="ghost" onClick={clearFilters}>
            <Icon name="close" data-icon="inline-start" />
            Reset
          </Button>
        )}
        {data && (
          <span className="ml-auto font-mono text-xs text-muted-foreground tabular-nums">
            {data.total} {data.total === 1 ? "application" : "applications"}
          </span>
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
              noun="apps"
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
              <TableHead className="px-4">Host</TableHead>
              <TableHead className="px-4">Environment</TableHead>
              <TableHead className="px-4">State</TableHead>
              <TableHead className="px-4 text-right">Containers</TableHead>
              <TableHead className="px-4">Last run</TableHead>
              <SortableHead
                field="createdAt"
                sort={search}
                onSort={setSearch}
                className="px-4 text-right"
              >
                Created
              </SortableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              <LoadingSkeleton
                type="table"
                columns={COLUMNS}
                rows={SKELETON_ROWS}
                cellClassName="px-4"
              />
            ) : visible.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Container className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">
                      {filtering ? "No Docker apps match your filters" : "No Docker apps yet"}
                    </p>
                    <p className="text-xs">
                      {filtering
                        ? "Clear the filters or change your search."
                        : "Create your first Compose app from a template or your own compose file."}
                    </p>
                    {filtering ? (
                      <Button variant="outline" onClick={clearFilters}>
                        Clear filters
                      </Button>
                    ) : (
                      <Button render={<Link to="/docker-apps/new" />}>
                        <Icon name="add" data-icon="inline-start" />
                        New Docker app
                      </Button>
                    )}
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              visible.map((app) => (
                <TableRow
                  key={app.id}
                  className="cursor-pointer"
                  onClick={() =>
                    void navigate({ to: "/docker-apps/$appId", params: { appId: app.id } })
                  }
                >
                  <TableCell className="px-4 py-3">
                    <div className="flex items-center gap-3">
                      <DockerAppLogo icon={templateIcon(app.template)} className="size-7" />
                      <div className="min-w-0">
                        <div className="font-semibold">{app.name}</div>
                        <div className="max-w-md truncate text-xs text-subtle-foreground">
                          {app.template ? templateTitle(app.template) : "Compose file"}
                        </div>
                      </div>
                    </div>
                  </TableCell>
                  <TableCell className="px-4 font-mono text-xs whitespace-nowrap text-subtle-foreground">
                    {app.dockerHostName ?? "—"}
                  </TableCell>
                  <TableCell className="px-4">
                    {app.environment ? (
                      <EnvironmentBadge environment={app.environment} />
                    ) : (
                      <span className="text-muted-foreground">—</span>
                    )}
                  </TableCell>
                  <TableCell className="px-4">
                    <div className="flex flex-wrap items-center gap-2">
                      {healthById.get(app.id)?.state === "unknown" ? (
                        // The host could not be read: the stored containers may be old, say so.
                        <AppHealthBadge health={healthById.get(app.id)} />
                      ) : (
                        <AppStateText state={dockerAppState(app)} />
                      )}
                      {app.needsApply && <NeedsApplyBadge />}
                    </div>
                    <HealthCheckedAt health={healthById.get(app.id)} />
                  </TableCell>
                  <TableCell className="px-4 text-right font-mono text-xs whitespace-nowrap tabular-nums">
                    {app.runningCount}/{app.containerCount} up
                  </TableCell>
                  <TableCell className="px-4 text-xs whitespace-nowrap">
                    <LastRunText run={app.lastRun} />
                  </TableCell>
                  <TableCell className="px-4 text-right text-xs whitespace-nowrap text-muted-foreground tabular-nums">
                    {formatAgo(app.createdAt)}
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </DataListCard>
    </ListPage>
  )
}
