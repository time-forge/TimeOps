import { createFileRoute } from "@tanstack/react-router"
import { TriangleAlert } from "lucide-react"

import { Mono } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import { ToneBadge } from "@/components/shared/status"
import { formatAge } from "@/lib/cluster-resource"

export const Route = createFileRoute("/_app/clusters/$clusterId/events")({
  component: EventsPage,
})

function EventsPage() {
  return (
    <ResourceListPage
      kind="events"
      title="Events"
      description="What the cluster reported recently: scheduling, pulls, crashes, probes. Newest first."
      icon={TriangleAlert}
      tone={(e) => (e.type === "Warning" ? "warning" : "info")}
      subline={(e) => (
        <div className="mt-0.5 max-w-xl text-[11px] whitespace-normal text-muted-foreground">
          {e.message}
        </div>
      )}
      searchText={(e) =>
        `${e.reason ?? ""} ${e.message ?? ""} ${e.objectKind ?? ""} ${e.objectName ?? ""}`
      }
      defaultSort={{ sortBy: "lastSeen" }}
      hideAge
      columns={[
        {
          id: "type",
          header: "Type",
          cell: (e) => (
            <ToneBadge tone={e.type === "Warning" ? "warning" : "muted"}>{e.type ?? "—"}</ToneBadge>
          ),
          sort: (e) => e.type ?? "",
        },
        {
          id: "reason",
          header: "Reason",
          cell: (e) => <Mono>{e.reason}</Mono>,
          sort: (e) => e.reason ?? "",
        },
        {
          id: "object",
          header: "Object",
          cell: (e) => (
            <Mono>
              {e.objectKind}/{e.objectName}
            </Mono>
          ),
          sort: (e) => `${e.objectKind}/${e.objectName}`,
        },
        { id: "count", header: "Count", cell: (e) => <Mono>{e.count}</Mono>, sort: (e) => e.count },
        {
          id: "lastSeen",
          header: "Last seen",
          cell: (e) => <Mono muted>{formatAge(e.lastSeenAt)}</Mono>,
          // Newest first when sorted ascending (the default).
          sort: (e) => (e.lastSeenAt ? -new Date(e.lastSeenAt).getTime() : 0),
        },
      ]}
    />
  )
}
