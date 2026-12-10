import { useMemo, useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { Network } from "lucide-react"

import { ManagedByBadge } from "@/components/docker/managed-by-badge"
import { DataListCard, ListPage, TablePagination } from "@/components/shared/data-list"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageCount, PageHeader } from "@/components/shared/page-header"
import { ToneBadge } from "@/components/shared/status"
import { Input } from "@/components/ui/input"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetDockerHostList, useGetDockerNetworks } from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, STICKY_HEADER } from "@/lib/data-list"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/docker-hosts/$hostId/networks")({
  component: DockerHostNetworksPage,
})

const COLUMNS = 6
const SHORT_ID = 12

/**
 * Every network of the Docker host with who manages it and the containers attached (each a link to its page, with its
 * address there). Read only. Read on open and Refresh: networks change rarely.
 */
function DockerHostNetworksPage() {
  const { hostId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const host = useGetDockerHostList(workspaceId).data?.find((h) => h.id === hostId)
  const { data, isLoading, isFetching, error, refetch } = useGetDockerNetworks(workspaceId, hostId)
  const [search, setSearch] = useState("")
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState<number>(DEFAULT_PAGE_SIZE)

  const all = useMemo(() => data?.items ?? [], [data])
  const visible = useMemo(() => {
    const query = search.trim().toLowerCase()
    return all.filter(
      (n) =>
        !query ||
        `${n.name} ${n.id} ${n.containers.map((c) => c.container).join(" ")}`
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
        icon={<Network className="size-6 text-primary" />}
        title="Networks"
        meta={<PageCount>{data ? visible.length : "…"}</PageCount>}
        description={`Networks on ${host?.name ?? "this host"} and the containers on each. Read only: networks are created by compose and by TimeOps.`}
        actions={
          <IconButton
            icon="refresh"
            label="Refresh now"
            variant="outline"
            spin={isFetching}
            onClick={() => void refetch()}
          />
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
            placeholder="Filter networks by name, id or container…"
            className="pl-9 text-xs"
            aria-label="Filter networks"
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
            noun="networks"
          />
        }
      >
        <Table containerClassName="md:h-full md:overflow-auto">
          <TableHeader className={STICKY_HEADER}>
            <TableRow>
              <TableHead>Name</TableHead>
              <TableHead>Managed by</TableHead>
              <TableHead>Driver</TableHead>
              <TableHead>Subnet</TableHead>
              <TableHead>Containers</TableHead>
              <TableHead>Created</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading ? (
              <LoadingSkeleton type="table" columns={COLUMNS} twoLineName />
            ) : rows.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell
                  colSpan={COLUMNS}
                  className="py-8 text-center text-sm text-muted-foreground"
                >
                  {error ? "Networks could not be read." : "No networks."}
                </TableCell>
              </TableRow>
            ) : (
              rows.map((n) => (
                <TableRow key={n.id || n.name}>
                  <TableCell className="py-3 align-top">
                    <div className="font-mono text-sm">{n.name}</div>
                    <div className="font-mono text-xs text-muted-foreground">
                      {n.id.slice(0, SHORT_ID)}
                    </div>
                  </TableCell>
                  <TableCell className="align-top">
                    <ManagedByBadge owner={n.managedBy} />
                  </TableCell>
                  <TableCell className="align-top text-xs">
                    <span className="font-mono">{n.driver}</span>
                    <span className="text-muted-foreground"> · {n.scope}</span>
                    {n.internal && (
                      <ToneBadge tone="muted" className="ml-2">
                        internal
                      </ToneBadge>
                    )}
                  </TableCell>
                  <TableCell className="align-top font-mono text-xs text-subtle-foreground">
                    {n.subnets.length ? n.subnets.join(", ") : "—"}
                  </TableCell>
                  <TableCell className="align-top text-xs">
                    {n.containers.length === 0 ? (
                      <span className="text-muted-foreground">None</span>
                    ) : (
                      <ul className="space-y-0.5">
                        {n.containers.map((c) => (
                          <li key={c.container} className="flex items-baseline gap-2">
                            <Link
                              to="/docker-hosts/$hostId/containers/$container"
                              params={{ hostId, container: c.container }}
                              className="font-mono text-primary hover:underline"
                            >
                              {c.container}
                            </Link>
                            {c.ipAddress && (
                              <span className="font-mono text-muted-foreground">{c.ipAddress}</span>
                            )}
                          </li>
                        ))}
                      </ul>
                    )}
                  </TableCell>
                  <TableCell className="align-top text-xs whitespace-nowrap text-muted-foreground">
                    {n.createdAt ? formatAgo(n.createdAt) : "—"}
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
