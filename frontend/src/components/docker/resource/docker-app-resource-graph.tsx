import { useCallback } from "react"

import { DockerResourceNodeCard } from "@/components/docker/resource/docker-resource-node-card"
import {
  type GraphCardContext,
  ResourceGraphCanvas,
} from "@/components/shared/resource-graph/resource-graph-canvas"
import {
  DOCKER_NODE_SIZE,
  type DockerGraphNode,
  matchesSearch,
  type ResourceTab,
} from "@/lib/docker-app-graph"

/** The Docker application's Topology view: its resources on the shared graph canvas, one Docker card per node. */
export function DockerAppResourceGraph({
  appName,
  nodes,
  search,
  selectedId,
  onOpen,
}: {
  appName: string
  nodes: DockerGraphNode[]
  search: string
  selectedId: string | null
  onOpen: (node: DockerGraphNode, tab: ResourceTab) => void
}) {
  const renderCard = useCallback(
    (node: DockerGraphNode, context: GraphCardContext) => (
      <DockerResourceNodeCard node={node} context={context} onOpen={onOpen} />
    ),
    [onOpen]
  )
  const isDimmed = useCallback((node: DockerGraphNode) => !matchesSearch(node, search), [search])

  return (
    <ResourceGraphCanvas
      items={nodes}
      nodeSize={DOCKER_NODE_SIZE}
      label={`Topology of ${appName}`}
      renderCard={renderCard}
      selectedId={selectedId}
      isDimmed={isDimmed}
    />
  )
}
