import type { AuditEvent } from "@/@types/models"
import { ToneBadge } from "@/components/shared/status"
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet"
import { categoryLabel, formatDetails, outcomeTone } from "@/lib/audit"

/** One audit event in full: who, what, on which object, its details (names only) and the trace id. */
export function AuditEventSheet({
  event,
  onOpenChange,
}: {
  event: AuditEvent | null
  onOpenChange: (open: boolean) => void
}) {
  const details = formatDetails(event?.details)
  return (
    <Sheet open={event !== null} onOpenChange={onOpenChange}>
      <SheetContent className="w-full sm:max-w-lg">
        {event && (
          <>
            <SheetHeader>
              <SheetTitle className="font-mono">{event.action}</SheetTitle>
              <SheetDescription>
                {new Date(event.occurredAt).toLocaleString()} · {categoryLabel(event.category)}
              </SheetDescription>
            </SheetHeader>
            <div className="space-y-4 overflow-y-auto px-4 pb-4 text-xs">
              <dl className="grid grid-cols-[8rem_1fr] gap-x-3 gap-y-2">
                <dt className="text-muted-foreground">Outcome</dt>
                <dd>
                  <ToneBadge tone={outcomeTone[event.outcome] ?? "muted"}>
                    {event.outcome}
                  </ToneBadge>
                </dd>
                <dt className="text-muted-foreground">Actor</dt>
                <dd className="break-all">{event.actorName}</dd>
                <dt className="text-muted-foreground">Object</dt>
                <dd className="break-all">
                  <span className="text-muted-foreground">{event.targetType}</span>{" "}
                  {event.targetName}
                </dd>
                <dt className="text-muted-foreground">Object key</dt>
                <dd className="font-mono break-all">{event.targetKey}</dd>
                {event.clusterId && (
                  <>
                    <dt className="text-muted-foreground">Cluster</dt>
                    <dd>{event.clusterName ?? event.clusterId}</dd>
                  </>
                )}
                {event.traceId && (
                  <>
                    <dt className="text-muted-foreground">Trace id</dt>
                    <dd className="font-mono break-all">{event.traceId}</dd>
                  </>
                )}
              </dl>
              <div>
                <p className="mb-1.5 text-muted-foreground">
                  Details (names only, never secret values)
                </p>
                {details ? (
                  <pre className="overflow-x-auto rounded-md border bg-muted/40 p-3 font-mono text-[11px] whitespace-pre-wrap">
                    {details}
                  </pre>
                ) : (
                  <p className="text-muted-foreground">None</p>
                )}
              </div>
            </div>
          </>
        )}
      </SheetContent>
    </Sheet>
  )
}
