import { useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { ArrowLeft, ScrollText, Square } from "lucide-react"

import { RunLog } from "@/components/runs/run-log"
import { StepStatusIcon } from "@/components/runs/run-status"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { RunStatusBadge, ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { isActive, useCancelRun, useGetRunById } from "@/hooks/api/use-run"
import { useRunLog } from "@/hooks/use-run-log"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo, formatDuration } from "@/lib/format"

export const Route = createFileRoute("/_app/runs/$runId")({
  component: RunPage,
})

function RunPage() {
  const { runId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const { data, isLoading } = useGetRunById(workspaceId, runId)
  const cancel = useCancelRun(workspaceId)
  const [confirmCancel, setConfirmCancel] = useState(false)
  const live = data ? isActive(data.run) : false
  const lines = useRunLog(workspaceId, runId, live)

  if (isLoading || !workspaceId)
    return <div className="p-6 text-xs text-muted-foreground">Loading run…</div>
  if (!data) {
    return (
      <div className="space-y-3 p-6">
        <p className="text-sm font-semibold">Run not found</p>
        <Button variant="outline" render={<Link to="/runs" />}>
          <ArrowLeft data-icon="inline-start" />
          Back to runs
        </Button>
      </div>
    )
  }

  const { run, steps } = data
  const pending = Math.max(0, run.stepCount - steps.length)

  return (
    <div className="flex h-full flex-col gap-4 p-6">
      <div className="flex flex-col justify-between gap-3 border-b pb-4 sm:flex-row sm:items-center">
        <div className="space-y-1.5">
          <Link
            to="/runs"
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
          >
            <ArrowLeft className="size-3.5" />
            Runs
          </Link>
          <div className="flex flex-wrap items-center gap-2.5">
            <h1 className="text-xl font-bold tracking-tight">
              <span className="font-mono">{run.profile}</span> on{" "}
              <Link
                to="/servers/$serverId"
                params={{ serverId: run.serverId }}
                className="hover:underline"
              >
                {run.serverName}
              </Link>
            </h1>
            <RunStatusBadge status={run.status} />
            <ToneBadge tone={run.checkMode ? "info" : "muted"}>
              {run.checkMode ? "plan" : "apply"}
            </ToneBadge>
          </div>
          <p className="text-xs text-muted-foreground">
            by {run.triggeredBy} · queued {formatAgo(run.queuedAt)}
            {run.startedAt && ` · ${formatDuration(run.startedAt, run.finishedAt)}`} · {run.countOk}{" "}
            ok · {run.countChanged} changed · {run.countFailed} failed · {run.countSkipped} skipped
          </p>
        </div>
        {live && (
          <Button variant="destructive" onClick={() => setConfirmCancel(true)}>
            <Square data-icon="inline-start" />
            Cancel run
          </Button>
        )}
      </div>

      {run.errorMessage && (
        <div
          role="alert"
          className="rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {run.errorMessage}
        </div>
      )}

      <div className="grid min-h-0 flex-1 grid-cols-1 gap-4 lg:grid-cols-[18rem_1fr]">
        <div className="space-y-1 rounded-xl border bg-card p-3 text-xs">
          <h3 className="px-1 pb-1 font-semibold">Steps</h3>
          {steps.map((step) => (
            <div key={step.id} className="flex items-start gap-2 rounded-md px-1 py-1.5">
              <StepStatusIcon status={step.status} className="mt-0.5" />
              <div className="min-w-0 flex-1">
                <p className="truncate font-medium">
                  {step.sequence}. {step.name}
                </p>
                {step.message && (
                  <p className="text-[11px] text-muted-foreground">{step.message}</p>
                )}
              </div>
              {step.durationMs !== null && step.durationMs !== undefined && (
                <span className="font-mono text-[10px] text-muted-foreground">
                  {(step.durationMs / 1000).toFixed(1)}s
                </span>
              )}
            </div>
          ))}
          {Array.from({ length: pending }).map((_, i) => (
            <div
              key={`pending-${i}`}
              className="flex items-center gap-2 px-1 py-1.5 text-muted-foreground"
            >
              <StepStatusIcon status="pending" />
              <span>{steps.length + i + 1}. pending</span>
            </div>
          ))}
        </div>

        <div className="flex min-h-80 flex-col overflow-hidden rounded-xl border bg-card">
          <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
            <ScrollText className="size-3.5 text-muted-foreground" />
            <span className="font-semibold">Log</span>
            {live && <span className="size-1.5 animate-pulse rounded-full bg-success" />}
            {run.logTruncated && <span className="text-warning">truncated</span>}
            <span className="ml-auto font-mono text-[10px] text-muted-foreground">
              {lines.length} lines
            </span>
          </div>
          <div className="min-h-0 flex-1 p-2">
            <RunLog lines={lines} steps={steps} />
          </div>
        </div>
      </div>

      <ConfirmDialog
        open={confirmCancel}
        onOpenChange={setConfirmCancel}
        destructive
        title="Cancel run"
        description="The run stops after the current command. Steps already applied stay applied on the server."
        confirmLabel="Cancel run"
        pendingLabel="Cancelling…"
        isPending={cancel.isPending}
        onConfirm={() => cancel.mutate(runId, { onSuccess: () => setConfirmCancel(false) })}
      />
    </div>
  )
}
