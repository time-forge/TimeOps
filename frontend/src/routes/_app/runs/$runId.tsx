import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { useQueryClient } from "@tanstack/react-query"
import { ArrowLeft, FileCode2, Play, ScrollText, Square } from "lucide-react"
import { toast } from "sonner"

import type { Run } from "@/@types/models"
import { RunProfileSheet, type RunProfileInitial } from "@/components/runs/run-profile-sheet"
import { RunLog } from "@/components/runs/run-log"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { StepStatusIcon } from "@/components/runs/run-status"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { RunStatusBadge, ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import { templateQuery } from "@/hooks/api/use-profile"
import { isActive, useCancelRun, useGetRunById, useStartRun } from "@/hooks/api/use-run"
import { useGetServerById } from "@/hooks/api/use-server"
import { useRunLog } from "@/hooks/use-run-log"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { formatAgo, formatDuration, stepCountLabel } from "@/lib/format"

export const Route = createFileRoute("/_app/runs/$runId")({
  component: RunPage,
})

/** How the Api shows a sensitive input of a stored run (the value itself is never kept). */
const MASKED = "****"

function RunPage() {
  const { runId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const { data, isLoading } = useGetRunById(workspaceId, runId)
  const cancel = useCancelRun(workspaceId)
  const [confirmCancel, setConfirmCancel] = useState(false)
  const live = data ? isActive(data.run) : false
  const lines = useRunLog(workspaceId, runId, live)
  const navigate = useNavigate()
  const start = useStartRun(workspaceId)
  const { data: server } = useGetServerById(workspaceId, data?.run.serverId)
  const queryClient = useQueryClient()
  const [applyInitial, setApplyInitial] = useState<RunProfileInitial | null>(null)
  const [viewYaml, setViewYaml] = useState(false)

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
  const canApplyPlan = run.checkMode && run.status === "succeeded"
  const needsSecrets = Object.values(run.inputs).includes(MASKED)

  /**
   * Same YAML (the plan's snapshot; a template by name for plans made before snapshots) and inputs, for real.
   * Sensitive inputs were never stored: the Sheet opens to ask for them again.
   */
  const applyPlan = async (plan: Run, snapshot: string | null) => {
    let yaml = snapshot
    if (yaml === null) {
      try {
        yaml = (await queryClient.fetchQuery(templateQuery(plan.profile))).yaml
      } catch (err) {
        toast.error(getErrorMessage(err))
        return
      }
    }
    const template = snapshot === null ? plan.profile : null
    if (needsSecrets) {
      const inputs = Object.fromEntries(
        Object.entries(plan.inputs).filter(([, value]) => value !== MASKED)
      )
      setApplyInitial({ yaml, inputs, template })
      return
    }
    start.mutate(
      {
        serverId: plan.serverId,
        request: { yaml, inputs: plan.inputs, checkMode: false, profileId: null, template },
      },
      {
        onSuccess: (next) => void navigate({ to: "/runs/$runId", params: { runId: next.id } }),
        // useStartRun skips the global error toast (the dialog shows errors inline): show it here.
        onError: (err) => toast.error(getErrorMessage(err)),
      }
    )
  }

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
            ok · {run.countChanged} {stepCountLabel("changed", run.checkMode)} · {run.countFailed}{" "}
            failed · {run.countSkipped} {stepCountLabel("skipped", run.checkMode)}
          </p>
        </div>
        {data.profileYaml && (
          <Button variant="outline" onClick={() => setViewYaml(true)}>
            <FileCode2 data-icon="inline-start" />
            View YAML
          </Button>
        )}
        {canApplyPlan && (
          <Button
            disabled={start.isPending || (needsSecrets && !server)}
            onClick={() => void applyPlan(run, data.profileYaml ?? null)}
          >
            <Play data-icon="inline-start" />
            Apply this plan
          </Button>
        )}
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
              <StepStatusIcon status={step.status} plan={run.checkMode} className="mt-0.5" />
              <div className="min-w-0 flex-1">
                <p className="truncate font-medium">
                  {step.sequence}. {step.name}
                </p>
                {step.message && (
                  <p className="text-[11px] text-muted-foreground">{step.message}</p>
                )}
              </div>
              {step.status === "changed" && (
                <span className="text-[10px] text-warning">
                  {stepCountLabel("changed", run.checkMode)}
                </span>
              )}
              {step.durationMs !== null && step.durationMs !== undefined && (
                <span className="font-mono text-[10px] text-muted-foreground">
                  {(step.durationMs / 1000).toFixed(1)}s
                </span>
              )}
            </div>
          ))}
          {run.checkMode && (
            <p className="px-1 pt-2 text-[11px] text-muted-foreground">
              Plan is not a guarantee: the server can change before you apply. “Would change” steps
              change the server when applied; “would run” steps cannot be predicted without running
              them.
            </p>
          )}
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

      {server && canApplyPlan && (
        <RunProfileSheet
          open={applyInitial !== null}
          onOpenChange={(next) => !next && setApplyInitial(null)}
          workspaceId={workspaceId}
          server={server}
          initial={applyInitial ?? undefined}
        />
      )}
      {data.profileYaml && (
        <Sheet open={viewYaml} onOpenChange={setViewYaml}>
          <SheetContent side="right" className="w-full gap-3 p-4 data-[side=right]:sm:max-w-3xl">
            <div>
              <SheetTitle className="font-mono text-sm">{run.profile}</SheetTitle>
              <SheetDescription className="text-[11px]">
                The exact YAML this run executed.
              </SheetDescription>
            </div>
            <div className="min-h-0 flex-1">
              <YamlEditor value={data.profileYaml} readOnly />
            </div>
          </SheetContent>
        </Sheet>
      )}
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
