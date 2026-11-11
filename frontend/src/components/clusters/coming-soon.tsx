import { PageHeader } from "@/components/shared/page-header"
import { EmptyState } from "@/components/shared/query-state"

/** Cluster pages listed in the navigation that are not built yet (port forwards, provisioning). */
export function ComingWithClusterResources({ title }: { title: string }) {
  return (
    <div className="space-y-5 p-5">
      <PageHeader title={title} />
      <EmptyState
        title="Coming later"
        description="This page is not built yet. Port forwarding and pod shells come after the resource pages; cluster provisioning pages come with multi-node clusters."
      />
    </div>
  )
}
