import { useNavigate } from "@tanstack/react-router"
import { Boxes, Check, ChevronsUpDown, Container, House } from "lucide-react"

import type { HealthStatus } from "@/@types/models"
import { StatusDot, ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useGetDockerHostList } from "@/hooks/api/use-docker"
import { useRuntimeMode } from "@/hooks/api/use-navigation-settings"
import { useClusterContext } from "@/hooks/use-cluster-context"
import { useDockerHostContext } from "@/hooks/use-docker-host-context"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { clusterHealth } from "@/lib/cluster"
import { dockerHostHealth } from "@/lib/docker-host"
import { showsRuntime } from "@/lib/runtime-mode"

/**
 * Header switch between the global level ("Home"), one Docker host and one cluster. Lists the runtimes the workspace
 * shows (Settings → Navigation), and the one of the open page when a link led to a hidden one.
 */
export function ContextSwitcher() {
  const clusterId = useClusterContext()
  const hostId = useDockerHostContext()
  const workspaceId = useWorkspaceId()
  const mode = useRuntimeMode(workspaceId)
  const navigate = useNavigate()
  const showDocker = showsRuntime(mode, "docker") || Boolean(hostId)
  const showClusters = showsRuntime(mode, "kubernetes") || Boolean(clusterId)
  const { data: hosts = [] } = useGetDockerHostList(showDocker ? workspaceId : undefined)
  const { data: clusters = [] } = useGetClusterList(showClusters ? workspaceId : undefined)
  const host = hosts.find((h) => h.id === hostId)
  const cluster = clusters.find((c) => c.id === clusterId)

  return (
    <DropdownMenu>
      <DropdownMenuTrigger
        render={<Button variant="outline" size="sm" className="max-w-64 gap-2 sm:min-w-48" />}
      >
        {cluster ? (
          <>
            <StatusDot status={clusterHealth(cluster.status)} />
            <span className="truncate">{cluster.name}</span>
            <ToneBadge tone="warning" className="uppercase">
              k3s
            </ToneBadge>
          </>
        ) : host ? (
          <>
            <StatusDot status={dockerHostHealth(host)} />
            <span className="truncate">{host.name}</span>
            <ToneBadge tone="info">Docker</ToneBadge>
          </>
        ) : (
          <>
            <House />
            <span>Home</span>
          </>
        )}
        <ChevronsUpDown className="ml-auto opacity-60" />
      </DropdownMenuTrigger>
      <DropdownMenuContent className="w-64">
        <DropdownMenuItem onClick={() => navigate({ to: "/" })}>
          <House />
          Home
          {!clusterId && !hostId && <Check className="ml-auto" />}
        </DropdownMenuItem>
        {showDocker && (
          <>
            <DropdownMenuSeparator />
            <DropdownMenuGroup>
              <DropdownMenuLabel>Docker hosts</DropdownMenuLabel>
              {hosts.map((h) => (
                <ContextItem
                  key={h.id}
                  name={h.name}
                  status={dockerHostHealth(h)}
                  selected={h.id === hostId}
                  onClick={() =>
                    navigate({ to: "/docker-hosts/$hostId/overview", params: { hostId: h.id } })
                  }
                />
              ))}
              <DropdownMenuItem onClick={() => navigate({ to: "/docker-hosts" })}>
                <Container />
                All Docker hosts
              </DropdownMenuItem>
            </DropdownMenuGroup>
          </>
        )}
        {showClusters && (
          <>
            <DropdownMenuSeparator />
            <DropdownMenuGroup>
              <DropdownMenuLabel>Clusters</DropdownMenuLabel>
              {clusters.map((c) => (
                <ContextItem
                  key={c.id}
                  name={c.name}
                  status={clusterHealth(c.status)}
                  selected={c.id === clusterId}
                  onClick={() =>
                    navigate({ to: "/clusters/$clusterId", params: { clusterId: c.id } })
                  }
                />
              ))}
              <DropdownMenuItem onClick={() => navigate({ to: "/clusters" })}>
                <Boxes />
                All clusters
              </DropdownMenuItem>
            </DropdownMenuGroup>
          </>
        )}
      </DropdownMenuContent>
    </DropdownMenu>
  )
}

function ContextItem({
  name,
  status,
  selected,
  onClick,
}: {
  name: string
  status: HealthStatus
  selected: boolean
  onClick: () => void
}) {
  return (
    <DropdownMenuItem onClick={onClick}>
      <StatusDot status={status} />
      <span className="truncate">{name}</span>
      {selected && <Check className="ml-auto" />}
    </DropdownMenuItem>
  )
}
