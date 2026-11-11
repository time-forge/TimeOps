import { PageHeader } from "@/components/shared/page-header"
import { EmptyState } from "@/components/shared/query-state"

/** Cluster resource pages (nodes, pods, events, …) until TimeOps reads cluster resources (next spec). */
export function ComingWithClusterResources({ title }: { title: string }) {
  return (
    <div className="space-y-5 p-5">
      <PageHeader title={title} />
      <EmptyState
        title="Coming with cluster resources"
        description="TimeOps deploys applications to this cluster today. Reading its nodes, pods, events and other resources comes next."
      />
    </div>
  )
}
