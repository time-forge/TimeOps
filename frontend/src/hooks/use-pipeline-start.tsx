import { useState } from "react"
import { useNavigate } from "@tanstack/react-router"

import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { useDeployPipelineRun, useStartPipelineRun } from "@/hooks/api/use-pipeline"
import type { ActionOptions } from "@/lib/action"
import { getErrorCode, getErrorDetails, getErrorMessage } from "@/lib/api-response"

const CONFIRMATION_REQUIRED = "ENVIRONMENT_CONFIRMATION_REQUIRED"

/** `pipeline`: run it. `run`: deploy the version that run built, without building. */
type Target = { kind: "pipeline" | "run"; id: string }

/** `names`: still to type, at `index` now. `confirmed`: typed before; the Api names only what is missing. */
type Asking = { target: Target; confirmed: string[]; names: string[]; index: number }

/** The protected environments the Api wants typed, or none when the error is another one. */
const environmentsToConfirm = (error: unknown) =>
  getErrorCode(error) === CONFIRMATION_REQUIRED
    ? (getErrorDetails(error)?.confirmEnvironments ?? [])
    : []

// The dialog asks for the names; every other error is a toast as usual.
const ACTION: ActionOptions = {
  meta: {
    errorMessage: (error) => (environmentsToConfirm(error).length ? "" : getErrorMessage(error)),
  },
}

/**
 * Starts a pipeline, or deploys an earlier version, and opens the new run. The Api knows which protected environments the
 * run deploys to: it answers with their names, the user types each one, and the request is sent again. Render `dialog`.
 */
export function usePipelineStart(workspaceId?: string) {
  const navigate = useNavigate()
  const start = useStartPipelineRun(workspaceId, ACTION)
  const deploy = useDeployPipelineRun(workspaceId, ACTION)
  const [asking, setAsking] = useState<Asking | null>(null)

  const send = (target: Target, confirmEnvironments: string[] = []) =>
    (target.kind === "pipeline" ? start : deploy).mutate(
      { id: target.id, confirmEnvironments },
      {
        onSuccess: (run) => {
          setAsking(null)
          void navigate({ to: "/pipeline-runs/$runId", params: { runId: run.id } })
        },
        onError: (error) => {
          const names = environmentsToConfirm(error)
          setAsking(
            names.length ? { target, confirmed: confirmEnvironments, names, index: 0 } : null
          )
        },
      }
    )

  const isPending = start.isPending || deploy.isPending
  const name = asking?.names[asking.index]
  return {
    start: (pipelineId: string) => send({ kind: "pipeline", id: pipelineId }),
    deploy: (runId: string) => send({ kind: "run", id: runId }),
    isPending,
    dialog: (
      <ConfirmDialog
        key={name} // the typed text starts empty for each name
        open={asking !== null}
        onOpenChange={(open) => !open && setAsking(null)}
        title="Deploy to a protected environment"
        description={`This run changes applications in the protected environment '${name}'.`}
        confirmText={name}
        confirmLabel="Deploy"
        pendingLabel="Starting…"
        isPending={isPending}
        onConfirm={() => {
          if (!asking) return
          if (asking.index + 1 < asking.names.length)
            setAsking({ ...asking, index: asking.index + 1 })
          else send(asking.target, [...asking.confirmed, ...asking.names])
        }}
      />
    ),
  }
}
