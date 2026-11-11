import { useState } from "react"
import { toast } from "sonner"

import type { ResourceKind, ResourceMeta } from "@/@types/models"
import { ManagedWarning } from "@/components/cluster-resources/managed-warning"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Spinner } from "@/components/ui/spinner"
import {
  useDeleteResource,
  useRestartWorkload,
  useScaleWorkload,
} from "@/hooks/api/use-cluster-resource"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { KIND_INFO } from "@/lib/cluster-resource"

/** The Api's limit (`WorkloadPatches.MaxReplicas`). */
const MAX_REPLICAS = 1000

const fullName = (meta: ResourceMeta) =>
  meta.namespace ? `${meta.namespace}/${meta.name}` : meta.name

/** Type-to-confirm delete; pods say a controller may replace them, managed objects say the app recreates them. */
export function DeleteResourceDialog({
  clusterId,
  kind,
  target,
  onOpenChange,
  onDeleted,
}: {
  clusterId: string
  kind: ResourceKind
  target: ResourceMeta | null
  onOpenChange: (open: boolean) => void
  /** Called after a successful delete (e.g. to close a detail sheet). */
  onDeleted?: () => void
}) {
  const remove = useDeleteResource(useWorkspaceId(), clusterId)
  const info = KIND_INFO[kind]

  return (
    <ConfirmDialog
      open={target !== null}
      onOpenChange={onOpenChange}
      destructive
      title={`Delete ${info.kind} ${target?.name ?? ""}`}
      description={
        <span className="flex flex-col gap-3">
          <span>
            {kind === "pods"
              ? "The pod stops. If a controller owns it (a Deployment, StatefulSet, Job…), it starts a new one: this is how a pod is restarted."
              : `${info.kind} ${target ? fullName(target) : ""} is deleted from the cluster. Objects it owns are deleted too.`}
          </span>
          {target?.appId && <ManagedWarning appId={target.appId} action="delete" />}
        </span>
      }
      confirmText={target?.name}
      confirmLabel="Delete"
      pendingLabel="Deleting…"
      isPending={remove.isPending}
      onConfirm={() =>
        target &&
        remove.mutate(
          { kind, name: target.name, namespace: target.namespace },
          {
            onSuccess: () => {
              toast.success(`${info.kind} ${target.name} deleted`)
              onOpenChange(false)
              onDeleted?.()
            },
          }
        )
      }
    />
  )
}

/** Rolling restart (`kubectl rollout restart`): new pods replace the old ones one by one. */
export function RestartWorkloadDialog({
  clusterId,
  kind,
  target,
  onOpenChange,
}: {
  clusterId: string
  kind: ResourceKind
  target: ResourceMeta | null
  onOpenChange: (open: boolean) => void
}) {
  const restart = useRestartWorkload(useWorkspaceId(), clusterId)
  const info = KIND_INFO[kind]

  return (
    <ConfirmDialog
      open={target !== null}
      onOpenChange={onOpenChange}
      title={`Restart ${info.kind} ${target?.name ?? ""}`}
      description={
        <span className="flex flex-col gap-3">
          <span>
            Its pods are replaced one by one, following the rollout strategy (what{" "}
            <code className="font-mono">kubectl rollout restart</code> does).
          </span>
          {target?.appId && <ManagedWarning appId={target.appId} />}
        </span>
      }
      confirmLabel="Restart"
      pendingLabel="Restarting…"
      isPending={restart.isPending}
      onConfirm={() =>
        target &&
        restart.mutate(
          { kind, name: target.name, namespace: target.namespace ?? "" },
          {
            onSuccess: () => {
              toast.success(`${info.kind} ${target.name} is restarting`)
              onOpenChange(false)
            },
          }
        )
      }
    />
  )
}

/** Sets the replica count (`kubectl scale`). */
export function ScaleWorkloadDialog({
  clusterId,
  kind,
  target,
  replicas,
  onOpenChange,
}: {
  clusterId: string
  kind: ResourceKind
  target: ResourceMeta | null
  replicas: number
  onOpenChange: (open: boolean) => void
}) {
  return (
    <Dialog open={target !== null} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-md">
        {target && (
          <ScaleBody
            clusterId={clusterId}
            kind={kind}
            target={target}
            replicas={replicas}
            onClose={() => onOpenChange(false)}
          />
        )}
      </DialogContent>
    </Dialog>
  )
}

function ScaleBody({
  clusterId,
  kind,
  target,
  replicas,
  onClose,
}: {
  clusterId: string
  kind: ResourceKind
  target: ResourceMeta
  replicas: number
  onClose: () => void
}) {
  const scale = useScaleWorkload(useWorkspaceId(), clusterId)
  const [value, setValue] = useState(String(replicas))
  const parsed = Number(value)
  const valid =
    value.trim() !== "" && Number.isInteger(parsed) && parsed >= 0 && parsed <= MAX_REPLICAS
  const info = KIND_INFO[kind]

  const submit = (e: React.FormEvent) => {
    e.preventDefault()
    if (!valid) return
    scale.mutate(
      { kind, name: target.name, namespace: target.namespace ?? "", replicas: parsed },
      {
        onSuccess: () => {
          toast.success(`${info.kind} ${target.name} scaled to ${parsed}`)
          onClose()
        },
      }
    )
  }

  return (
    <form onSubmit={submit} className="grid gap-4">
      <DialogHeader>
        <DialogTitle>
          Scale {info.kind} {target.name}
        </DialogTitle>
        <DialogDescription>Currently {replicas} replicas.</DialogDescription>
      </DialogHeader>
      {target.appId && <ManagedWarning appId={target.appId} />}
      <Field data-invalid={!valid}>
        <FieldLabel htmlFor="replicas">Replicas</FieldLabel>
        <Input
          id="replicas"
          type="number"
          min={0}
          max={MAX_REPLICAS}
          value={value}
          onChange={(e) => setValue(e.target.value)}
          aria-invalid={!valid}
          autoFocus
        />
        <FieldDescription>0 stops every pod; at most {MAX_REPLICAS}.</FieldDescription>
        {!valid && <FieldError>Enter a whole number from 0 to {MAX_REPLICAS}.</FieldError>}
      </Field>
      {scale.error && <p className="text-xs text-destructive">{getErrorMessage(scale.error)}</p>}
      <DialogFooter>
        <Button type="button" variant="outline" onClick={onClose}>
          Cancel
        </Button>
        <Button type="submit" disabled={!valid || scale.isPending || parsed === replicas}>
          {scale.isPending && <Spinner data-icon="inline-start" />}
          Scale
        </Button>
      </DialogFooter>
    </form>
  )
}
