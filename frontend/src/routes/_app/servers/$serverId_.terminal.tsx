import { useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { ArrowLeft, RotateCw, SquareTerminal } from "lucide-react"

import type { TerminalCloseReason } from "@/@types/models"
import { TerminalView, type TerminalHandle } from "@/components/terminal/terminal-view"
import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import { useGetServerById } from "@/hooks/api/use-server"
import { useTerminal, type TerminalState } from "@/hooks/use-terminal"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { cn } from "@/lib/utils"

// Trailing "_": a page of its own, not rendered inside the server detail page.
export const Route = createFileRoute("/_app/servers/$serverId_/terminal")({
  component: ServerTerminalPage,
})

const HOST_KEY_MISMATCH = "SERVER_HOST_KEY_MISMATCH"

const REASON_TEXT: Record<TerminalCloseReason, string> = {
  exited: "The shell exited.",
  closed: "Session closed.",
  disconnected: "The connection to TimeOps was interrupted.",
  idle: "Closed after a period without input.",
  signed_out: "You signed out.",
  connection_lost: "The connection to the server was lost.",
}

const STATE_LABEL: Record<TerminalState["status"], { label: string; dot: string }> = {
  connecting: { label: "Connecting", dot: "bg-muted-foreground animate-pulse" },
  connected: { label: "Connected", dot: "bg-success" },
  closed: { label: "Closed", dot: "bg-destructive" },
}

function ServerTerminalPage() {
  const { serverId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const { data: server } = useGetServerById(workspaceId, serverId)
  const [view, setView] = useState<TerminalHandle | null>(null)
  const { state, reconnect } = useTerminal(workspaceId, serverId, view)
  const badge = STATE_LABEL[state.status]

  return (
    <div className="flex h-full min-h-0 flex-col gap-4 p-6">
      <div className="flex flex-col justify-between gap-3 border-b pb-4 sm:flex-row sm:items-center">
        <div className="space-y-1">
          <Link
            to="/servers/$serverId"
            params={{ serverId }}
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
          >
            <ArrowLeft className="size-3.5" />
            {server?.name ?? "Server"}
          </Link>
          <div className="flex flex-wrap items-center gap-2.5">
            <SquareTerminal className="size-5 text-muted-foreground" />
            <h1 className="text-xl font-bold tracking-tight">Terminal</h1>
            <span className="flex items-center gap-1.5 rounded-full border px-2 py-0.5 text-[11px] font-medium">
              <span className={cn("size-1.5 rounded-full", badge.dot)} />
              {badge.label}
            </span>
          </div>
          {server && (
            <p className="font-mono text-xs text-muted-foreground">
              {server.username}@{server.host}:{server.port}
            </p>
          )}
        </div>
        {state.status === "closed" && (
          <Button variant="outline" onClick={reconnect} className="self-start sm:self-auto">
            <RotateCw data-icon="inline-start" />
            Reconnect
          </Button>
        )}
      </div>

      <div className="relative min-h-80 flex-1 overflow-hidden rounded-lg border bg-[#09090b] p-2">
        <TerminalView onReady={setView} />
        {state.status === "connecting" && (
          <div className="absolute inset-0 flex items-center justify-center gap-2 text-xs text-zinc-400">
            <Spinner />
            Connecting to {server?.host ?? "the server"}…
          </div>
        )}
        {state.status === "closed" && (
          <ClosedOverlay state={state} serverId={serverId} onReconnect={reconnect} />
        )}
      </div>
    </div>
  )
}

function ClosedOverlay({
  state,
  serverId,
  onReconnect,
}: {
  state: Extract<TerminalState, { status: "closed" }>
  serverId: string
  onReconnect: () => void
}) {
  const message =
    state.errorMessage ?? (state.reason ? REASON_TEXT[state.reason] : "Session closed.")
  return (
    <div className="absolute inset-x-0 bottom-0 flex flex-col gap-2 border-t border-zinc-800 bg-zinc-950/95 p-4 text-sm text-zinc-200 sm:flex-row sm:items-center sm:justify-between">
      <span>{message}</span>
      <div className="flex gap-2">
        {state.errorCode === HOST_KEY_MISMATCH && (
          <Button
            size="sm"
            variant="secondary"
            render={<Link to="/servers/$serverId" params={{ serverId }} />}
          >
            Review server
          </Button>
        )}
        <Button size="sm" variant="secondary" onClick={onReconnect}>
          <RotateCw data-icon="inline-start" />
          Reconnect
        </Button>
      </div>
    </div>
  )
}
