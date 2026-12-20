import { GitFork, LayoutGrid } from "lucide-react"

import { Tabs, TabsList, TabsTrigger } from "@/components/ui/tabs"
import type { ResourceView } from "@/lib/resource-graph"

/** Topology (graph) or Tree view of an application's resources. */
export function ResourceViewToggle({
  value,
  onValueChange,
}: {
  value: ResourceView
  onValueChange: (view: ResourceView) => void
}) {
  return (
    <Tabs value={value} onValueChange={(next) => onValueChange(next as ResourceView)}>
      <TabsList>
        <TabsTrigger value="graph" className="text-xs">
          <LayoutGrid />
          Topology
        </TabsTrigger>
        <TabsTrigger value="tree" className="text-xs">
          <GitFork />
          Tree view
        </TabsTrigger>
      </TabsList>
    </Tabs>
  )
}
