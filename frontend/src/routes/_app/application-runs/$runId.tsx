import { useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { ArrowLeft, FileCode2, RotateCcw, ScrollText, Square } from "lucide-react"

import { ObjectActionBadge, RunModeBadge } from "@/components/apps/app-run-badges"
import { RunLog } from "@/components/runs/run-log"
import { StepStatusIcon } from "@/components/runs/run-status"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { UsedVariables } from "@/components/runs/used-variables"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { CompactPagination } from "@/components/shared/data-list"
import { RunStatusBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useCancelAppRun,
  useGetAppById,
  useGetAppRunById,
  useStartAppRun,
} from "@/hooks/api/use-app"
import { isActive } from "@/hooks/api/use-run"
import { useRunLog } from "@/hooks/use-run-log"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo, formatDuration } from "@/lib/format"

/** Objects per page: the table has no scrollbar of its own next to the page's. */
const OBJECT_PAGE = 10

export const Route = createFileRoute("/_app/application-runs/$runId")({
  component: AppRunPage,
})

function AppRunPage() {
  const { runId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data, isLoading } = useGetAppRunById(workspaceId, runId)
  const cancel = useCancelAppRun(workspaceId)
  const start = useStartAppRun(workspaceId)
  const [confirmCancel, setConfirmCancel] = useState(false)
  const [viewSource, setViewSource] = useState(false)
  const [confirmRunAgain, setConfirmRunAgain] = useState(false)
  const [objectPage, setObjectPage] = useState(1)
  // Its environment decides whether "Run again" (an apply) asks for the environment's name.
  const { data: app } = useGetAppById(workspaceId, data?.run.appId)
  const live = data ? isActive(data.run) : false
  const lines = useRunLog(workspaceId, runId, live, "application")

  if (isLoading || !workspaceId)
    return <div className="p-6 text-xs text-muted-foreground">Loading run…</div>
  if (!data) {
    return (
      <div className="space-y-3 p-6">
        <p className="text-sm font-semibold">Run not found</p>
        <Button variant="outline" render={<Link to="/applications" />}>
          <ArrowLeft data-icon="inline-start" />
          Back to applications
        </Button>
      </div>
    )
  }

  const { run, steps, objects, snapshot, warnings, secretVersions, variableGroups, variables } =
    data
  const runAgain = () =>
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
          setConfirmRunAgain(false)
          setObjectPage(1)
          void navigate({ to: "/application-runs/$runId", params: { runId: next.id } })
        },
      }
    )
  const objectPages = Math.max(1, Math.ceil(objects.length / OBJECT_PAGE))
  const shownPage = Math.min(objectPage, objectPages)
  const shownObjects = objects.slice((shownPage - 1) * OBJECT_PAGE, shownPage * OBJECT_PAGE)
  const usedSecrets = Object.entries(secretVersions)
  const plan = run.mode === "plan"
  const source = snapshot.sourceType === "yaml" ? snapshot.yaml : snapshot.valuesYaml

  return (
    <div className="flex h-full flex-col gap-4 p-6">
      <div className="flex flex-col justify-between gap-3 border-b pb-4 sm:flex-row sm:items-center">
        <div className="space-y-1.5">
          <Link
            to="/applications/$appId"
            params={{ appId: run.appId }}
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
          >
            <ArrowLeft className="size-3.5" />
            {run.appName}
          </Link>
          <div className="flex flex-wrap items-center gap-2.5">
            <h1 className="text-page-title">
              {run.appName}{" "}
              <span className="font-mono text-base text-subtle-foreground">{run.namespace}</span>
            </h1>
            <RunModeBadge mode={run.mode} />
            <RunStatusBadge status={run.status} />
          </div>
          <p className="text-xs text-muted-foreground">
            by {run.triggeredBy} · queued {formatAgo(run.queuedAt)}
            {run.startedAt && ` · ${formatDuration(run.startedAt, run.finishedAt)}`} ·{" "}
            {run.countCreated} create · {run.countUpdated} update · {run.countUnchanged} unchanged ·{" "}
            {run.countConflict} conflict · {run.countPruned} {plan ? "prune" : "removed"}
            {run.revision !== null && ` · revision ${run.revision}`}
          </p>
          {run.commitSha && (
            <p className="text-xs text-muted-foreground">
              Commit <span className="font-mono">{run.commitSha.slice(0, 7)}</span>
              {run.commitRef && (
                <span className="font-mono"> ({run.commitRef.replace("refs/heads/", "")})</span>
              )}
              {run.commitSubject && ` · ${run.commitSubject}`}
              {run.sourcePath && <span className="font-mono"> · {run.sourcePath}</span>}
            </p>
          )}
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
            disabled={snapshot.sourceUnreadable}
            onClick={() => setViewSource(true)}
          >
            <FileCode2 data-icon="inline-start" />
            {snapshot.sourceType === "yaml" ? "View YAML" : "View values"}
          </Button>
          {/* A plan with conflicts would fail on apply: fix the conflicts (or allow adoption) first. */}
          {!live &&
            run.mode !== "uninstall" &&
            !snapshot.sourceUnreadable &&
            !(plan && run.countConflict > 0) && (
              <Button
                variant="outline"
                disabled={start.isPending}
                onClick={() =>
                  app?.environment?.protected ? setConfirmRunAgain(true) : runAgain()
                }
              >
                <RotateCcw data-icon="inline-start" />
                {plan ? "Apply this plan" : "Apply again"}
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

      {warnings.length > 0 && (
        <div
          role="status"
          className="rounded-lg border border-warning/30 bg-warning/10 p-3 text-xs text-warning"
        >
          <p className="font-semibold">Warnings</p>
          <ul className="mt-1 list-disc space-y-0.5 pl-4">
            {warnings.map((w) => (
              <li key={w}>{w}</li>
            ))}
          </ul>
        </div>
      )}

      <div className="grid flex-1 grid-cols-1 gap-4 lg:grid-cols-[18rem_1fr]">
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
              A plan is a server-side dry run: the cluster can change before you apply.
            </p>
          )}
        </div>

        <div className="flex min-w-0 flex-col gap-4">
          <div className="shrink-0 overflow-hidden rounded-xl border bg-card">
            <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
              <span className="font-semibold">Objects</span>
              <span className="font-mono text-xs text-muted-foreground">{objects.length}</span>
              {data.objectsTruncated && <span className="text-warning">truncated</span>}
            </div>
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead className="px-3">Action</TableHead>
                  <TableHead className="px-3">Kind</TableHead>
                  <TableHead className="px-3">Name</TableHead>
                  <TableHead className="px-3">Changes</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {objects.length === 0 && (
                  <TableRow className="hover:bg-transparent">
                    <TableCell colSpan={4} className="px-3 py-4 text-center text-muted-foreground">
                      {live ? "Objects appear when the plan finishes." : "No objects."}
                    </TableCell>
                  </TableRow>
                )}
                {shownObjects.map((o) => (
                  <TableRow key={o.key}>
                    <TableCell className="px-3">
                      <ObjectActionBadge action={o.action} />
                    </TableCell>
                    <TableCell className="px-3 font-mono">{o.kind}</TableCell>
                    <TableCell className="px-3 font-mono">
                      {o.namespace ? `${o.namespace}/` : ""}
                      {o.name}
                    </TableCell>
                    <TableCell className="px-3 whitespace-normal text-subtle-foreground">
                      {o.changedPaths.length > 0 && (
                        <span className="font-mono">{o.changedPaths.join(", ")}</span>
                      )}
                      {o.message && <span className="block">{o.message}</span>}
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
            <CompactPagination page={shownPage} pages={objectPages} onPageChange={setObjectPage} />
          </div>

          <div className="flex min-h-96 flex-1 flex-col overflow-hidden rounded-xl border bg-card">
            <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
              <ScrollText className="size-3.5 text-muted-foreground" />
              <span className="font-semibold">Log</span>
              {live && <span className="size-1.5 animate-pulse rounded-full bg-success" />}
              {run.logTruncated && <span className="text-warning">truncated</span>}
              <span className="ml-auto font-mono text-xs text-muted-foreground">
                {lines.length} lines
              </span>
            </div>
            {/* Out of the flow: the log fills the card and never stretches the page. */}
            <div className="relative min-h-0 flex-1">
              <div className="absolute inset-2">
                <RunLog lines={lines} steps={steps} />
              </div>
            </div>
          </div>
        </div>
      </div>

      <Sheet open={viewSource} onOpenChange={setViewSource}>
        <SheetContent side="right" className="w-full gap-3 p-4 data-[side=right]:sm:max-w-3xl">
          <div>
            <SheetTitle className="font-mono text-sm">
              {snapshot.sourceType === "yaml"
                ? "Manifests"
                : snapshot.sourceType === "git"
                  ? `${run.sourcePath ?? "/"} @ ${run.commitSha?.slice(0, 7) ?? run.sourceRevision ?? ""}`
                  : `${snapshot.chart ?? snapshot.repoUrl} ${snapshot.version ?? ""}`}
            </SheetTitle>
            <SheetDescription className="text-xs">
              {snapshot.sourceType === "yaml"
                ? "The YAML this run deployed."
                : snapshot.sourceType === "git"
                  ? "Values this run used (on top of the chart's own values and value files)."
                  : `Values this run used (${snapshot.repoUrl}).`}
              {snapshot.managedSecretName &&
                ` Managed Secret ${snapshot.managedSecretName}: ${snapshot.managedSecretKeys.join(", ")}.`}
            </SheetDescription>
          </div>
          <div className="min-h-0 flex-1">
            <YamlEditor value={source ?? ""} readOnly />
          </div>
        </SheetContent>
      </Sheet>
      <ConfirmDialog
        open={confirmRunAgain}
        onOpenChange={setConfirmRunAgain}
        title={`Apply ${run.appName} again`}
        description={`${app?.environment?.name ?? ""} is a protected environment: type its name to apply this run's source again.`}
        confirmLabel="Apply"
        confirmText={app?.environment?.name}
        pendingLabel="Starting…"
        isPending={start.isPending}
        onConfirm={runAgain}
      />
      <ConfirmDialog
        open={confirmCancel}
        onOpenChange={setConfirmCancel}
        destructive
        title="Cancel run"
        description="The run stops after the current request. Objects already applied stay applied in the cluster."
        confirmLabel="Cancel run"
        pendingLabel="Cancelling…"
        isPending={cancel.isPending}
        onConfirm={() => cancel.mutate(runId, { onSuccess: () => setConfirmCancel(false) })}
      />
    </div>
  )
}
