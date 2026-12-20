// The Docker application's Overview tab (spec 2026-12-20-docker-app-resource-view-design, decisions 14–14a): its resources (services, containers, networks, volumes, domains) as a Topology graph or a Tree view. Read-only:
// start / stop / restart stay on the Containers tab.
import { Search } from "lucide-react"
import { useCallback, useMemo, useState } from "react"

import type { DockerApp } from "@/@types/models"
import { DockerAppResourceGraph } from "@/components/docker/resource/docker-app-resource-graph"
import { DockerAppResourceTree } from "@/components/docker/resource/docker-app-resource-tree"
import { DockerResourceSheet } from "@/components/docker/resource/docker-resource-sheet"
import { ResourceViewToggle } from "@/components/shared/resource-graph/resource-view-toggle"
import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import { useGetDockerAppStats, useGetDockerDomainList } from "@/hooks/api/use-docker"
import {
  buildDockerGraph,
  type DockerGraphNode,
  type ResourceSelection,
  type ResourceTab,
} from "@/lib/docker-app-graph"
import type { ResourceView } from "@/lib/resource-graph"

const RUNNING = "running"

type Props = {
  workspaceId: string
  app: DockerApp
  refreshing: boolean
  /** Topology or Tree view; kept in the page's URL. */
  view: ResourceView
  onViewChange: (view: ResourceView) => void
  onRefresh: () => void
}

export function DockerAppOverview({
  workspaceId,
  app,
  refreshing,
  view,
  onViewChange,
  onRefresh,
}: Props) {
  const [search, setSearch] = useState("")
  const [selected, setSelected] = useState<ResourceSelection | null>(null)
  const { data: domainList } = useGetDockerDomainList(workspaceId, app.id)
  const anyRunning = app.containers.some((c) => c.state === RUNNING)
  const stats = useGetDockerAppStats(workspaceId, app.id, anyRunning)

  const domains = useMemo(() => domainList?.domains ?? [], [domainList])
  const nodes = useMemo(
    () => buildDockerGraph(app.name, app.containers, domains, stats.data?.containers ?? []),
    [app.name, app.containers, domains, stats.data]
  )

  const open = useCallback(
    (node: DockerGraphNode, tab: ResourceTab) => setSelected({ id: node.id, tab }),
    []
  )

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-3">
          <InputGroup className="w-64">
            <InputGroupAddon>
              <Search />
            </InputGroupAddon>
            <InputGroupInput
              type="search"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Filter resources"
              aria-label="Filter resources"
              className="text-xs"
            />
          </InputGroup>
          {stats.isError && <span className="text-xs text-warning">Stats unavailable</span>}
        </div>
        <div className="flex items-center gap-2">
          <Button variant="outline" size="sm" onClick={onRefresh} disabled={refreshing}>
            <Icon name="refresh" data-icon="inline-start" />
            Refresh
          </Button>
          <ResourceViewToggle value={view} onValueChange={onViewChange} />
        </div>
      </div>

      {app.containers.length === 0 && (
        <p className="text-sm text-muted-foreground">No container seen on the host.</p>
      )}
      {view === "graph" ? (
        <DockerAppResourceGraph
          appName={app.name}
          nodes={nodes}
          search={search}
          selectedId={selected?.id ?? null}
          onOpen={open}
        />
      ) : (
        <DockerAppResourceTree appName={app.name} nodes={nodes} search={search} onOpen={open} />
      )}

      <DockerResourceSheet
        workspaceId={workspaceId}
        dockerHostId={app.dockerHostId}
        nodes={nodes}
        selected={selected}
        onSelect={setSelected}
        onClose={() => setSelected(null)}
      />
    </div>
  )
}
