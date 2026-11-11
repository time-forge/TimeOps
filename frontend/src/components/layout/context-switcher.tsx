import { useNavigate } from "@tanstack/react-router"
import { Boxes, Check, ChevronsUpDown, House } from "lucide-react"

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
import { useClusterContext } from "@/hooks/use-cluster-context"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { clusterHealth } from "@/lib/cluster"

/** Header switch between the global level ("Home") and one cluster. */
export function ContextSwitcher() {
  const clusterId = useClusterContext()
  const navigate = useNavigate()
  const { data: clusters = [] } = useGetClusterList(useWorkspaceId())
  const current = clusters.find((c) => c.id === clusterId)

  return (
    <DropdownMenu>
      <DropdownMenuTrigger
        render={<Button variant="outline" size="sm" className="max-w-64 gap-2" />}
      >
        {current ? (
          <>
            <StatusDot status={clusterHealth(current.status)} />
            <span className="truncate">{current.name}</span>
            <ToneBadge tone="warning" className="uppercase">
              k3s
            </ToneBadge>
          </>
        ) : (
          <>
            <House />
            <span>Home</span>
          </>
        )}
        <ChevronsUpDown className="opacity-60" />
      </DropdownMenuTrigger>
      <DropdownMenuContent className="w-64">
        <DropdownMenuItem onClick={() => navigate({ to: "/" })}>
          <House />
          Home
          {!clusterId && <Check className="ml-auto" />}
        </DropdownMenuItem>
        <DropdownMenuSeparator />
        <DropdownMenuGroup>
          <DropdownMenuLabel>Clusters</DropdownMenuLabel>
          {clusters.map((cluster) => (
            <DropdownMenuItem
              key={cluster.id}
              onClick={() =>
                navigate({ to: "/clusters/$clusterId", params: { clusterId: cluster.id } })
              }
            >
              <StatusDot status={clusterHealth(cluster.status)} />
              <span className="truncate">{cluster.name}</span>
              {cluster.id === clusterId && <Check className="ml-auto" />}
            </DropdownMenuItem>
          ))}
        </DropdownMenuGroup>
        <DropdownMenuSeparator />
        <DropdownMenuItem onClick={() => navigate({ to: "/clusters" })}>
          <Boxes />
          All clusters
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}
