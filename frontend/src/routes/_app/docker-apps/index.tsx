import { useEffect } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { Container, Plus, Search, X } from "lucide-react"
import { z } from "zod"

import {
  DataListCard,
  ListPage,
  SortableHead,
  TablePagination,
} from "@/components/shared/data-list"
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
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetDockerAppList, useGetDockerHostList } from "@/hooks/api/use-docker"
import { useDebouncedSearch } from "@/hooks/use-debounced"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, MAX_PAGE, STICKY_HEADER, isPageSize } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"

const ALL = "all"
/** `sortBy` values are response field names (the Api sorts by that property). */
const SORT_FIELDS = ["name", "revision", "lastAppliedAt", "createdAt"] as const

const searchSchema = z.object({
  q: z.string().optional().catch(undefined),
  dockerHostId: z.string().optional().catch(undefined),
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
const COLUMNS = 6

function DockerAppsPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const search = Route.useSearch()
  const pageSize = search.pageSize ?? DEFAULT_PAGE_SIZE
  const page = search.page ?? 1
  const { data: hosts } = useGetDockerHostList(workspaceId)
  const { data, isLoading, error } = useGetDockerAppList(workspaceId, {
    page,
    pageSize,
    dockerHostId: search.dockerHostId,
    search: search.q,
    sortBy: search.sortBy,
    sortDesc: search.sortDesc,
  })
  const visible = data?.items ?? []
  const filtering = Boolean(search.q || search.dockerHostId)
  const hostItems = [
    { value: ALL, label: "All Docker hosts" },
    ...(hosts ?? []).map((h) => ({ value: h.id, label: h.name })),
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
            <h1 className="text-page-title">Docker apps</h1>
            <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-xs text-muted-foreground">
              {data && !filtering ? `${data.total} apps` : data ? `${data.total} matching` : "…"}
            </span>
          </div>
          <p className="mt-1 text-xs text-muted-foreground">
            Docker Compose projects that TimeOps deploys to your Docker hosts.
          </p>
        </div>
        <Button
          render={<Link to="/docker-apps/new" search={{ dockerHostId: search.dockerHostId }} />}
        >
          <Plus data-icon="inline-start" />
          New Docker app
        </Button>
      </div>

      <div className="flex shrink-0 flex-wrap items-center gap-2.5">
        <InputGroup className="w-full sm:w-72">
          <InputGroupAddon>
            <Search />
          </InputGroupAddon>
          <InputGroupInput
            placeholder="Search name..."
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
        {filtering && (
          <Button
            variant="ghost"
            onClick={() => setSearch({ q: undefined, dockerHostId: undefined })}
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
                Docker app
              </SortableHead>
              <TableHead className="px-4">Docker host</TableHead>
              <TableHead className="px-4">State</TableHead>
              <SortableHead field="revision" sort={search} onSort={setSearch} className="px-4">
                Revision
              </SortableHead>
              <SortableHead field="lastAppliedAt" sort={search} onSort={setSearch} className="px-4">
                Last applied
              </SortableHead>
              <TableHead className="px-4 text-right">Containers</TableHead>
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
                      <Container className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">
                      {filtering ? "No matching Docker apps" : "No Docker apps yet"}
                    </p>
                    <p className="text-xs">
                      {filtering
                        ? "No Docker apps match your search or host filter."
                        : "Paste a compose file and deploy it to one of your Docker hosts."}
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
                    void navigate({ to: "/docker-apps/$appId", params: { appId: app.id } })
                  }
                >
                  <TableCell className="px-4 py-3 font-semibold">{app.name}</TableCell>
                  <TableCell className="px-4">{app.dockerHostName ?? "—"}</TableCell>
                  <TableCell className="px-4">
                    <ToneBadge tone={app.deployed ? "success" : "muted"}>
                      {app.deployed ? "deployed" : "not deployed"}
                    </ToneBadge>
                  </TableCell>
                  <TableCell className="px-4">
                    <ToneBadge tone={app.revision > 0 ? "success" : "muted"}>
                      rev {app.revision}
                    </ToneBadge>
                  </TableCell>
                  <TableCell className="px-4 text-muted-foreground">
                    {app.lastAppliedAt ? formatAgo(app.lastAppliedAt) : "never"}
                  </TableCell>
                  <TableCell className="px-4 text-right font-mono">
                    {app.runningCount}/{app.containerCount}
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
