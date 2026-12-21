import { useState } from "react"
import { Link } from "@tanstack/react-router"

import type { PipelineRunStep, Run, RunStep } from "@/@types/models"
import { RunLog } from "@/components/runs/run-log"
import { Icon } from "@/components/shared/icons"
import { Button } from "@/components/ui/button"
import { useGetBuildById } from "@/hooks/api/use-build"
import { useGetDockerAppRunById } from "@/hooks/api/use-docker"
import { isActive } from "@/hooks/api/use-run"
import { useRunLog } from "@/hooks/use-run-log"

type ChildProps = { workspaceId: string; runId: string; label: string }

/** The log of one step: that of the build or the application runs it started, or why there is none. */
export function PipelineStepLog({
  workspaceId,
  step,
}: {
  workspaceId: string
  step?: PipelineRunStep
}) {
  const [picked, setPicked] = useState<string | null>(null)
  const children = step?.children ?? []
  // The newest one until the user picks: a deploy step applies its applications one after the other.
  const child = children.find((c) => c.runId === picked) ?? children.at(-1)
  const ChildLog = child?.kind === "docker_app" ? DockerRunLog : BuildLog

  return (
    <div className="flex min-h-80 flex-col overflow-hidden rounded-xl border bg-card">
      {children.length > 1 && (
        <div className="flex flex-wrap gap-1 border-b p-1.5">
          {children.map((c) => (
            <Button
              key={c.runId}
              size="sm"
              variant={c === child ? "secondary" : "ghost"}
              aria-pressed={c === child}
              onClick={() => setPicked(c.runId)}
            >
              {c.label}
            </Button>
          ))}
        </div>
      )}
      {child ? (
        // A new terminal per run: lines of another one never mix in.
        <ChildLog
          key={child.runId}
          workspaceId={workspaceId}
          runId={child.runId}
          label={child.label}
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

const LINK_CLASS = "ml-auto shrink-0 text-muted-foreground hover:text-foreground hover:underline"

function BuildLog({ workspaceId, runId, label }: ChildProps) {
  const { data } = useGetBuildById(workspaceId, runId)
  return (
    <ChildRunLog kind="build" {...{ workspaceId, runId, label, data }}>
      <Link to="/builds/$runId" params={{ runId }} className={LINK_CLASS}>
        Open build
      </Link>
    </ChildRunLog>
  )
}

function DockerRunLog({ workspaceId, runId, label }: ChildProps) {
  const { data } = useGetDockerAppRunById(workspaceId, runId)
  return (
    <ChildRunLog kind="docker" {...{ workspaceId, runId, label, data }}>
      <Link to="/docker-app-runs/$runId" params={{ runId }} className={LINK_CLASS}>
        Open run
      </Link>
    </ChildRunLog>
  )
}

function ChildRunLog({
  workspaceId,
  runId,
  label,
  kind,
  data,
  children,
}: ChildProps & {
  kind: "build" | "docker"
  data?: { run: Pick<Run, "status"> & { logTruncated: boolean }; steps: RunStep[] }
  children: React.ReactNode
}) {
  const live = data ? isActive(data.run) : false
  const lines = useRunLog(workspaceId, runId, live, kind)

  return (
    <>
      <div className="flex h-9 items-center gap-2 border-b px-3 text-xs">
        <Icon name="logs" className="size-3.5 text-muted-foreground" />
        <span className="truncate font-mono font-semibold">{label}</span>
        {live && <span className="size-1.5 animate-pulse rounded-full bg-success" />}
        {data?.run.logTruncated && <span className="text-warning">truncated</span>}
        {children}
      </div>
      <div className="min-h-0 flex-1 p-2">
        <RunLog lines={lines} steps={data?.steps ?? []} />
      </div>
    </>
  )
}
