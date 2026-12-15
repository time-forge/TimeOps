import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import {
  ArrowLeft,
  Cpu,
  Edit2,
  Folder,
  Key,
  ListChecks,
  Server,
  SquareTerminal,
  Trash2,
} from "lucide-react"
import { toast } from "sonner"

import type { ServerDetail, ServerMetrics } from "@/@types/models"
import { RunProfileSheet } from "@/components/runs/run-profile-sheet"
import { authMethodLabel } from "@/components/servers/auth-method"
import { ConfirmDeleteDialog } from "@/components/servers/confirm-delete-dialog"
import { ServerDialog } from "@/components/servers/server-dialog"
import { ServerStatusBadge } from "@/components/servers/server-status-badge"
import { Fingerprint } from "@/components/servers/fingerprint"
import { Sparkline } from "@/components/servers/sparkline"
import { fullestFilesystem } from "@/components/servers/storage"
import { StorageSection } from "@/components/servers/storage-section"
import { UsageTrack } from "@/components/servers/usage-bar"
import { Button } from "@/components/ui/button"
import { useDeleteServer, useGetServerById } from "@/hooks/api/use-server"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo, formatBytes, formatUptime, percent } from "@/lib/format"

export const Route = createFileRoute("/_app/servers/$serverId")({
  component: ServerDetailPage,
})

const METRIC_CARDS = 5

function ServerDetailPage() {
  const { serverId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data: server, isLoading, error } = useGetServerById(workspaceId, serverId)
  const deleteServer = useDeleteServer(workspaceId)
  const [isEditOpen, setIsEditOpen] = useState(false)
  const [isProvisionOpen, setIsProvisionOpen] = useState(false)
  const [isDeleteOpen, setIsDeleteOpen] = useState(false)

  if (isLoading || (!server && !error)) {
    return (
      <div className="space-y-6 p-6">
        <div className="h-8 w-40 animate-pulse rounded-md bg-muted" />
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-5">
          {Array.from({ length: METRIC_CARDS }).map((_, i) => (
            <div key={i} className="h-24 animate-pulse rounded-xl border bg-card" />
          ))}
        </div>
      </div>
    )
  }

  if (!server) {
    return (
      <div className="flex flex-1 flex-col items-center justify-center space-y-4 p-6 py-20">
        <div className="flex size-12 items-center justify-center rounded-full bg-muted text-muted-foreground">
          <Server className="size-6" />
        </div>
        <div className="text-center">
          <h2 className="text-base font-bold">Server not found</h2>
          <p className="mt-1 text-xs text-muted-foreground">
            The requested machine does not exist or has been removed.
          </p>
        </div>
        <Button render={<Link to="/servers" />}>
          <ArrowLeft data-icon="inline-start" />
          Back to servers list
        </Button>
      </div>
    )
  }

  const confirmDelete = () =>
    deleteServer.mutate(server.id, {
      onSuccess: () => {
        toast.success(`Server ${server.name} deleted`)
        setIsDeleteOpen(false)
        void navigate({ to: "/servers" })
      },
    })

  return (
    <div className="space-y-6 p-6">
      <div className="flex flex-col justify-between gap-4 border-b pb-4 sm:flex-row sm:items-center">
        <div className="space-y-1.5">
          <Link
            to="/servers"
            className="mb-2 flex items-center gap-1.5 text-xs text-muted-foreground transition-colors hover:text-foreground"
          >
            <ArrowLeft className="size-3.5" />
            Servers
          </Link>
          <div className="flex items-center gap-3">
            <h1 className="text-page-title">{server.name}</h1>
            <ServerStatusBadge status={server.status} statusReason={server.statusReason} />
          </div>
          <p className="font-mono text-xs text-muted-foreground">
            {server.username}@{server.host}:{server.port}
          </p>
        </div>
        <div className="flex items-center gap-2.5 self-start sm:self-auto">
          <Button onClick={() => setIsProvisionOpen(true)}>
            <ListChecks data-icon="inline-start" />
            Run profile
          </Button>
          <Button
            variant="outline"
            render={<Link to="/servers/$serverId/terminal" params={{ serverId: server.id }} />}
          >
            <SquareTerminal data-icon="inline-start" />
            Terminal
          </Button>
          <Button
            variant="outline"
            render={<Link to="/files/$serverId" params={{ serverId: server.id }} />}
          >
            <Folder data-icon="inline-start" />
            Files
          </Button>
          <Button variant="outline" onClick={() => setIsEditOpen(true)}>
            <Edit2 data-icon="inline-start" />
            Edit
          </Button>
          <Button variant="destructive" onClick={() => setIsDeleteOpen(true)}>
            <Trash2 data-icon="inline-start" />
            Delete
          </Button>
        </div>
      </div>

      {server.statusReason && server.status !== "ready" && (
        <div className="rounded-lg border border-warning/20 bg-warning/10 p-3 text-xs text-warning">
          {server.statusReason}
        </div>
      )}

      <MetricCards server={server} />
      <HistoryCharts server={server} />

      <StorageSection server={server} />

      <div className="grid grid-cols-1 gap-5 md:grid-cols-2">
        <SystemCard server={server} />
        <ConnectionCard server={server} />
      </div>

      <RunProfileSheet
        open={isProvisionOpen}
        onOpenChange={setIsProvisionOpen}
        workspaceId={workspaceId}
        server={server}
      />
      <ServerDialog
        open={isEditOpen}
        onOpenChange={setIsEditOpen}
        workspaceId={workspaceId}
        server={server}
      />
      <ConfirmDeleteDialog
        open={isDeleteOpen}
        onOpenChange={setIsDeleteOpen}
        onConfirm={confirmDelete}
        serverName={server.name}
        isDeleting={deleteServer.isPending}
      />
    </div>
  )
}

function MetricCard({
  label,
  value,
  children,
}: {
  label: string
  value: React.ReactNode
  children?: React.ReactNode
}) {
  return (
    <div className="space-y-2 rounded-xl border bg-card p-4">
      <span className="text-xs font-medium text-muted-foreground">{label}</span>
      <div className="font-mono text-2xl font-bold tracking-tight">{value}</div>
      {children}
    </div>
  )
}

function MetricCards({ server }: { server: ServerDetail }) {
  const m = server.metrics
  if (!m) {
    return (
      <div className="rounded-xl border bg-card p-6 text-center text-xs text-muted-foreground italic">
        Monitoring metrics pending initial collection sample.
      </div>
    )
  }
  return (
    <div className="grid grid-cols-1 gap-3.5 sm:grid-cols-2 lg:grid-cols-5">
      <MetricCard label="CPU Utilization" value={`${m.cpuPercent}%`}>
        <UsageTrack value={m.cpuPercent} className="h-1.5" />
      </MetricCard>
      <MetricCard label="Memory Usage" value={formatBytes(m.memoryUsedBytes)}>
        <p className="font-mono text-xs text-muted-foreground">
          of {formatBytes(m.memoryTotalBytes)} ({percent(m.memoryUsedBytes, m.memoryTotalBytes)}%)
        </p>
      </MetricCard>
      <DiskCard metrics={m} />
      <MetricCard
        label="System Load Average"
        value={
          <span className="text-base whitespace-nowrap">{`${m.load1} / ${m.load5} / ${m.load15}`}</span>
        }
      >
        <p className="text-xs text-muted-foreground">1m / 5m / 15m intervals</p>
      </MetricCard>
      <MetricCard label="System Uptime" value={formatUptime(m.uptimeSeconds)}>
        <p className="text-xs text-muted-foreground">continuous runtime</p>
      </MetricCard>
    </div>
  )
}

/** Span covered by the samples, e.g. "last 58 min" (retention is set on the Api). */
function historySpan(server: ServerDetail): string {
  const h = server.metricsHistory
  if (h.length < 2) return "latest sample"
  const minutes = Math.max(
    1,
    Math.round((Date.parse(h[h.length - 1].sampledAt) - Date.parse(h[0].sampledAt)) / 60_000)
  )
  return `last ${minutes} min`
}

function HistoryCharts({ server }: { server: ServerDetail }) {
  const history = server.metricsHistory
  if (history.length === 0) return null
  const m = server.metrics
  const span = historySpan(server)
  return (
    <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
      <div className="space-y-3 rounded-xl border bg-card p-5">
        <div className="flex items-center justify-between">
          <span className="text-xs font-semibold">CPU Utilization History ({span})</span>
          <span className="font-mono text-xs font-bold text-primary">{m?.cpuPercent ?? 0}%</span>
        </div>
        <Sparkline values={history.map((s) => s.cpuPercent)} colorClass="text-primary" />
      </div>
      <div className="space-y-3 rounded-xl border bg-card p-5">
        <div className="flex items-center justify-between">
          <span className="text-xs font-semibold">Memory Utilization History ({span})</span>
          <span className="font-mono text-xs font-bold text-warning">
            {m ? percent(m.memoryUsedBytes, m.memoryTotalBytes) : 0}%
          </span>
        </div>
        <Sparkline
          values={history.map((s) => percent(s.memoryUsedBytes, s.memoryTotalBytes))}
          colorClass="text-warning"
        />
      </div>
    </div>
  )
}

function Fact({
  label,
  children,
  title,
}: {
  label: string
  children: React.ReactNode
  title?: string
}) {
  return (
    <div className="min-w-0">
      <span className="block text-xs text-muted-foreground">{label}</span>
      <span className="block truncate" title={title}>
        {children}
      </span>
    </div>
  )
}

function SystemCard({ server }: { server: ServerDetail }) {
  const f = server.facts
  return (
    <div className="space-y-4 rounded-xl border bg-card p-5">
      <div className="flex items-center gap-2 border-b pb-2">
        <Cpu className="size-4 text-primary" />
        <h3 className="text-sm font-semibold">Machine System Facts</h3>
      </div>
      {f ? (
        <div className="grid grid-cols-2 gap-x-4 gap-y-3 text-xs">
          <Fact label="Hostname">
            <span className="font-mono font-medium">{f.hostname}</span>
          </Fact>
          <Fact label="Operating System">
            <span className="font-medium">
              {f.os} {f.osVersion} ({f.arch})
            </span>
          </Fact>
          <Fact label="Kernel" title={f.kernel}>
            <span className="font-mono text-xs">{f.kernel}</span>
          </Fact>
          <Fact label="Processor" title={`${f.cpuModel} (${f.cpuCores} cores)`}>
            {f.cpuModel} ({f.cpuCores} cores)
          </Fact>
          <Fact label="Total RAM">
            <span className="font-mono">{formatBytes(f.memoryTotalBytes)}</span>
          </Fact>
          <Fact label="Root Filesystem">
            <span className="font-mono">{formatBytes(f.diskTotalBytes)}</span>
          </Fact>
          <Fact label="K3s Runtime">
            <span className="font-mono">{f.k3sVersion ?? "not installed"}</span>
          </Fact>
          <Fact label="Docker Engine">
            <span className="font-mono">{f.dockerVersion ?? "not installed"}</span>
          </Fact>
          <div className="col-span-2 border-t pt-1 text-xs text-muted-foreground">
            Facts gathered {formatAgo(f.gatheredAt)}
          </div>
        </div>
      ) : (
        <p className="text-xs text-muted-foreground italic">System facts not yet gathered.</p>
      )}
    </div>
  )
}

function Row({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="flex justify-between gap-3 border-b py-1 last:border-b-0">
      <span className="text-muted-foreground">{label}</span>
      <span className="font-mono">{children}</span>
    </div>
  )
}

function FingerprintRow({ label, value }: { label: string; value: string }) {
  return (
    <div className="flex items-center justify-between gap-3 border-b py-1">
      <span className="text-muted-foreground">{label}</span>
      <Fingerprint value={value} />
    </div>
  )
}

/** The fullest filesystem; the Storage section lists all of them. */
function DiskCard({ metrics }: { metrics: ServerMetrics }) {
  const fs = fullestFilesystem(metrics)
  return (
    <MetricCard
      label={fs.mountPoint === "/" ? "Disk (/)" : `Disk (fullest: ${fs.mountPoint})`}
      value={formatBytes(fs.usedBytes)}
    >
      <p className="font-mono text-xs text-muted-foreground">
        of {formatBytes(fs.totalBytes)} ({percent(fs.usedBytes, fs.totalBytes)}%)
      </p>
    </MetricCard>
  )
}

function ConnectionCard({ server }: { server: ServerDetail }) {
  const c = server.credential
  return (
    <div className="space-y-4 rounded-xl border bg-card p-5">
      <div className="flex items-center gap-2 border-b pb-2">
        <Key className="size-4 text-primary" />
        <h3 className="text-sm font-semibold">SSH Connection &amp; Credentials</h3>
      </div>
      <div className="space-y-3 text-xs">
        <Row label="Auth method">
          <span className="font-semibold uppercase">{authMethodLabel[server.authMethod]}</span>
        </Row>
        <Row label="Credential">{c.name ?? "private to server"}</Row>
        {c.keyFingerprint && (
          <FingerprintRow label={`Credential key (${c.keyAlgorithm})`} value={c.keyFingerprint} />
        )}
        <FingerprintRow
          label={`Trusted host key (${server.hostKey.algorithm})`}
          value={server.hostKey.fingerprint}
        />
        <Row label="Pinned at">{formatAgo(server.hostKey.trustedAt)}</Row>
        <Row label="Last connected">
          {server.lastConnectedAt ? formatAgo(server.lastConnectedAt) : "never"}
        </Row>
      </div>
    </div>
  )
}
