import { useState } from "react"
import { Lock } from "lucide-react"
import { toast } from "sonner"

import type { ResourceKind } from "@/@types/models"
import { ManagedWarning } from "@/components/cluster-resources/managed-warning"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { QueryState } from "@/components/shared/query-state"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { Spinner } from "@/components/ui/spinner"
import { useGetResourceYaml, useReplaceResource } from "@/hooks/api/use-cluster-resource"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { KIND_INFO } from "@/lib/cluster-resource"

const CONFLICT = "CLUSTER_RESOURCE_CONFLICT"

type Target = { name: string; namespace?: string | null }

/**
 * View or edit an object's YAML (port of the reference's YamlEditorModal). Saving replaces the object conditionally
 * on the version that was opened: a change made meanwhile is reported, never overwritten.
 */
export function YamlDialog({
  clusterId,
  kind,
  target,
  onOpenChange,
}: {
  clusterId: string
  kind: ResourceKind
  target: Target | null
  onOpenChange: (open: boolean) => void
}) {
  return (
    <Dialog open={target !== null} onOpenChange={onOpenChange}>
      <DialogContent className="flex h-[85vh] flex-col gap-3 sm:max-w-4xl">
        {/* Mounted only while open: the edit starts from the loaded YAML each time. */}
        {target && (
          <YamlBody
            clusterId={clusterId}
            kind={kind}
            target={target}
            onClose={() => onOpenChange(false)}
          />
        )}
      </DialogContent>
    </Dialog>
  )
}

function YamlBody({
  clusterId,
  kind,
  target,
  onClose,
}: {
  clusterId: string
  kind: ResourceKind
  target: Target
  onClose: () => void
}) {
  const workspaceId = useWorkspaceId()
  const info = KIND_INFO[kind]
  const { data, isLoading, error, refetch } = useGetResourceYaml(
    workspaceId,
    clusterId,
    kind,
    target.name,
    target.namespace
  )
  // The editor shows the error next to the YAML (conflict, invalid).
  const replace = useReplaceResource(workspaceId, clusterId, { meta: { skipErrorToast: true } })
  const [draft, setDraft] = useState<string | null>(null)
  const text = draft ?? data?.yaml ?? ""
  const readOnly = data?.readOnly ?? true
  const changed = draft !== null && draft !== data?.yaml
  const conflict = getErrorCode(replace.error) === CONFLICT

  const save = () => {
    if (!data) return
    replace.mutate(
      {
        kind,
        name: target.name,
        namespace: target.namespace,
        yaml: text,
        resourceVersion: data.resourceVersion,
      },
      {
        onSuccess: () => {
          toast.success(`${info.kind} ${target.name} saved`)
          onClose()
        },
      }
    )
  }

  const reload = async () => {
    replace.reset()
    setDraft(null)
    await refetch()
  }

  return (
    <>
      <DialogHeader>
        <DialogTitle className="flex items-center gap-2 font-mono text-sm">
          {info.kind}: {target.namespace ? `${target.namespace}/` : ""}
          {target.name}
          {data?.readOnly && (
            <span className="flex items-center gap-1 font-sans text-xs font-normal text-muted-foreground">
              <Lock className="size-3" /> read-only
            </span>
          )}
        </DialogTitle>
        <DialogDescription>
          {readOnly
            ? kind === "secrets"
              ? "Secret values are hidden: TimeOps shows key names and sizes only."
              : `${info.kind} objects cannot be changed from TimeOps.`
            : kind === "secrets"
              ? "Values under data are base64, as stored. Opening this YAML is recorded in the audit log; the Detail sheet edits values as plain text."
              : "Saving replaces the object. Status and managed fields are left out and kept by the cluster."}
        </DialogDescription>
      </DialogHeader>

      {data?.appId && !readOnly && <ManagedWarning appId={data.appId} appName={data.appName} />}

      <div className="min-h-0 flex-1">
        {isLoading || error ? (
          <QueryState isLoading={isLoading} error={error} />
        ) : (
          <YamlEditor value={text} onChange={readOnly ? undefined : setDraft} readOnly={readOnly} />
        )}
      </div>

      {replace.error && (
        <div
          role="alert"
          className="flex items-center justify-between gap-3 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          <span>{getErrorMessage(replace.error)}</span>
          {conflict && (
            <Button variant="outline" size="sm" onClick={() => void reload()}>
              Reload (drops your edit)
            </Button>
          )}
        </div>
      )}

      <DialogFooter>
        <Button variant="outline" onClick={onClose}>
          {readOnly ? "Close" : "Cancel"}
        </Button>
        {!readOnly && (
          <Button onClick={save} disabled={!changed || replace.isPending}>
            {replace.isPending && <Spinner data-icon="inline-start" />}
            Save
          </Button>
        )}
      </DialogFooter>
    </>
  )
}
