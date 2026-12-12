import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"

import { RunLog } from "@/components/runs/run-log"
import { Icon } from "@/components/shared/icons"
import { StepStatusIcon } from "@/components/runs/run-status"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { RunStatusBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import { useCancelBuild, useGetBuildById, useRebuild } from "@/hooks/api/use-build"
import { isActive } from "@/hooks/api/use-run"
import { useRunLog } from "@/hooks/use-run-log"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo, formatBytes, formatDuration } from "@/lib/format"

export const Route = createFileRoute("/_app/builds/$runId")({
  component: BuildPage,
})

const SHORT_SHA = 12

/** One build: steps, the live log (kept across a refresh: stored lines, then the hub), Cancel and Rebuild. */
function BuildPage() {
  const { runId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data, isLoading } = useGetBuildById(workspaceId, runId)
  const cancel = useCancelBuild(workspaceId)
  const rebuild = useRebuild(workspaceId)
  const [confirmCancel, setConfirmCancel] = useState(false)
  const live = data ? isActive(data.run) : false
  const lines = useRunLog(workspaceId, runId, live, "build")

  if (isLoading || !workspaceId)
    return <div className="p-6 text-xs text-muted-foreground">Loading build…</div>
  if (!data) {
    return (
      <div className="space-y-3 p-6">
        <p className="text-sm font-semibold">Build not found</p>
        <Button variant="outline" render={<Link to="/builds" />}>
          <Icon name="back" data-icon="inline-start" />
          Back to builds
        </Button>
      </div>
    )
  }

  const { run, steps } = data
  const source =
    run.sourceKind === "repository"
      ? `${run.repositoryName ?? "?"}@${run.revision ?? "HEAD"}`
      : (run.sourcePath ?? "")
  const startRebuild = () =>
    rebuild.mutate(run.id, {
      onSuccess: (next) => void navigate({ to: "/builds/$runId", params: { runId: next.id } }),
    })

  return (
    <div className="flex h-full flex-col gap-4 p-6">
      <div className="flex flex-col justify-between gap-3 border-b pb-4 sm:flex-row sm:items-center">
        <div className="space-y-1.5">
          <Link
            to="/builds"
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
          >
            <Icon name="back" className="size-3.5" />
            Builds
          </Link>
          <div className="flex flex-wrap items-center gap-2.5">
            <h1 className="font-mono text-page-title">{run.image ?? run.imageName}</h1>
            <RunStatusBadge status={run.status} />
          </div>
          <p className="text-xs text-muted-foreground">
            <span className="font-mono text-subtle-foreground">{source}</span>
            {run.commitSha && (
              <span className="font-mono"> ({run.commitSha.slice(0, SHORT_SHA)})</span>
            )}{" "}
            on {run.dockerHostName} · by {run.triggeredBy} · queued {formatAgo(run.queuedAt)}
            {run.startedAt && ` · ${formatDuration(run.startedAt, run.finishedAt)}`}
          </p>
          <p className="text-xs text-muted-foreground">
            Context <span className="font-mono">{run.contextPath}</span> · Dockerfile{" "}
            <span className="font-mono">{run.dockerfilePath}</span>
            {run.noCache && " · no cache"}
            {run.contextBytes !== null &&
              run.contextBytes !== undefined &&
              ` · ${formatBytes(run.contextBytes)} of context`}
          </p>
          {run.imageId && (
            <p className="truncate font-mono text-xs text-subtle-foreground">{run.imageId}</p>
          )}
        </div>
        <div className="flex flex-wrap gap-2">
          {run.status === "succeeded" && run.imageId && (
            <Button
              variant="outline"
              render={
                <Link
                  to="/docker-hosts/$hostId/images/$imageId"
                  params={{ hostId: run.dockerHostId, imageId: run.imageId }}
                />
              }
            >
              <Icon name="external" data-icon="inline-start" />
              View image
            </Button>
          )}
          {!live && (
            <Button variant="outline" disabled={rebuild.isPending} onClick={startRebuild}>
              {rebuild.isPending ? (
                <Spinner data-icon="inline-start" />
              ) : (
                <Icon name="restart" data-icon="inline-start" />
              )}
              Rebuild
            </Button>
          )}
          {live && (
            <Button variant="destructive" onClick={() => setConfirmCancel(true)}>
              <Icon name="stop" data-icon="inline-start" />
              Cancel build
            </Button>
          )}
        </div>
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
          {steps.length === 0 && (
            <p className="px-1 text-muted-foreground">
              {live ? "Waiting for the worker…" : "No steps ran."}
            </p>
          )}
          {steps.map((step) => (
            <div key={step.id} className="flex items-start gap-2 rounded-md px-1 py-1.5">
              <StepStatusIcon status={step.status} plan={false} className="mt-0.5" />
              <div className="min-w-0 flex-1">
                <p className="truncate font-medium">
                  {step.sequence}. {step.name}
                </p>
                {step.message && <p className="text-xs text-muted-foreground">{step.message}</p>}
              </div>
              {step.durationMs !== null && step.durationMs !== undefined && (
                <span className="font-mono text-xs text-muted-foreground">
                  {(step.durationMs / 1000).toFixed(1)}s
                </span>
              )}
            </div>
          ))}
        </div>

        <div className="flex min-h-80 flex-col overflow-hidden rounded-xl border bg-card">
          <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
            <Icon name="logs" className="size-3.5 text-muted-foreground" />
            <span className="font-semibold">Log</span>
            {live && <span className="size-1.5 animate-pulse rounded-full bg-success" />}
            {run.logTruncated && <span className="text-warning">truncated</span>}
            <span className="ml-auto font-mono text-xs text-muted-foreground">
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
        title="Cancel build"
        description="The build stops on the host; its temporary files there are removed. Layers already built stay in the host's build cache."
        confirmLabel="Cancel build"
        pendingLabel="Cancelling…"
        isPending={cancel.isPending}
        onConfirm={() => cancel.mutate(runId, { onSuccess: () => setConfirmCancel(false) })}
      />
    </div>
  )
}
