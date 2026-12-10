import { useMemo, useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { Network } from "lucide-react"
import { toast } from "sonner"

import type { DockerHostNetwork } from "@/@types/models"

import { ManagedByBadge } from "@/components/docker/managed-by-badge"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { DataListCard, ListPage, TablePagination } from "@/components/shared/data-list"
import { ErrorBanner } from "@/components/shared/error-banner"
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
  useDeleteDockerNetwork,
  useGetDockerHostList,
  useGetDockerNetworks,
  usePruneDockerNetworks,
} from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, STICKY_HEADER } from "@/lib/data-list"
import { managedByLabel } from "@/lib/docker-host"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/docker-hosts/$hostId/networks")({
  component: DockerHostNetworksPage,
})

const COLUMNS = 7
const SHORT_ID = 12
/** From this share of the address pools used, the page warns. */
const POOL_WARNING_RATIO = 0.8

const OWNER_FILTERS = [
  { value: "all", label: "All networks" },
  { value: "unused", label: "Unused" },
  { value: "apps", label: "Docker apps" },
  { value: "system", label: "System (Docker, proxy, TimeOps)" },
  { value: "other", label: "Not TimeOps'" },
] as const
type OwnerFilter = (typeof OWNER_FILTERS)[number]["value"]

const matchesOwner = (n: DockerHostNetwork, filter: OwnerFilter) =>
  filter === "all" ||
  (filter === "unused" && n.unused) ||
  (filter === "apps" && n.managedBy.kind === "app") ||
  // Like the Containers page: Docker's built-in networks, the proxy's and TimeOps' own (shared network included).
  (filter === "system" && ["docker", "proxy", "instance"].includes(n.managedBy.kind)) ||
  (filter === "other" && (n.managedBy.kind === "project" || n.managedBy.kind === "none"))

/** What deleting a network means for its owner, for the confirmation. */
const deleteConsequence = (n: DockerHostNetwork) =>
  n.managedBy.kind === "app"
    ? `It is the compose network of the Docker app ${n.managedBy.appName}: its next apply creates it again.`
    : n.managedBy.kind === "project"
      ? `It belongs to compose project ${n.managedBy.project}: its next "up" creates it again.`
      : "Nothing creates it again."

/**
 * Every network of the Docker host with who manages it and the containers attached (each a link to its page, with its
 * address there), and how much of the daemon's address pools they take. A network no container uses (running or
 * stopped) is Unused and can be deleted, alone or all at once; Docker's and TimeOps' own networks never. Read on open
 * and Refresh: networks change rarely.
 */
function DockerHostNetworksPage() {
  const { hostId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const host = useGetDockerHostList(workspaceId).data?.find((h) => h.id === hostId)
  const { data, isLoading, isFetching, error, refetch } = useGetDockerNetworks(workspaceId, hostId)
  const remove = useDeleteDockerNetwork(workspaceId)
  const prune = usePruneDockerNetworks(workspaceId)
  const [search, setSearch] = useState("")
  const [owner, setOwner] = useState<OwnerFilter>("all")
  const [deleting, setDeleting] = useState<DockerHostNetwork | null>(null)
  const [pruning, setPruning] = useState(false)
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState<number>(DEFAULT_PAGE_SIZE)

  const all = useMemo(() => data?.items ?? [], [data])
  const visible = useMemo(() => {
    const query = search.trim().toLowerCase()
    return all.filter(
      (n) =>
        matchesOwner(n, owner) &&
        (!query ||
          `${n.name} ${n.id} ${n.containers.map((c) => c.container).join(" ")}`
            .toLowerCase()
            .includes(query))
    )
  }, [all, owner, search])
  const unused = all.filter((n) => n.unused)
  const pools = data?.addressPools
  const poolsLow =
    pools != null && pools.subnets > 0 && pools.used >= pools.subnets * POOL_WARNING_RATIO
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
        description={`Networks on ${host?.name ?? "this host"} and the containers on each. A network no container uses (running or stopped) is unused; Docker's and TimeOps' own are kept.`}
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
              disabled={!data || unused.length === 0 || prune.isPending}
              onClick={() => setPruning(true)}
            >
              <Icon name="delete" data-icon="inline-start" />
              Remove unused networks{data ? ` (${unused.length})` : ""}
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

      {pools && (
        <p className="shrink-0 text-xs text-muted-foreground">
          Address pools:{" "}
          <span className={poolsLow ? "font-medium text-warning" : "text-subtle-foreground"}>
            {pools.used} of {pools.subnets} subnets used
          </span>
          {pools.configured ? " (pools set on the daemon)" : " (Docker's built-in pools)"}
        </p>
      )}
      {poolsLow && pools && (
        <ErrorBanner
          tone="warning"
          title={
            pools.used >= pools.subnets
              ? "Address pools are used up"
              : "Address pools are running out"
          }
          message={[
            `${pools.used} of ${pools.subnets} subnets are taken. When none is left, Docker cannot create a network, so applying a new app fails.`,
            unused.length > 0
              ? `Remove the ${unused.length} unused network${unused.length === 1 ? "" : "s"} to free subnets.`
              : null,
            pools.configured
              ? null
              : "To give the host 256 subnets, run the docker provisioning profile with its address_pool input on this server.",
          ]
            .filter(Boolean)
            .join(" ")}
          className="shrink-0"
        />
      )}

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
              <TableHead className="w-12">
                <span className="sr-only">Actions</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading ? (
              <LoadingSkeleton type="table" columns={COLUMNS} actions twoLineName />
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
                      n.unused ? (
                        <ToneBadge tone="muted">Unused</ToneBadge>
                      ) : (
                        <span className="text-muted-foreground">None</span>
                      )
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
                  <TableCell className="text-right align-top">
                    <DropdownMenu>
                      <DropdownMenuTrigger
                        render={
                          <Button
                            variant="ghost"
                            size="icon-sm"
                            aria-label={`Actions for ${n.name}`}
                          />
                        }
                      >
                        <Icon name="more" />
                      </DropdownMenuTrigger>
                      <DropdownMenuContent align="end" className="w-60">
                        {n.protected ? (
                          <div className="px-2 py-1.5 text-xs text-muted-foreground">
                            {managedByLabel(n.managedBy)}: never deleted from TimeOps.
                          </div>
                        ) : n.containers.length > 0 ? (
                          <div className="px-2 py-1.5 text-xs text-muted-foreground">
                            In use: delete its containers first (stopped ones count).
                          </div>
                        ) : null}
                        <DropdownMenuItem
                          variant="destructive"
                          disabled={!n.unused || remove.isPending}
                          onClick={() => setDeleting(n)}
                        >
                          <Icon name="delete" />
                          Delete
                        </DropdownMenuItem>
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
        open={deleting !== null}
        onOpenChange={(open) => !open && setDeleting(null)}
        onConfirm={() =>
          deleting &&
          remove.mutate({ hostId, id: deleting.id }, { onSettled: () => setDeleting(null) })
        }
        title={`Delete network ${deleting?.name ?? ""}`}
        description={
          deleting
            ? `Removes the network from the host; no container uses it. ${deleteConsequence(deleting)}`
            : ""
        }
        subtitle={deleting ? `Managed by ${managedByLabel(deleting.managedBy)}` : undefined}
        confirmLabel="Delete network"
        pendingLabel="Deleting…"
        isPending={remove.isPending}
        destructive
        confirmText={deleting?.name}
      />
      <ConfirmDialog
        open={pruning}
        onOpenChange={setPruning}
        onConfirm={() =>
          prune.mutate(hostId, {
            onSuccess: (result) =>
              toast.success(
                result.deleted.length === 0
                  ? "No unused network to remove"
                  : `Removed ${result.deleted.length} network${result.deleted.length === 1 ? "" : "s"}`
              ),
            onSettled: () => setPruning(false),
          })
        }
        title="Remove unused networks"
        description={`Removes every network no container uses, read again on the host when you confirm (${unused.length} now: ${unused.map((n) => n.name).join(", ")}). Compose creates an app's network again on its next apply. Docker's and TimeOps' own networks are kept.`}
        confirmLabel="Remove unused networks"
        pendingLabel="Removing…"
        isPending={prune.isPending}
        destructive
      />
    </ListPage>
  )
}
