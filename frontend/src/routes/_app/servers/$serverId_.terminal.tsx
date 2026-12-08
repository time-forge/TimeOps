import { Link, createFileRoute } from "@tanstack/react-router"
import { ArrowLeft, SquareTerminal } from "lucide-react"

import { TerminalPanel } from "@/components/terminal/terminal-panel"
import { Button } from "@/components/ui/button"
import { useGetServerById } from "@/hooks/api/use-server"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

// Trailing "_": a page of its own, not rendered inside the server detail page.
export const Route = createFileRoute("/_app/servers/$serverId_/terminal")({
  component: ServerTerminalPage,
})

const HOST_KEY_MISMATCH = "SERVER_HOST_KEY_MISMATCH"

function ServerTerminalPage() {
  const { serverId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const { data: server } = useGetServerById(workspaceId, serverId)
  const address = server ? `${server.username}@${server.host}:${server.port}` : "Server"

  return (
    <div className="flex h-full min-h-0 flex-col gap-4 p-6">
      <div className="space-y-1 border-b pb-4">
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
          <h1 className="text-page-title">Terminal</h1>
        </div>
      </div>

      <TerminalPanel
        target={{ kind: "server", serverId }}
        title={address}
        label={`Terminal on ${server?.name ?? "the server"}`}
        connectingText={`Connecting to ${server?.host ?? "the server"}…`}
        className="min-h-80 flex-1"
        closedActions={(state) =>
          state.errorCode === HOST_KEY_MISMATCH && (
            <Button
              size="sm"
              variant="secondary"
              render={<Link to="/servers/$serverId" params={{ serverId }} />}
            >
              Review server
            </Button>
          )
        }
      />
    </div>
  )
}
