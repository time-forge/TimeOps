import { useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"

import { PipelineStepLog } from "@/components/pipelines/pipeline-step-log"
import { StepStatusIcon } from "@/components/runs/run-status"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Icon } from "@/components/shared/icons"
import { RunStatusBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import { useCancelPipelineRun, useGetPipelineRunById } from "@/hooks/api/use-pipeline"
import { isActive } from "@/hooks/api/use-run"
import { usePipelineRunLive } from "@/hooks/use-pipeline-run-live"
import { usePipelineStart } from "@/hooks/use-pipeline-start"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo, formatDuration } from "@/lib/format"
import { followedStep } from "@/lib/pipeline"
import { cn } from "@/lib/utils"

export const Route = createFileRoute("/_app/pipeline-runs/$runId")({
  component: PipelineRunPage,
})

const SHORT_SHA = 7

/** One pipeline run: its steps and, next to them, the live log of the one picked (the running one until then). */
function PipelineRunPage() {
  const { runId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const { data, isLoading } = useGetPipelineRunById(workspaceId, runId)
  const cancel = useCancelPipelineRun(workspaceId)
  const start = usePipelineStart(workspaceId)
  const [confirmCancel, setConfirmCancel] = useState(false)
  const [confirmDeploy, setConfirmDeploy] = useState(false)
  const [picked, setPicked] = useState<string | null>(null)
  const live = data ? isActive(data.run) : false
  usePipelineRunLive(workspaceId, runId, live)

  if (isLoading || !workspaceId)
    return <div className="p-6 text-xs text-muted-foreground">Loading run…</div>
  if (!data) {
    return (
      <div className="space-y-3 p-6">
        <p className="text-sm font-semibold">Pipeline run not found</p>
        <Button variant="outline" render={<Link to="/pipelines" />}>
          <Icon name="back" data-icon="inline-start" />
          Back to pipelines
        </Button>
      </div>
    )
  }

  const { run, steps } = data
  const selected = steps.find((s) => s.id === picked) ?? followedStep(steps)
  const deployable = run.status === "succeeded" && steps.some((s) => s.type === "deploy")

  return (
    <div className="flex h-full flex-col gap-4 p-6">
      <div className="flex flex-col justify-between gap-3 border-b pb-4 sm:flex-row sm:items-center">
        <div className="space-y-1.5">
          <Link
            to="/pipelines/$pipelineId"
            params={{ pipelineId: run.pipelineId }}
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
          >
            <Icon name="back" className="size-3.5" />
            {run.pipelineName}
          </Link>
          <div className="flex flex-wrap items-center gap-2.5">
            <h1 className="text-page-title">
              {run.pipelineName} <span className="font-mono">#{run.number}</span>
            </h1>
            <RunStatusBadge status={run.status} />
          </div>
          <p className="text-xs text-muted-foreground">
            Tag <span className="font-mono text-subtle-foreground">{run.tag}</span> on{" "}
            {run.dockerHostName} · by {run.triggeredBy} · queued {formatAgo(run.queuedAt)}
            {run.startedAt && ` · ${formatDuration(run.startedAt, run.finishedAt)}`}
          </p>
          {run.deployOfRunId && (
            <p className="text-xs text-muted-foreground">
              Deploys a version that was already built; nothing is built.{" "}
              <Link
                to="/pipeline-runs/$runId"
                params={{ runId: run.deployOfRunId }}
                className="underline hover:text-foreground"
              >
                Open the run that built it
              </Link>
            </p>
          )}
          <p className="font-mono text-xs text-subtle-foreground">
            {run.sources
              .map(
                (s) => `${s.name} ${s.commit?.slice(0, SHORT_SHA) ?? s.branch ?? "default branch"}`
              )
              .join(" · ")}
          </p>
        </div>
        {live ? (
          <Button variant="destructive" onClick={() => setConfirmCancel(true)}>
            <Icon name="stop" data-icon="inline-start" />
            Cancel run
          </Button>
        ) : (
          <div className="flex gap-2">
            {deployable && (
              <Button
                variant="outline"
                disabled={start.isPending}
                onClick={() => setConfirmDeploy(true)}
              >
                <Icon name="undo" data-icon="inline-start" />
                Deploy this version
              </Button>
            )}
            <Button
              variant="outline"
              disabled={start.isPending}
              onClick={() => start.start(run.pipelineId)}
            >
              {start.isPending ? (
                <Spinner data-icon="inline-start" />
              ) : (
                <Icon name="play" data-icon="inline-start" />
              )}
              {/* A new run builds a new version: not "again" for a run that only deployed an old one. */}
              {run.deployOfRunId ? "Run pipeline" : "Run again"}
            </Button>
          </div>
        )}
      </div>

      {run.errorMessage && <ErrorBanner message={run.errorMessage} />}

      <div className="grid min-h-0 flex-1 grid-cols-1 gap-4 lg:grid-cols-[18rem_1fr]">
        <div className="space-y-1 rounded-xl border bg-card p-3 text-xs">
          <h3 className="px-1 pb-1 font-semibold">Steps</h3>
          {steps.map((step) => (
            <Button
              key={step.id}
              variant="ghost"
              aria-pressed={step.id === selected?.id}
              onClick={() => setPicked(step.id)}
              className={cn(
                "h-auto w-full items-start justify-start gap-2 px-1 py-1.5 text-left text-xs font-normal whitespace-normal",
                step.id === selected?.id && "bg-muted"
              )}
            >
              <StepStatusIcon
                status={step.status === "succeeded" ? "ok" : step.status}
                className="mt-0.5"
              />
              <span className="min-w-0 flex-1">
                <span className="block truncate font-medium">{step.name}</span>
                {step.status === "running" && step.message && (
                  <span className="block text-muted-foreground">{step.message}</span>
                )}
              </span>
              <span className="font-mono text-muted-foreground">
                {step.startedAt ? formatDuration(step.startedAt, step.finishedAt) : step.status}
              </span>
            </Button>
          ))}
        </div>
        <PipelineStepLog workspaceId={workspaceId} step={selected} />
      </div>

      <ConfirmDialog
        open={confirmCancel}
        onOpenChange={setConfirmCancel}
        destructive
        title="Cancel run"
        description="The build or deploy in progress stops and the remaining steps do not run. Images already built stay on the host, and applications already deployed stay as they are now."
        confirmLabel="Cancel run"
        pendingLabel="Cancelling…"
        isPending={cancel.isPending}
        onConfirm={() => cancel.mutate(runId, { onSuccess: () => setConfirmCancel(false) })}
      />
      <ConfirmDialog
        open={confirmDeploy}
        onOpenChange={setConfirmDeploy}
        title="Deploy this version"
        description={
          <>
            A new run deploys tag <span className="font-mono">{run.tag}</span> to the applications
            of this run, with the file this run used. Nothing is built. Only the version goes back:
            the rest of each application is applied as it is saved now, and its data is not changed.
          </>
        }
        confirmLabel="Deploy"
        onConfirm={() => {
          setConfirmDeploy(false)
          start.deploy(run.id)
        }}
      />
      {start.dialog}
    </div>
  )
}
