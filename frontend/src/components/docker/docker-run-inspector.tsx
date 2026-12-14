import { useState } from "react"
import { Link } from "@tanstack/react-router"

import { ChangesTable, DockerRunModeBadge } from "@/components/docker/docker-badges"
import { RunLog } from "@/components/runs/run-log"
import { StepStatusIcon } from "@/components/runs/run-status"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Icon } from "@/components/shared/icons"
import { RunStatusBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import { useCancelDockerAppRun, useGetDockerAppRunById } from "@/hooks/api/use-docker"
import { isActive } from "@/hooks/api/use-run"
import { useRunLog } from "@/hooks/use-run-log"
import { formatAgo, formatDuration } from "@/lib/format"
import { QUEUED_RUN_NOTE } from "@/lib/docker-runs"

/**
 * One Docker app run inside the app page: summary, cancel, compose snapshot, steps, changes and
 * the live log. The run page (`/docker-app-runs/$runId`) shows the same run full size.
 */
export function DockerRunInspector({ workspaceId, runId }: { workspaceId: string; runId: string }) {
  const { data, isLoading } = useGetDockerAppRunById(workspaceId, runId)
  const cancel = useCancelDockerAppRun(workspaceId)
  const [showCompose, setShowCompose] = useState(false)
  const [confirmCancel, setConfirmCancel] = useState(false)
  const live = data ? isActive(data.run) : false
  const lines = useRunLog(workspaceId, runId, live, "docker")

  if (isLoading || !data)
    return (
      <div className="space-y-4 p-5">
        <Skeleton className="h-6 w-48" />
        <Skeleton className="h-24 w-full" />
        <Skeleton className="h-64 w-full" />
      </div>
    )

  const { run, steps, changes, compose } = data
  const plan = run.mode === "plan"

  return (
    <div className="space-y-5 p-5">
      <div className="flex flex-wrap items-center justify-between gap-4 border-b pb-4">
        <div className="space-y-1">
          <div className="flex items-center gap-2.5">
            <RunStatusBadge status={run.status} />
            <DockerRunModeBadge mode={run.mode} />
            {run.revision !== null && (
              <span className="font-mono text-xs text-subtle-foreground">rev {run.revision}</span>
            )}
          </div>
          <div className="flex flex-wrap items-center gap-2 text-xs text-muted-foreground tabular-nums">
            <span>by {run.triggeredBy}</span>
            <span aria-hidden>·</span>
            <span>queued {formatAgo(run.queuedAt)}</span>
            {run.startedAt && (
              <>
                <span aria-hidden>·</span>
                <span className="font-mono">{formatDuration(run.startedAt, run.finishedAt)}</span>
              </>
            )}
          </div>
          {run.status === "queued" && <p className="text-xs text-info">{QUEUED_RUN_NOTE}</p>}
        </div>
        <div className="flex items-center gap-2">
          {live && (
            <Button variant="destructive" size="sm" onClick={() => setConfirmCancel(true)}>
              <Icon name="stop" data-icon="inline-start" />
              Cancel run
            </Button>
          )}
          <Button
            variant="outline"
            size="sm"
            disabled={compose === null}
            onClick={() => setShowCompose((v) => !v)}
          >
            {showCompose ? "Hide compose" : "Compose snapshot"}
          </Button>
          <Button
            variant="outline"
            size="sm"
            render={<Link to="/docker-app-runs/$runId" params={{ runId }} />}
          >
            <Icon name="external" data-icon="inline-start" />
            Open
          </Button>
        </div>
      </div>

      {run.errorMessage && <ErrorBanner title="Run failed" message={run.errorMessage} />}

      <div className="space-y-2">
        <h3 className="text-xs font-semibold text-muted-foreground">Steps</h3>
        <div className="divide-y rounded-lg border">
          {steps.map((step) => (
            <div
              key={step.id}
              className="flex items-center justify-between gap-4 px-4 py-2.5 text-sm"
            >
              <div className="flex min-w-0 items-center gap-3">
                <StepStatusIcon status={step.status} plan={plan} />
                <span className="w-5 font-mono text-xs text-muted-foreground tabular-nums">
                  {String(step.sequence).padStart(2, "0")}
                </span>
                <span className="truncate font-medium">{step.name}</span>
              </div>
              <span className="max-w-xs shrink-0 truncate text-xs text-muted-foreground">
                {step.message ??
                  (step.durationMs !== null && step.durationMs !== undefined
                    ? `${(step.durationMs / 1000).toFixed(1)}s`
                    : step.status)}
              </span>
            </div>
          ))}
        </div>
      </div>

      {showCompose && compose !== null && (
        <div className="space-y-2">
          <h3 className="text-xs font-semibold text-muted-foreground">Compose snapshot</h3>
          <div className="h-72 overflow-hidden rounded-lg border">
            <YamlEditor value={compose} readOnly />
          </div>
        </div>
      )}

      {run.mode !== "uninstall" && (
        <div className="space-y-2">
          <h3 className="text-xs font-semibold text-muted-foreground">
            Changes <span className="font-mono">{changes.length}</span>
          </h3>
          <div className="overflow-hidden rounded-lg border">
            <ChangesTable
              changes={changes}
              empty={live ? "Changes appear after the Plan changes step." : "No changes."}
            />
          </div>
        </div>
      )}

      <div className="space-y-2">
        <div className="flex items-center gap-2.5">
          <h3 className="text-xs font-semibold text-muted-foreground">Output</h3>
          {live && (
            <span className="inline-flex items-center gap-1.5 text-xs font-medium text-info">
              <span className="size-1.5 animate-pulse rounded-full bg-info" />
              Streaming live
            </span>
          )}
          {run.logTruncated && <span className="text-xs text-warning">truncated</span>}
          <span className="ml-auto font-mono text-xs text-muted-foreground">
            {lines.length} lines
          </span>
        </div>
        <div className="h-96 overflow-hidden rounded-lg border p-2">
          <RunLog lines={lines} steps={steps} />
        </div>
      </div>

      <ConfirmDialog
        open={confirmCancel}
        onOpenChange={setConfirmCancel}
        destructive
        title="Cancel run"
        description="The run stops the current docker command. Containers already started stay on the host."
        confirmLabel="Cancel run"
        pendingLabel="Cancelling…"
        isPending={cancel.isPending}
        onConfirm={() => cancel.mutate(runId, { onSuccess: () => setConfirmCancel(false) })}
      />
    </div>
  )
}
