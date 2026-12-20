import { useState } from "react"
import { Link, useNavigate } from "@tanstack/react-router"
import { History } from "lucide-react"

import type { AppRun } from "@/@types/models"
import { RunModeBadge } from "@/components/apps/app-run-badges"
import type { AppEnvironment } from "@/@types/models"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { Icon } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
import { RunStatusBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { useGetAppRunList, useStartAppRun } from "@/hooks/api/use-app"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo, formatDuration } from "@/lib/format"

const HISTORY_SIZE = 50

/**
 * Sync and rollback history (reference: History and Rollback modal): the application's runs, newest first. Rollback
 * applies a past apply's snapshot again (source, version, values, groups); the saved source does not change.
 */
export function AppHistoryDialog({
  appId,
  appName,
  currentRevision,
  open,
  onOpenChange,
  environment,
}: {
  appId: string
  appName: string
  currentRevision: number
  /** A protected environment asks for its name before a rollback (an apply). */
  environment?: AppEnvironment | null
  open: boolean
  onOpenChange: (open: boolean) => void
}) {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const runs = useGetAppRunList(workspaceId, { appId, pageSize: HISTORY_SIZE })
  const start = useStartAppRun(workspaceId)
  const [rollingBack, setRollingBack] = useState<AppRun | null>(null)

  const rollback = (run: AppRun) =>
    start.mutate(
      {
        appId,
        request: {
          mode: "apply",
          fromRunId: run.id,
          confirmEnvironment: environment?.name ?? null,
        },
      },
      {
        onSuccess: (next) => {
          setRollingBack(null)
          onOpenChange(false)
          void navigate({ to: "/application-runs/$runId", params: { runId: next.id } })
        },
      }
    )

  return (
    <>
      <Dialog open={open} onOpenChange={onOpenChange}>
        <DialogContent className="flex max-h-[85vh] flex-col sm:max-w-3xl">
          <DialogHeader>
            <DialogTitle className="flex items-center gap-2">
              <History className="size-5 text-primary" />
              Sync and rollback history
            </DialogTitle>
            <DialogDescription>
              Every plan, apply and uninstall of {appName}. Rollback applies a past apply again with
              the source it used; the application's saved source stays as it is, so the next Apply
              deploys that again.
            </DialogDescription>
          </DialogHeader>
          <div className="min-h-0 flex-1 divide-y overflow-y-auto">
            <QueryState isLoading={runs.isLoading} error={runs.error} />
            {runs.data?.items.length === 0 && (
              <p className="py-6 text-center text-sm text-muted-foreground">
                No runs yet. Plan to see what would change.
              </p>
            )}
            {runs.data?.items.map((run) => (
              <div key={run.id} className="flex items-center justify-between gap-3 py-3 text-xs">
                <div className="min-w-0 space-y-1">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="font-mono font-bold text-primary">
                      {run.revision !== null ? `rev ${run.revision}` : "—"}
                    </span>
                    <RunModeBadge mode={run.mode} />
                    <RunStatusBadge status={run.status} />
                    <span className="text-muted-foreground">•</span>
                    <span className="font-semibold">{run.triggeredBy}</span>
                    <span className="text-muted-foreground">•</span>
                    <span
                      className="font-mono text-muted-foreground"
                      title={new Date(run.queuedAt).toLocaleString()}
                    >
                      {formatAgo(run.queuedAt)}
                      {run.startedAt && ` · ${formatDuration(run.startedAt, run.finishedAt)}`}
                    </span>
                  </div>
                  <p className="truncate text-muted-foreground">
                    {run.sourceType === "yaml"
                      ? "YAML"
                      : `${run.chart ?? "chart"} ${run.version ?? ""}`}
                    {run.errorMessage && (
                      <span className="text-destructive"> · {run.errorMessage}</span>
                    )}
                  </p>
                </div>
                <div className="flex shrink-0 items-center gap-1.5">
                  <Button
                    variant="ghost"
                    size="sm"
                    render={<Link to="/application-runs/$runId" params={{ runId: run.id }} />}
                  >
                    <Icon name="logs" data-icon="inline-start" />
                    Open
                  </Button>
                  {run.mode === "apply" &&
                    run.status === "succeeded" &&
                    run.revision !== currentRevision && (
                      <Button
                        variant="outline"
                        size="sm"
                        disabled={start.isPending}
                        onClick={() => setRollingBack(run)}
                      >
                        <Icon name="restart" data-icon="inline-start" />
                        Rollback
                      </Button>
                    )}
                </div>
              </div>
            ))}
          </div>
        </DialogContent>
      </Dialog>
      <ConfirmDialog
        open={rollingBack !== null}
        onOpenChange={(next) => !next && setRollingBack(null)}
        destructive
        title={`Roll back to revision ${rollingBack?.revision ?? ""}`}
        description="Applies that run's source, version, values and variable groups again (variables and secrets resolve to their current values). Objects the current revision added and that one did not have are pruned."
        confirmLabel="Rollback"
        confirmText={environment?.protected ? environment.name : undefined}
        pendingLabel="Starting…"
        isPending={start.isPending}
        onConfirm={() => rollingBack && rollback(rollingBack)}
      />
    </>
  )
}
