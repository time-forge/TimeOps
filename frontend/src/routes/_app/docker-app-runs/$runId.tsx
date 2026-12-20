import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { ArrowLeft, FileCode2, RotateCcw, ScrollText, Square } from "lucide-react"

import { ChangesTable, ContainerTable, DockerRunModeBadge } from "@/components/docker/docker-badges"
import { RunLog } from "@/components/runs/run-log"
import { StepStatusIcon } from "@/components/runs/run-status"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { UsedVariables } from "@/components/runs/used-variables"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { RunStatusBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import {
  useCancelDockerAppRun,
  useGetDockerAppById,
  useGetDockerAppRunById,
  useStartDockerAppRun,
} from "@/hooks/api/use-docker"
import { isActive } from "@/hooks/api/use-run"
import { useRunLog } from "@/hooks/use-run-log"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { QUEUED_RUN_NOTE } from "@/lib/docker-runs"
import { formatAgo, formatDuration } from "@/lib/format"

export const Route = createFileRoute("/_app/docker-app-runs/$runId")({
  component: DockerAppRunPage,
})

function DockerAppRunPage() {
  const { runId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const { data, isLoading } = useGetDockerAppRunById(workspaceId, runId)
  // Its environment decides whether applying this plan asks for the environment's name.
  const { data: app } = useGetDockerAppById(workspaceId, data?.run.appId)
  const protectedName = app?.environment?.protected ? app.environment.name : undefined
  const cancel = useCancelDockerAppRun(workspaceId)
  const start = useStartDockerAppRun(workspaceId)
  const navigate = useNavigate()
  const [confirmApply, setConfirmApply] = useState(false)
  const [confirmCancel, setConfirmCancel] = useState(false)
  const [viewCompose, setViewCompose] = useState(false)
  const live = data ? isActive(data.run) : false
  const lines = useRunLog(workspaceId, runId, live, "docker")

  if (isLoading || !workspaceId)
    return <div className="p-6 text-xs text-muted-foreground">Loading run…</div>
  if (!data) {
    return (
      <div className="space-y-3 p-6">
        <p className="text-sm font-semibold">Run not found</p>
        <Button variant="outline" render={<Link to="/docker-apps" />}>
          <ArrowLeft data-icon="inline-start" />
          Back to Docker apps
        </Button>
      </div>
    )
  }

  const { run, steps, changes, containers, compose, secretVersions, variableGroups, variables } =
    data
  const usedSecrets = Object.entries(secretVersions)
  const recreated = changes.filter((c) => c.action === "recreate").length
  const applyThisPlan = () =>
    start.mutate(
      {
        appId: run.appId,
        request: {
          mode: "apply",
          fromRunId: run.id,
          confirmEnvironment: app?.environment?.name ?? null,
        },
      },
      {
        onSuccess: (next) => {
          setConfirmApply(false)
          void navigate({ to: "/docker-app-runs/$runId", params: { runId: next.id } })
        },
      }
    )
  const plan = run.mode === "plan"

  return (
    <div className="flex h-full flex-col gap-4 p-6">
      <div className="flex flex-col justify-between gap-3 border-b pb-4 sm:flex-row sm:items-center">
        <div className="space-y-1.5">
          <Link
            to="/docker-apps/$appId"
            params={{ appId: run.appId }}
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
          >
            <ArrowLeft className="size-3.5" />
            {run.appName}
          </Link>
          <div className="flex flex-wrap items-center gap-2.5">
            <h1 className="text-page-title">{run.appName}</h1>
            <DockerRunModeBadge mode={run.mode} />
            <RunStatusBadge status={run.status} />
          </div>
          <p className="text-xs text-muted-foreground">
            by {run.triggeredBy} · queued {formatAgo(run.queuedAt)}
            {run.startedAt && ` · ${formatDuration(run.startedAt, run.finishedAt)}`}
            {run.revision !== null && ` · revision ${run.revision}`}
          </p>
          {run.status === "queued" && <p className="text-xs text-info">{QUEUED_RUN_NOTE}</p>}
          {usedSecrets.length > 0 && (
            <p className="text-xs text-muted-foreground">
              Secrets:{" "}
              <span className="font-mono">
                {usedSecrets
                  .map(([name, version]) =>
                    variableGroups[name]
                      ? `${name} v${version} (${variableGroups[name]})`
                      : `${name} v${version}`
                  )
                  .join(", ")}
              </span>
            </p>
          )}
          <UsedVariables variables={variables} />
        </div>
        <div className="flex flex-wrap gap-2">
          <Button
            variant="outline"
            disabled={compose === null}
            onClick={() => setViewCompose(true)}
          >
            <FileCode2 data-icon="inline-start" />
            View compose
          </Button>
          {!live && run.mode === "plan" && run.status === "succeeded" && compose !== null && (
            <Button
              variant="outline"
              disabled={start.isPending}
              onClick={() => setConfirmApply(true)}
            >
              <RotateCcw data-icon="inline-start" />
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
              <StepStatusIcon status={step.status} plan={plan} className="mt-0.5" />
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
          {plan && (
            <p className="px-1 pt-2 text-xs text-muted-foreground">
              A plan checks the compose file with docker compose config on the host; nothing
              changes.
            </p>
          )}
        </div>

        <div className="flex min-h-0 flex-col gap-4">
          {run.mode !== "uninstall" && (
            <div className="overflow-hidden rounded-xl border bg-card">
              <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
                <span className="font-semibold">Changes</span>
                <span className="font-mono text-muted-foreground">{changes.length}</span>
                {recreated > 0 && (
                  <span className="text-warning">
                    {recreated} recreated: those services are interrupted during the apply
                  </span>
                )}
              </div>
              <ChangesTable
                changes={changes}
                empty={live ? "Changes appear after the Plan changes step." : "No changes."}
              />
            </div>
          )}
          <div className="overflow-hidden rounded-xl border bg-card">
            <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
              <span className="font-semibold">Containers</span>
              <span className="font-mono text-muted-foreground">{containers.length}</span>
            </div>
            <ContainerTable
              containers={containers}
              empty={live ? "Containers appear when the run finishes." : "No containers."}
            />
          </div>

          <div className="flex min-h-80 flex-1 flex-col overflow-hidden rounded-xl border bg-card">
            <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
              <ScrollText className="size-3.5 text-muted-foreground" />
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
      </div>

      <Sheet open={viewCompose} onOpenChange={setViewCompose}>
        <SheetContent side="right" className="w-full gap-3 p-4 data-[side=right]:sm:max-w-3xl">
          <div>
            <SheetTitle className="font-mono text-sm">compose.yaml</SheetTitle>
            <SheetDescription className="text-xs">The compose file this run used.</SheetDescription>
          </div>
          <div className="min-h-0 flex-1">
            <YamlEditor value={compose ?? ""} readOnly />
          </div>
        </SheetContent>
      </Sheet>
      <ConfirmDialog
        open={confirmApply}
        onOpenChange={setConfirmApply}
        title={`Apply ${run.appName}`}
        description={`Applies this plan's compose file: writes it on the host, pulls the images and starts the services. The host may have changed since the plan; the apply plans again first.${protectedName ? ` ${protectedName} is a protected environment: type its name.` : ""}`}
        confirmLabel="Apply"
        confirmText={protectedName}
        pendingLabel="Starting…"
        isPending={start.isPending}
        onConfirm={applyThisPlan}
      />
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
