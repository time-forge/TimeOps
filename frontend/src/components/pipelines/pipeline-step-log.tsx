import { Link } from "@tanstack/react-router"

import type { PipelineRunStep } from "@/@types/models"
import { RunLog } from "@/components/runs/run-log"
import { Icon } from "@/components/shared/icons"
import { useGetBuildById } from "@/hooks/api/use-build"
import { isActive } from "@/hooks/api/use-run"
import { useRunLog } from "@/hooks/use-run-log"

/** The log of one step: that of the build it started, or why there is none. */
export function PipelineStepLog({
  workspaceId,
  step,
}: {
  workspaceId: string
  step?: PipelineRunStep
}) {
  const build = step?.children[0]
  return (
    <div className="flex min-h-80 flex-col overflow-hidden rounded-xl border bg-card">
      {build ? (
        // A new terminal per build: lines of another one never mix in.
        <BuildLog
          key={build.runId}
          workspaceId={workspaceId}
          buildId={build.runId}
          label={build.label}
        />
      ) : (
        <p className="p-4 text-xs text-muted-foreground">
          {step?.message ??
            (step?.status === "skipped"
              ? "This step did not run: the run ended before it."
              : "This step has not started yet.")}
        </p>
      )}
    </div>
  )
}

function BuildLog({
  workspaceId,
  buildId,
  label,
}: {
  workspaceId: string
  buildId: string
  label: string
}) {
  const { data } = useGetBuildById(workspaceId, buildId)
  const live = data ? isActive(data.run) : false
  const lines = useRunLog(workspaceId, buildId, live, "build")

  return (
    <>
      <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
        <Icon name="logs" className="size-3.5 text-muted-foreground" />
        <span className="truncate font-mono font-semibold">{label}</span>
        {live && <span className="size-1.5 animate-pulse rounded-full bg-success" />}
        {data?.run.logTruncated && <span className="text-warning">truncated</span>}
        <Link
          to="/builds/$runId"
          params={{ runId: buildId }}
          className="ml-auto shrink-0 text-muted-foreground hover:text-foreground hover:underline"
        >
          Open build
        </Link>
      </div>
      <div className="min-h-0 flex-1 p-2">
        <RunLog lines={lines} steps={data?.steps ?? []} />
      </div>
    </>
  )
}
