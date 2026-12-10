import { useMemo, useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { Container } from "lucide-react"

import type { DockerHostContainer } from "@/@types/models"
import { useContainerActions } from "@/components/docker/docker-container-actions"
import { ManagedByBadge } from "@/components/docker/managed-by-badge"
import { DataListCard, ListPage, TablePagination } from "@/components/shared/data-list"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageCount, PageHeader } from "@/components/shared/page-header"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { Input } from "@/components/ui/input"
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
  DOCKER_HOST_POLL_MS,
  useGetDockerHostContainers,
  useGetDockerHostList,
} from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, STICKY_HEADER } from "@/lib/data-list"
import { containerStateTone, isProtected } from "@/lib/docker-host"
import { formatAgo } from "@/lib/format"
import { cn } from "@/lib/utils"
import { useUiStore } from "@/store/ui"

export const Route = createFileRoute("/_app/docker-hosts/$hostId/containers/")({
  component: DockerHostContainersPage,
})

const OWNER_FILTERS = [
  { value: "all", label: "All owners" },
  { value: "apps", label: "Docker apps" },
  { value: "system", label: "System (proxy, TimeOps)" },
  { value: "other", label: "Not TimeOps'" },
] as const
type OwnerFilter = (typeof OWNER_FILTERS)[number]["value"]

const matchesOwner = (c: DockerHostContainer, filter: OwnerFilter) =>
  filter === "all" ||
  (filter === "apps" && c.managedBy.kind === "app") ||
  (filter === "system" && (c.managedBy.kind === "proxy" || c.managedBy.kind === "instance")) ||
  (filter === "other" && (c.managedBy.kind === "project" || c.managedBy.kind === "none"))

/**
 * Every container of the Docker host (any, not only TimeOps' apps), read from the daemon: who owns it, image, state,
 * ports. A name opens the container's page (overview, logs, exec). Start, stop, restart and delete (the person is responsible; TimeOps itself is protected). The search, filter and
 * paging happen here (the Api returns the whole list, like the cluster pages).
 */
function DockerHostContainersPage() {
  const { hostId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const host = useGetDockerHostList(workspaceId).data?.find((h) => h.id === hostId)
  const live = useUiStore((s) => s.livePolling)
  const setLive = useUiStore((s) => s.setLivePolling)
  const { data, isLoading, isFetching, error, refetch } = useGetDockerHostContainers(
    workspaceId,
    hostId,
    live
  )
  const actions = useContainerActions(hostId)
  const [search, setSearch] = useState("")
  const [owner, setOwner] = useState<OwnerFilter>("all")
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState<number>(DEFAULT_PAGE_SIZE)

  const all = useMemo(() => data?.items ?? [], [data])
  const visible = useMemo(() => {
    const query = search.trim().toLowerCase()
    return all.filter(
      (c) =>
        matchesOwner(c, owner) &&
        (!query ||
          `${c.name} ${c.image} ${c.project ?? ""} ${c.managedBy.appName ?? ""}`
            .toLowerCase()
            .includes(query))
    )
  }, [all, owner, search])
  const pageCount = Math.max(1, Math.ceil(visible.length / pageSize))
  const currentPage = Math.min(page, pageCount)
  const rows = visible.slice((currentPage - 1) * pageSize, currentPage * pageSize)

  const busy = actions.busy

  return (
    <ListPage>
      <PageHeader
        divider={false}
        icon={<Container className="size-6 text-primary" />}
        title="Containers"
        meta={<PageCount>{data ? visible.length : "…"}</PageCount>}
        description={`Every container of ${host?.name ?? "this host"}, read from its Docker daemon.`}
        actions={
          <>
            <Select
              items={OWNER_FILTERS}
              value={owner}
              onValueChange={(v) => {
                setOwner((v ?? "all") as OwnerFilter)
                setPage(1)
              }}
            >
              <SelectTrigger className="w-52" aria-label="Owner">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {OWNER_FILTERS.map((f) => (
                  <SelectItem key={f.value} value={f.value}>
                    {f.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            <Button
              variant="outline"
              size="sm"
              onClick={() => setLive(!live)}
              aria-pressed={live}
              title={
                live
                  ? `Reading the host every ${DOCKER_HOST_POLL_MS / 1000} seconds. Click to pause.`
                  : `Paused. Click to read the host every ${DOCKER_HOST_POLL_MS / 1000} seconds.`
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
            placeholder="Filter containers by name, image, project…"
            className="pl-9 text-xs"
            aria-label="Filter containers"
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
            noun="containers"
          />
        }
      >
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <TableHead>Name</TableHead>
              <TableHead>Managed by</TableHead>
              <TableHead>Image</TableHead>
              <TableHead>State</TableHead>
              <TableHead>Ports</TableHead>
              <TableHead>Created</TableHead>
              <TableHead className="w-12">
                <span className="sr-only">Actions</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading ? (
              <LoadingSkeleton type="table" columns={7} actions />
            ) : rows.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={7} className="py-8 text-center text-sm text-muted-foreground">
                  {error ? "Containers could not be read." : "No containers."}
                </TableCell>
              </TableRow>
            ) : (
              rows.map((c) => {
                const running = c.state === "running"
                const locked = isProtected(c.managedBy)
                return (
                  <TableRow key={c.id}>
                    <TableCell className="py-3">
                      <Link
                        to="/docker-hosts/$hostId/containers/$container"
                        params={{ hostId, container: c.name }}
                        className="font-mono text-sm text-primary hover:underline"
                      >
                        {c.name}
                      </Link>
                      {c.service && (
                        <div className="text-xs text-muted-foreground">service {c.service}</div>
                      )}
                    </TableCell>
                    <TableCell>
                      <ManagedByBadge owner={c.managedBy} />
                    </TableCell>
                    <TableCell className="max-w-xs truncate font-mono text-xs" title={c.image}>
                      {c.image}
                    </TableCell>
                    <TableCell>
                      <ToneBadge tone={containerStateTone(c.state)}>{c.state}</ToneBadge>
                      <div className="mt-1 text-xs text-muted-foreground">{c.status}</div>
                    </TableCell>
                    <TableCell className="font-mono text-xs text-subtle-foreground">
                      {c.ports.length === 0
                        ? "—"
                        : [
                            ...new Set(
                              c.ports.map((p) =>
                                p.hostPort
                                  ? `${p.hostPort}→${p.containerPort}`
                                  : `${p.containerPort}`
                              )
                            ),
                          ].join(", ")}
                    </TableCell>
                    <TableCell className="text-xs whitespace-nowrap text-muted-foreground">
                      {c.createdAt ? formatAgo(c.createdAt) : "—"}
                    </TableCell>
                    <TableCell className="text-right">
                      <DropdownMenu>
                        <DropdownMenuTrigger
                          render={
                            <Button
                              variant="ghost"
                              size="icon-sm"
                              aria-label={`Actions for ${c.name}`}
                            />
                          }
                        >
                          <Icon name="more" />
                        </DropdownMenuTrigger>
                        <DropdownMenuContent align="end" className="w-56">
                          <DropdownMenuItem
                            render={
                              <Link
                                to="/docker-hosts/$hostId/containers/$container"
                                params={{ hostId, container: c.name }}
                                search={{ tab: "logs" }}
                              />
                            }
                          >
                            <Icon name="logs" />
                            Logs
                          </DropdownMenuItem>
                          <DropdownMenuItem
                            disabled={!running}
                            render={
                              <Link
                                to="/docker-hosts/$hostId/containers/$container"
                                params={{ hostId, container: c.name }}
                                search={{ tab: "exec" }}
                              />
                            }
                          >
                            <Icon name="shell" />
                            Exec
                          </DropdownMenuItem>
                          <DropdownMenuSeparator />
                          {locked && (
                            <div className="px-2 py-1.5 text-xs text-muted-foreground">
                              TimeOps itself: not changed from here.
                            </div>
                          )}
                          {!running && (
                            <DropdownMenuItem
                              disabled={locked || busy}
                              onClick={() => actions.request(c, "start")}
                            >
                              <Icon name="play" />
                              Start
                            </DropdownMenuItem>
                          )}
                          {running && (
                            <DropdownMenuItem
                              disabled={locked || busy}
                              onClick={() => actions.request(c, "restart")}
                            >
                              <Icon name="restart" />
                              Restart
                            </DropdownMenuItem>
                          )}
                          {running && (
                            <DropdownMenuItem
                              disabled={locked || busy}
                              onClick={() => actions.request(c, "stop")}
                            >
                              <Icon name="stop" />
                              Stop
                            </DropdownMenuItem>
                          )}
                          <DropdownMenuSeparator />
                          <DropdownMenuItem
                            variant="destructive"
                            disabled={locked || busy}
                            onClick={() => actions.request(c, "delete")}
                          >
                            <Icon name="delete" />
                            Delete
                          </DropdownMenuItem>
                        </DropdownMenuContent>
                      </DropdownMenu>
                    </TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
      </DataListCard>

      {actions.dialog}
    </ListPage>
  )
}
