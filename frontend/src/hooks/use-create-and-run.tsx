import { useRef, useState } from "react"

import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { useGetEnvironmentList } from "@/hooks/api/use-environment"
import { CREATE_ACTION_LABELS, type CreateAction } from "@/lib/create-action"

type RunRequest = {
  mode: "plan" | "apply"
  fromRunId: null
  confirmEnvironment: string | null
}

/**
 * What a new application's page does once its form is valid (Kubernetes and Docker alike): `create`, then nothing
 * (`draft`), a plan or an apply run. An apply in a protected environment asks for the environment's name first,
 * **before** anything is created, as Apply does on the application's page; the name goes along as
 * `confirmEnvironment`. A failed create throws to the form (field errors); a run that cannot start is toasted by the
 * global handler and the application's page opens, since the application exists by then.
 */
export function useCreateAndRun({
  workspaceId,
  startRun,
  openRun,
  openApp,
}: {
  workspaceId?: string
  startRun: (appId: string, request: RunRequest) => Promise<{ id: string }>
  openRun: (runId: string) => Promise<void>
  openApp: (appId: string) => Promise<void>
}) {
  const { data: environments, refetch: fetchEnvironments } = useGetEnvironmentList(workspaceId)
  const [confirming, setConfirming] = useState<string | null>(null)
  const answer = useRef<((confirmed: boolean) => void) | null>(null)

  const askName = (name: string) =>
    new Promise<boolean>((resolve) => {
      answer.current = resolve
      setConfirming(name)
    })
  const close = (confirmed: boolean) => {
    answer.current?.(confirmed)
    answer.current = null
    setConfirming(null)
  }

  const submit = async (
    action: CreateAction,
    environmentId: string | null | undefined,
    create: () => Promise<{ id: string }>
  ) => {
    // A click before the list arrived still knows whether the environment is protected.
    const list = environments ?? (environmentId ? (await fetchEnvironments()).data : undefined)
    const environment = (list ?? []).find((e) => e.id === environmentId)
    if (action === "apply" && environment?.protected && !(await askName(environment.name))) return
    const app = await create()
    if (action === "draft") return openApp(app.id)
    try {
      const run = await startRun(app.id, {
        mode: action,
        fromRunId: null,
        confirmEnvironment: environment?.name ?? null,
      })
      await openRun(run.id)
    } catch {
      await openApp(app.id)
    }
  }

  const confirmDialog = (
    <ConfirmDialog
      open={confirming !== null}
      onOpenChange={(open) => !open && close(false)}
      title={`Create and apply in ${confirming ?? ""}`}
      description={`${confirming ?? ""} is a protected environment: the application is created and deployed at once. Type its name.`}
      confirmLabel={CREATE_ACTION_LABELS.apply}
      confirmText={confirming ?? undefined}
      onConfirm={() => close(true)}
    />
  )

  return { submit, confirmDialog }
}
