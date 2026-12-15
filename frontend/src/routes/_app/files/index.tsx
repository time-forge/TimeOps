import { useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { ChevronRight, Search, Server } from "lucide-react"

import { ServerStatusBadge } from "@/components/servers/server-status-badge"
import { PageHeader } from "@/components/shared/page-header"
import { EmptyState, QueryState } from "@/components/shared/query-state"
import { Button } from "@/components/ui/button"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import { useGetServerList } from "@/hooks/api/use-server"
import { useDebounced } from "@/hooks/use-debounced"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

export const Route = createFileRoute("/_app/files/")({
  component: ChooseServerPage,
})

/** More servers than this are found with the search box. */
const LISTED_SERVERS = 50
const SEARCH_DEBOUNCE_MS = 300

/** Files needs a server first: choose the one to connect to. */
function ChooseServerPage() {
  const workspaceId = useWorkspaceId()
  const [text, setText] = useState("")
  const search = useDebounced(text.trim(), SEARCH_DEBOUNCE_MS) || undefined
  const { data, isLoading, error } = useGetServerList(workspaceId, {
    pageSize: LISTED_SERVERS,
    search,
  })
  const servers = data?.items ?? []
  const none = data && data.total === 0

  return (
    <div className="space-y-5 px-6 py-5">
      <PageHeader title="Files" description="Choose a server to connect to over SFTP." />

      <div className="mx-auto w-full max-w-2xl space-y-3">
        {(!none || search) && (
          <InputGroup>
            <InputGroupAddon>
              <Search />
            </InputGroupAddon>
            <InputGroupInput
              aria-label="Search servers"
              placeholder="Search name or host..."
              value={text}
              onChange={(event) => setText(event.target.value)}
            />
          </InputGroup>
        )}

        <QueryState isLoading={isLoading || !workspaceId} error={error} />

        {none &&
          (search ? (
            <EmptyState title="No matching servers" />
          ) : (
            <div className="space-y-4 text-center">
              <EmptyState
                title="No servers yet"
                description="Add a server first, then come back to browse its files."
              />
              <Button render={<Link to="/servers" />}>Go to servers</Button>
            </div>
          ))}

        {servers.length > 0 && (
          <ul className="divide-y overflow-hidden rounded-lg border bg-card">
            {servers.map((server) => (
              <li key={server.id}>
                <Link
                  to="/files/$serverId"
                  params={{ serverId: server.id }}
                  className="flex items-center gap-3 px-4 py-3 hover:bg-raised focus-visible:bg-raised"
                >
                  <Server className="size-4 shrink-0 text-primary" />
                  <span className="min-w-0 flex-1">
                    <span className="block truncate text-sm font-semibold">{server.name}</span>
                    <span className="block truncate font-mono text-xs text-muted-foreground">
                      {server.host}
                    </span>
                  </span>
                  <ServerStatusBadge status={server.status} statusReason={server.statusReason} />
                  <ChevronRight className="size-4 shrink-0 text-muted-foreground" />
                </Link>
              </li>
            ))}
          </ul>
        )}
        {data && data.total > servers.length && (
          <p className="text-xs text-muted-foreground">
            Showing {servers.length} of {data.total} servers. Search to find the others.
          </p>
        )}
      </div>
    </div>
  )
}
