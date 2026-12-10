import { useState } from "react"

import type { DockerContainerAction, DockerManagedBy } from "@/@types/models"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { useDeleteDockerContainer, useDockerContainerAction } from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { managedByLabel, ownerConsequence } from "@/lib/docker-host"

/** What a container action needs to know: the container and who owns it (for the confirmation's text). */
export type ContainerActionTarget = { name: string; managedBy: DockerManagedBy }
export type ContainerActionKind = DockerContainerAction | "delete"

type Pending = { container: ContainerActionTarget; action: ContainerActionKind }

const verbLabel = (action: ContainerActionKind) =>
  action === "delete"
    ? "Delete"
    : action === "stop"
      ? "Stop"
      : action === "restart"
        ? "Restart"
        : "Start"

/**
 * Start, stop, restart and delete a container of a Docker host, the same way on the host's list and on a container's
 * page: Start runs at once; Stop and Restart confirm; Delete confirms with the name typed. The text says what happens to
 * the owner. Render `dialog` once; call `request` from a button or a menu item.
 */
export function useContainerActions(hostId: string, options?: { onDeleted?: () => void }) {
  const workspaceId = useWorkspaceId()
  const act = useDockerContainerAction(workspaceId)
  const remove = useDeleteDockerContainer(workspaceId)
  const [pending, setPending] = useState<Pending | null>(null)
  const busy = act.isPending || remove.isPending

  const run = (container: ContainerActionTarget, action: ContainerActionKind) => {
    const done = { onSettled: () => setPending(null) }
    if (action === "delete")
      remove.mutate(
        { hostId, name: container.name },
        { ...done, onSuccess: () => options?.onDeleted?.() }
      )
    else act.mutate({ hostId, action, containers: [container.name] }, done)
  }

  const request = (container: ContainerActionTarget, action: ContainerActionKind) => {
    if (action === "start") run(container, action)
    else setPending({ container, action })
  }

  const dialog = (
    <ConfirmDialog
      open={pending !== null}
      onOpenChange={(open) => !open && setPending(null)}
      onConfirm={() => pending && run(pending.container, pending.action)}
      title={pending ? `${verbLabel(pending.action)} ${pending.container.name}` : ""}
      description={
        pending
          ? [
              pending.action === "delete"
                ? "Removes the container (stopped first if it runs). Its named volumes stay."
                : pending.action === "stop"
                  ? "Stops the container (10 seconds to shut down, then killed). It stays stopped until started again."
                  : "Stops the container and starts it again (the same container: saved app changes are not applied).",
              ownerConsequence(
                pending.container.managedBy,
                pending.action === "delete" ? "delete" : "stop"
              ),
            ]
              .filter(Boolean)
              .join(" ")
          : ""
      }
      subtitle={pending ? `Managed by ${managedByLabel(pending.container.managedBy)}` : undefined}
      confirmLabel={pending ? verbLabel(pending.action) : ""}
      pendingLabel="Working…"
      isPending={busy}
      destructive={pending?.action === "delete" || pending?.action === "stop"}
      confirmText={pending?.action === "delete" ? pending.container.name : undefined}
    />
  )

  return { request, busy, dialog }
}
