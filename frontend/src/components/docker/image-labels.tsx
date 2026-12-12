import { Link } from "@tanstack/react-router"

import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover"
import { builtBy } from "@/lib/build-labels"

/**
 * An image's labels: "TimeOps build" (a link to the build when it is in this workspace) for an image TimeOps built, and
 * the count, which opens every label. Labels are what the image was built with; nothing here is a secret.
 */
export function ImageLabels({
  labels,
  workspaceId,
}: {
  labels: Record<string, string>
  workspaceId: string | undefined
}) {
  const entries = Object.entries(labels).sort(([a], [b]) => a.localeCompare(b))
  const build = builtBy(labels, workspaceId)
  if (entries.length === 0) return <span className="text-muted-foreground">—</span>

  return (
    <div className="flex flex-wrap items-center gap-1.5">
      {build &&
        (build.sameWorkspace ? (
          <Link to="/builds/$runId" params={{ runId: build.buildId }} title="Open the build">
            <ToneBadge tone="info">
              TimeOps build{build.commit ? ` · ${build.commit}` : ""}
            </ToneBadge>
          </Link>
        ) : (
          <span title="Built by TimeOps in another workspace">
            <ToneBadge tone="muted">TimeOps build</ToneBadge>
          </span>
        ))}
      <Popover>
        <PopoverTrigger
          render={<Button variant="link" size="sm" className="px-0 text-xs" />}
        >
          {entries.length} {entries.length === 1 ? "label" : "labels"}
        </PopoverTrigger>
        <PopoverContent align="start" className="w-96 text-xs">
          <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1">
            {entries.map(([key, value]) => (
              <div key={key} className="contents">
                <dt className="font-mono text-muted-foreground">{key}</dt>
                <dd className="font-mono break-all text-subtle-foreground">{value || "—"}</dd>
              </div>
            ))}
          </dl>
        </PopoverContent>
      </Popover>
    </div>
  )
}
