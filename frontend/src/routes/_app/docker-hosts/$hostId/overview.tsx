import { useState, type ReactNode } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { LayoutDashboard } from "lucide-react"
import { toast } from "sonner"

import type { DockerHostOverview, DockerUsage } from "@/@types/models"

import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { Button } from "@/components/ui/button"
import { Card, CardAction, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useGetDockerHostList,
  useGetDockerHostOverview,
  useGetDockerNetworks,
  usePruneDockerBuildCache,
  usePruneDockerImages,
  usePruneDockerNetworks,
} from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo, formatBytes } from "@/lib/format"
import { cn } from "@/lib/utils"

export const Route = createFileRoute("/_app/docker-hosts/$hostId/overview")({
  component: DockerHostOverviewPage,
})

/** From these shares of the disk used, the bar turns amber, then red. */
const DISK_WARNING_RATIO = 0.8
const DISK_DANGER_RATIO = 0.9
/** From this share of the address pools used, the page warns (as on the Networks page). */
const POOL_WARNING_RATIO = 0.8

const USAGE_LABELS: Record<string, string> = {
  images: "Images",
  containers: "Containers",
  volumes: "Volumes",
  build_cache: "Build cache",
}

type Cleanup = "images" | "build_cache" | "networks"

/**
 * A Docker host's first page: the disk holding Docker's data (from the server's latest monitoring sample), what Docker
 * takes by kind and what removing the unused frees, and the daemon's facts. Cleanup from here: unused images, build
 * cache, unused networks; volumes are measured on demand (slow) and deleted one by one on their page. Read on open and
 * Refresh only.
 */
function DockerHostOverviewPage() {
  const { hostId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const host = useGetDockerHostList(workspaceId).data?.find((h) => h.id === hostId)
  const [volumes, setVolumes] = useState(false)
  const { data, isLoading, isFetching, error, refetch } = useGetDockerHostOverview(
    workspaceId,
    hostId,
    volumes
  )
  const networks = useGetDockerNetworks(workspaceId, hostId)
  const pruneImages = usePruneDockerImages(workspaceId)
  const pruneCache = usePruneDockerBuildCache(workspaceId)
  const pruneNetworks = usePruneDockerNetworks(workspaceId)
  const [cleanup, setCleanup] = useState<Cleanup | null>(null)
  const unusedNetworks = networks.data?.items.filter((n) => n.unused).length ?? 0

  const confirm = () => {
    const done = { onSettled: () => setCleanup(null) }
    if (cleanup === "images")
      pruneImages.mutate(hostId, {
        ...done,
        onSuccess: (r) =>
          toast.success(
            `Removed ${r.deleted} image${r.deleted === 1 ? "" : "s"}, ${formatBytes(r.reclaimedBytes)} freed`
          ),
      })
    else if (cleanup === "build_cache")
      pruneCache.mutate(hostId, {
        ...done,
        onSuccess: (r) =>
          toast.success(
            `Removed ${r.deleted} build cache entr${r.deleted === 1 ? "y" : "ies"}, ${formatBytes(r.reclaimedBytes)} freed`
          ),
      })
    else if (cleanup === "networks")
      pruneNetworks.mutate(hostId, {
        ...done,
        onSuccess: (r) =>
          toast.success(`Removed ${r.deleted.length} network${r.deleted.length === 1 ? "" : "s"}`),
      })
  }
  const pending = pruneImages.isPending || pruneCache.isPending || pruneNetworks.isPending

  return (
    <div className="flex flex-col gap-5 px-6 pt-5 pb-8">
      <PageHeader
        icon={<LayoutDashboard className="size-6 text-primary" />}
        title={host?.name ?? "Overview"}
        description="How much of the disk Docker takes, what removing the unused frees, and the daemon's facts."
        actions={
          <IconButton
            icon="refresh"
            label="Refresh now"
            variant="outline"
            spin={isFetching}
            onClick={() => {
              void refetch()
              void networks.refetch()
            }}
          />
        }
      />

      {isLoading ? (
        <LoadingSkeleton type="grid" items={3} columns={2} />
      ) : error && !data ? (
        <QueryState isLoading={false} error={error} />
      ) : data ? (
        <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-2">
          <DiskCard overview={data} className="xl:col-span-2" />
          <UsageCard
            hostId={hostId}
            overview={data}
            measuring={volumes && isFetching}
            onMeasure={() => setVolumes(true)}
            onCleanup={setCleanup}
            pending={pending}
          />
          <DaemonCard
            hostId={hostId}
            overview={data}
            unusedNetworks={unusedNetworks}
            onRemoveNetworks={() => setCleanup("networks")}
            pending={pending}
          />
        </div>
      ) : null}

      <ConfirmDialog
        open={cleanup !== null}
        onOpenChange={(open) => !open && setCleanup(null)}
        onConfirm={confirm}
        title={
          cleanup === "images"
            ? "Remove unused images"
            : cleanup === "build_cache"
              ? "Prune build cache"
              : "Remove unused networks"
        }
        description={
          cleanup === "images"
            ? "Removes every image no container uses (tagged ones included). Apps pull what they need again on their next apply."
            : cleanup === "build_cache"
              ? "Removes every build cache entry not in use. The next build of an app takes longer: it starts without cache."
              : `Removes the ${unusedNetworks} network${unusedNetworks === 1 ? "" : "s"} no container uses. Docker's and TimeOps' own networks are kept.`
        }
        confirmLabel={
          cleanup === "images"
            ? "Remove unused images"
            : cleanup === "build_cache"
              ? "Prune build cache"
              : "Remove unused networks"
        }
        pendingLabel="Removing…"
        isPending={pending}
        destructive
      />
    </div>
  )
}

/** Docker's share: the sum of the kinds measured (volumes only once measured). */
const dockerBytes = (usage: DockerUsage[]) => usage.reduce((sum, u) => sum + (u.sizeBytes ?? 0), 0)

/** The filesystem holding Docker's data: used (Docker / other) and free, from the server's latest sample. */
function DiskCard({ overview, className }: { overview: DockerHostOverview; className?: string }) {
  const disk = overview.disk
  return (
    <Card className={className}>
      <CardHeader>
        <CardTitle className="text-sm">Disk</CardTitle>
        <CardAction>
          <Link
            to="/servers/$serverId"
            params={{ serverId: overview.serverId }}
            className="text-xs text-primary hover:underline"
          >
            Server
          </Link>
        </CardAction>
      </CardHeader>
      <CardContent>
        {disk ? (
          <DiskBar
            total={disk.totalBytes}
            used={disk.usedBytes}
            docker={dockerBytes(overview.usage)}
            mountPoint={disk.mountPoint}
            sampledAt={disk.sampledAt}
          />
        ) : (
          <p className="text-xs text-muted-foreground">
            No disk sample yet: the server's monitoring has not read its filesystems. Docker takes{" "}
            <span className="text-foreground">{formatBytes(dockerBytes(overview.usage))}</span>.
          </p>
        )}
      </CardContent>
    </Card>
  )
}

function DiskBar(props: {
  total: number
  used: number
  docker: number
  mountPoint: string
  sampledAt: string
}) {
  const { total, used, mountPoint, sampledAt } = props
  const ratio = total > 0 ? used / total : 0
  // Docker's figure and the sample are read at different times: never more than what the disk says is used.
  const docker = Math.min(props.docker, used)
  const percent = (bytes: number) => (total > 0 ? (bytes / total) * 100 : 0)
  const tone =
    ratio >= DISK_DANGER_RATIO
      ? "bg-destructive"
      : ratio >= DISK_WARNING_RATIO
        ? "bg-warning"
        : "bg-primary"

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-baseline justify-between gap-2 text-xs">
        <span className="text-foreground">
          <span className={cn("font-medium", ratio >= DISK_WARNING_RATIO && "text-warning")}>
            {formatBytes(used)}
          </span>{" "}
          of {formatBytes(total)} used, {formatBytes(Math.max(total - used, 0))} free
        </span>
        <span className="text-muted-foreground">
          <span className="font-mono">{mountPoint}</span> · sampled {formatAgo(sampledAt)}
        </span>
      </div>
      <div className="flex h-2 w-full overflow-hidden rounded-full bg-muted">
        <div className={cn("h-full", tone)} style={{ width: `${percent(docker)}%` }} />
        <div
          className={cn("h-full opacity-40", tone)}
          style={{ width: `${percent(used - docker)}%` }}
        />
      </div>
      <div className="flex flex-wrap gap-4 text-xs text-muted-foreground">
        <Legend className={tone}>
          Docker <span className="text-foreground">{formatBytes(docker)}</span>
        </Legend>
        <Legend className={cn(tone, "opacity-40")}>
          Other <span className="text-foreground">{formatBytes(used - docker)}</span>
        </Legend>
        <Legend className="bg-muted">
          Free <span className="text-foreground">{formatBytes(Math.max(total - used, 0))}</span>
        </Legend>
      </div>
    </div>
  )
}

function Legend({ className, children }: { className: string; children: ReactNode }) {
  return (
    <span className="inline-flex items-center gap-1.5">
      <span className={cn("size-2 rounded-full", className)} />
      {children}
    </span>
  )
}

/** One row per kind: count (in use), size, reclaimable, and the row's action. */
function UsageCard(props: {
  hostId: string
  overview: DockerHostOverview
  measuring: boolean
  onMeasure: () => void
  onCleanup: (cleanup: Cleanup) => void
  pending: boolean
}) {
  const { hostId, overview, measuring, onMeasure, onCleanup, pending } = props
  const action = (u: DockerUsage) => {
    switch (u.kind) {
      case "images":
        return (
          <Button
            variant="outline"
            size="sm"
            disabled={pending || !u.reclaimableBytes}
            onClick={() => onCleanup("images")}
          >
            Remove unused
          </Button>
        )
      case "build_cache":
        return (
          <Button
            variant="outline"
            size="sm"
            disabled={pending || !u.reclaimableBytes}
            onClick={() => onCleanup("build_cache")}
          >
            Prune
          </Button>
        )
      case "volumes":
        return u.sizeBytes == null ? (
          <Button variant="outline" size="sm" disabled={measuring} onClick={onMeasure}>
            {measuring ? "Measuring…" : "Measure"}
          </Button>
        ) : (
          <PageLink hostId={hostId} to="/docker-hosts/$hostId/volumes">
            Volumes
          </PageLink>
        )
      default:
        return (
          <PageLink hostId={hostId} to="/docker-hosts/$hostId/containers">
            Containers
          </PageLink>
        )
    }
  }

  return (
    <Card className="gap-0 pb-0">
      <CardHeader className="pb-3">
        <CardTitle className="text-sm">Docker usage</CardTitle>
      </CardHeader>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead className="px-4">Kind</TableHead>
            <TableHead className="px-4 text-right">Count</TableHead>
            <TableHead className="px-4 text-right">Size</TableHead>
            <TableHead className="px-4 text-right">Reclaimable</TableHead>
            <TableHead className="px-4">
              <span className="sr-only">Actions</span>
            </TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {overview.usage.map((u) => (
            <TableRow key={u.kind}>
              <TableCell className="px-4 text-xs">{USAGE_LABELS[u.kind] ?? u.kind}</TableCell>
              <TableCell className="px-4 text-right text-xs">
                {u.count}
                {/* Unmeasured volumes: Docker did not count which are in use. */}
                {u.sizeBytes != null && (
                  <span className="text-muted-foreground"> ({u.active} in use)</span>
                )}
              </TableCell>
              <TableCell className="px-4 text-right text-xs">
                {u.sizeBytes == null ? (
                  <span className="text-muted-foreground">not measured</span>
                ) : (
                  formatBytes(u.sizeBytes)
                )}
              </TableCell>
              <TableCell className="px-4 text-right text-xs">
                {u.reclaimableBytes == null ? (
                  <span className="text-muted-foreground">—</span>
                ) : (
                  formatBytes(u.reclaimableBytes)
                )}
              </TableCell>
              <TableCell className="px-4 text-right">{action(u)}</TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </Card>
  )
}

function PageLink({
  hostId,
  to,
  children,
}: {
  hostId: string
  to: "/docker-hosts/$hostId/volumes" | "/docker-hosts/$hostId/containers"
  children: ReactNode
}) {
  return (
    <Link to={to} params={{ hostId }} className="text-xs text-primary hover:underline">
      {children}
    </Link>
  )
}

/** The daemon's facts and the address pools' use, with "remove unused networks" when any is unused. */
function DaemonCard(props: {
  hostId: string
  overview: DockerHostOverview
  unusedNetworks: number
  onRemoveNetworks: () => void
  pending: boolean
}) {
  const { hostId, overview, unusedNetworks, onRemoveNetworks, pending } = props
  const d = overview.daemon
  const pools = overview.addressPools
  const poolsLow =
    pools != null && pools.subnets > 0 && pools.used >= pools.subnets * POOL_WARNING_RATIO

  return (
    <Card>
      <CardHeader>
        <CardTitle className="text-sm">Daemon</CardTitle>
      </CardHeader>
      <CardContent className="space-y-3">
        <dl className="divide-y">
          <Fact label="Docker">{d.version || "—"}</Fact>
          <Fact label="Containers">
            {d.containersRunning} running, {d.containersStopped} stopped
            {d.containersPaused > 0 && `, ${d.containersPaused} paused`}
          </Fact>
          <Fact label="Images">{d.images}</Fact>
          <Fact label="OS">{d.os || "—"}</Fact>
          <Fact label="Kernel">{d.kernel || "—"}</Fact>
          <Fact label="CPUs / memory">
            {d.cpus} · {formatBytes(d.memoryBytes)}
          </Fact>
          <Fact label="Storage driver">{d.storageDriver || "—"}</Fact>
          <Fact label="Data directory">
            <span className="font-mono">{d.dataRoot || "—"}</span>
          </Fact>
          <Fact label="Address pools">
            {pools ? (
              <span className="inline-flex flex-wrap items-center gap-2">
                <Link
                  to="/docker-hosts/$hostId/networks"
                  params={{ hostId }}
                  className={cn(
                    "hover:underline",
                    poolsLow ? "font-medium text-warning" : "text-primary"
                  )}
                >
                  {pools.used} of {pools.subnets} subnets used
                </Link>
                <span className="text-muted-foreground">
                  {pools.configured ? "(pools set on the daemon)" : "(Docker's built-in pools)"}
                </span>
              </span>
            ) : (
              <span className="text-muted-foreground">unknown</span>
            )}
          </Fact>
        </dl>
        {unusedNetworks > 0 && (
          <Button variant="outline" size="sm" disabled={pending} onClick={onRemoveNetworks}>
            <Icon name="delete" data-icon="inline-start" />
            Remove unused networks ({unusedNetworks})
          </Button>
        )}
        {poolsLow && pools && (
          <ErrorBanner
            tone="warning"
            title={
              pools.used >= pools.subnets
                ? "Address pools are used up"
                : "Address pools are running out"
            }
            message={`${pools.used} of ${pools.subnets} subnets are taken. When none is left, Docker cannot create a network, so applying a new app fails.`}
          />
        )}
      </CardContent>
    </Card>
  )
}

function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="grid grid-cols-[9rem_1fr] gap-3 py-1.5 text-xs">
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="min-w-0 break-all text-foreground">{children}</dd>
    </div>
  )
}
