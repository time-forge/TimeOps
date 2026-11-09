import { createFileRoute } from "@tanstack/react-router"
import { CircleCheck, TriangleAlert } from "lucide-react"
import { useState } from "react"

import { PageHeader } from "@/components/shared/page-header"
import { EmptyState, QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { useGetEvents } from "@/hooks/api/use-kube"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/clusters/$clusterId/events")({
  component: EventsPage,
})

function EventsPage() {
  const { clusterId } = Route.useParams()
  const { ns } = Route.useSearch()
  const { data: events, isLoading, error } = useGetEvents(clusterId, ns)
  const [warningsOnly, setWarningsOnly] = useState(false)
  const shown = warningsOnly ? events?.filter((e) => e.type === "Warning") : events

  return (
    <div className="space-y-5 p-5">
      <PageHeader
        title="Events"
        meta={events && <ToneBadge tone="info">{events.length}</ToneBadge>}
        description={ns ? `Namespace: ${ns}` : "All namespaces"}
        actions={
          <>
            <Button
              size="sm"
              variant={warningsOnly ? "ghost" : "secondary"}
              onClick={() => setWarningsOnly(false)}
            >
              All
            </Button>
            <Button
              size="sm"
              variant={warningsOnly ? "secondary" : "ghost"}
              onClick={() => setWarningsOnly(true)}
            >
              Warnings
            </Button>
          </>
        }
      />
      <QueryState isLoading={isLoading} error={error} />
      {shown?.length === 0 && <EmptyState title="No events" />}
      <div className="space-y-2">
        {shown?.map((event) => (
          <div key={event.id} className="flex gap-3 rounded-lg border bg-card p-3">
            {event.type === "Warning" ? (
              <TriangleAlert className="mt-0.5 size-4 shrink-0 text-warning" />
            ) : (
              <CircleCheck className="mt-0.5 size-4 shrink-0 text-success" />
            )}
            <div className="min-w-0 flex-1">
              <p className="font-mono text-xs">
                <span className="font-semibold">{event.reason}</span>{" "}
                <span className="text-muted-foreground">
                  ({event.object}){event.namespace && ` · ns: ${event.namespace}`}
                </span>
              </p>
              <p className="mt-0.5 text-sm">{event.message}</p>
            </div>
            <div className="flex shrink-0 items-start gap-2 font-mono text-xs text-muted-foreground">
              {event.count > 1 && <ToneBadge tone="warning">x{event.count}</ToneBadge>}
              {formatAgo(event.lastSeenAt)}
            </div>
          </div>
        ))}
      </div>
    </div>
  )
}
