import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import {
  Edit2,
  ExternalLink,
  MoreVertical,
  Plus,
  Search,
  Server,
  SquareTerminal,
  Trash2,
} from "lucide-react"
import { toast } from "sonner"

import type { ServerMetrics, ServerSummary } from "@/@types/models"
import { ConfirmDeleteDialog } from "@/components/servers/confirm-delete-dialog"
import { ServerDialog } from "@/components/servers/server-dialog"
import { ServerStatusBadge } from "@/components/servers/server-status-badge"
import { fullestFilesystem } from "@/components/servers/storage"
import { UsageBar } from "@/components/servers/usage-bar"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useDeleteServer, useGetServerById, useGetServerList } from "@/hooks/api/use-server"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { formatAgo, formatBytes, formatUptime, percent } from "@/lib/format"

export const Route = createFileRoute("/_app/servers/")({
  component: ServersPage,
})

const DEFAULT_SSH_PORT = 22
const SKELETON_ROWS = 4
const COLUMNS = 9

function ServersPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data: servers, isLoading, error } = useGetServerList(workspaceId)
  const deleteServer = useDeleteServer(workspaceId)

  const [search, setSearch] = useState("")
  const [isAddOpen, setIsAddOpen] = useState(false)
  const [editId, setEditId] = useState<string | null>(null)
  const [toDelete, setToDelete] = useState<ServerSummary | null>(null)
  const { data: editServer } = useGetServerById(workspaceId, editId ?? undefined)

  const query = search.trim().toLowerCase()
  const filtered = (servers ?? []).filter(
    (s) =>
      !query ||
      s.name.toLowerCase().includes(query) ||
      s.host.toLowerCase().includes(query) ||
      s.os?.toLowerCase().includes(query)
  )
  const newestSample = (servers ?? [])
    .map((s) => s.metrics?.sampledAt)
    .filter((at): at is string => Boolean(at))
    .sort()
    .at(-1)

  const open = (serverId: string) =>
    void navigate({ to: "/servers/$serverId", params: { serverId } })

  const confirmDelete = () => {
    if (!toDelete) return
    deleteServer.mutate(toDelete.id, {
      onSuccess: () => {
        toast.success(`Server ${toDelete.name} deleted`)
        setToDelete(null)
      },
    })
  }

  return (
    <div className="space-y-5 p-6">
      <div className="flex flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <div className="flex items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">Servers</h1>
            <span className="rounded-full border bg-muted px-2 py-0.5 font-mono text-[11px] text-muted-foreground">
              {servers ? `${servers.length} servers` : "…"}
            </span>
            {newestSample && (
              <span className="ml-2 text-[11px] text-muted-foreground">
                updated {formatAgo(newestSample)}
              </span>
            )}
          </div>
          <p className="mt-1 text-xs text-muted-foreground">Machines TimeOps manages over SSH.</p>
        </div>

        <div className="flex items-center gap-2.5">
          <InputGroup className="w-60">
            <InputGroupAddon>
              <Search />
            </InputGroupAddon>
            <InputGroupInput
              placeholder="Search hostname, IP, OS..."
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
          </InputGroup>
          <Button onClick={() => setIsAddOpen(true)}>
            <Plus data-icon="inline-start" />
            Add Server
          </Button>
        </div>
      </div>

      {error && (
        <div
          role="alert"
          className="rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {getErrorMessage(error)}
        </div>
      )}

      <div className="overflow-hidden rounded-xl border bg-card shadow-sm">
        <Table className="text-xs">
          <TableHeader>
            <TableRow className="bg-muted/50 text-[11px] hover:bg-muted/50">
              <TableHead className="px-4">Server Name</TableHead>
              <TableHead className="px-4">OS &amp; arch</TableHead>
              <TableHead className="px-4">IP Address</TableHead>
              <TableHead className="px-4">Status</TableHead>
              <TableHead className="px-4">CPU Utilization</TableHead>
              <TableHead className="px-4">Memory</TableHead>
              <TableHead className="px-4">Disk</TableHead>
              <TableHead className="px-4">Uptime</TableHead>
              <TableHead className="px-4 text-right">Actions</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {isLoading || !workspaceId ? (
              Array.from({ length: SKELETON_ROWS }).map((_, i) => (
                <TableRow key={i} className="animate-pulse">
                  {Array.from({ length: COLUMNS }).map((__, j) => (
                    <TableCell key={j} className="px-4 py-3.5">
                      <div className="h-4 w-20 rounded bg-muted" />
                    </TableCell>
                  ))}
                </TableRow>
              ))
            ) : filtered.length === 0 ? (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={COLUMNS} className="py-12 text-center text-muted-foreground">
                  <div className="mx-auto max-w-xs space-y-3 whitespace-normal">
                    <div className="mx-auto flex size-10 items-center justify-center rounded-full bg-muted">
                      <Server className="size-5" />
                    </div>
                    <p className="text-sm font-semibold text-foreground">No servers yet</p>
                    <p className="text-xs">
                      {query
                        ? "No servers match your search."
                        : "Add your first Linux machine to manage it with TimeOps."}
                    </p>
                    {!query && <Button onClick={() => setIsAddOpen(true)}>Add server</Button>}
                  </div>
                </TableCell>
              </TableRow>
            ) : (
              filtered.map((server) => (
                <ServerRow
                  key={server.id}
                  server={server}
                  onEdit={() => setEditId(server.id)}
                  onDelete={() => setToDelete(server)}
                  onView={() => open(server.id)}
                  onTerminal={() =>
                    navigate({ to: "/servers/$serverId/terminal", params: { serverId: server.id } })
                  }
                />
              ))
            )}
          </TableBody>
        </Table>
      </div>

      <ServerDialog open={isAddOpen} onOpenChange={setIsAddOpen} workspaceId={workspaceId} />
      <ServerDialog
        open={Boolean(editId && editServer)}
        onOpenChange={(next) => !next && setEditId(null)}
        workspaceId={workspaceId}
        server={editServer}
      />
      <ConfirmDeleteDialog
        open={Boolean(toDelete)}
        onOpenChange={(next) => !next && setToDelete(null)}
        onConfirm={confirmDelete}
        serverName={toDelete?.name ?? ""}
        isDeleting={deleteServer.isPending}
      />
    </div>
  )
}

function ServerRow({
  server,
  onView,
  onTerminal,
  onEdit,
  onDelete,
}: {
  server: ServerSummary
  onView: () => void
  onTerminal: () => void
  onEdit: () => void
  onDelete: () => void
}) {
  const m = server.metrics
  const pending = (
    <span className="font-sans text-[11px] text-muted-foreground italic">metrics pending</span>
  )

  return (
    <TableRow className="group">
      <TableCell className="px-4 py-3">
        <div className="flex items-center gap-2.5">
          <Server className="size-4 shrink-0 text-primary" />
          <Link
            to="/servers/$serverId"
            params={{ serverId: server.id }}
            className="font-semibold transition-colors group-hover:text-primary hover:underline"
          >
            {server.name}
          </Link>
        </div>
      </TableCell>
      <TableCell className="px-4 py-3">
        {server.os ? (
          <div>
            <span className="font-medium">{server.os}</span>
            <span className="block font-mono text-[10px] text-muted-foreground">
              {server.arch ?? "—"}
            </span>
          </div>
        ) : (
          <span className="text-muted-foreground">—</span>
        )}
      </TableCell>
      <TableCell className="px-4 py-3 font-mono text-muted-foreground">
        {server.port === DEFAULT_SSH_PORT ? server.host : `${server.host}:${server.port}`}
      </TableCell>
      <TableCell className="px-4 py-3">
        <ServerStatusBadge status={server.status} statusReason={server.statusReason} />
      </TableCell>
      <TableCell className="px-4 py-3 font-mono">
        {m ? <UsageBar value={m.cpuPercent} /> : pending}
      </TableCell>
      <TableCell className="px-4 py-3 font-mono">
        {m ? <UsageBar value={percent(m.memoryUsedBytes, m.memoryTotalBytes)} /> : pending}
      </TableCell>
      <TableCell className="px-4 py-3 font-mono">
        {m ? <DiskCell metrics={m} /> : pending}
      </TableCell>
      <TableCell className="px-4 py-3 font-mono text-[11px] text-muted-foreground">
        {m ? formatUptime(m.uptimeSeconds) : "—"}
      </TableCell>
      <TableCell className="px-4 py-3 text-right">
        <DropdownMenu>
          <DropdownMenuTrigger
            render={
              <Button variant="ghost" size="icon-sm" aria-label={`Actions for ${server.name}`} />
            }
          >
            <MoreVertical />
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end" className="w-32">
            <DropdownMenuItem onClick={onView}>
              <ExternalLink />
              View
            </DropdownMenuItem>
            <DropdownMenuItem onClick={onTerminal}>
              <SquareTerminal />
              Terminal
            </DropdownMenuItem>
            <DropdownMenuItem onClick={onEdit}>
              <Edit2 />
              Edit
            </DropdownMenuItem>
            <DropdownMenuItem variant="destructive" onClick={onDelete}>
              <Trash2 />
              Delete
            </DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
      </TableCell>
    </TableRow>
  )
}

/** The fullest filesystem (not only "/"): its mount point shows when it is not the root. */
function DiskCell({ metrics }: { metrics: ServerMetrics }) {
  const fs = fullestFilesystem(metrics)
  const others = metrics.filesystems.length - 1
  return (
    <Tooltip>
      <TooltipTrigger render={<div className="w-24 cursor-default" />}>
        <UsageBar value={percent(fs.usedBytes, fs.totalBytes)} className="w-full" />
        {fs.mountPoint !== "/" && (
          <span className="block truncate text-[10px] text-muted-foreground">{fs.mountPoint}</span>
        )}
      </TooltipTrigger>
      <TooltipContent className="font-mono">
        Fullest: {fs.mountPoint} · {formatBytes(fs.usedBytes)} of {formatBytes(fs.totalBytes)}
        {others > 0 && ` (+${others} more)`}
      </TooltipContent>
    </Tooltip>
  )
}
