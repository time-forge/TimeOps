import { useState } from "react"
import { toast } from "sonner"

import type { ResourceDetail } from "@/@types/models"
import { ManagedWarning } from "@/components/cluster-resources/managed-warning"
import {
  DATA_KEY_PATTERN,
  DetailEvents,
  DetailProperties,
  DetailSection,
} from "@/components/cluster-resources/resource-detail-parts"
import { DeleteResourceDialog } from "@/components/cluster-resources/resource-dialogs"
import { YamlDialog } from "@/components/cluster-resources/yaml-dialog"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import { Spinner } from "@/components/ui/spinner"
import { Textarea } from "@/components/ui/textarea"
import { useGetResourceDetail, useUpdateConfigMapData } from "@/hooks/api/use-cluster-resource"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { formatBytes } from "@/lib/format"
import { cn } from "@/lib/utils"

const CONFLICT = "CLUSTER_RESOURCE_CONFLICT"

export type ConfigMapTarget = { name: string; namespace: string }

/**
 * A ConfigMap's detail (Lens-style sheet): Properties, Events, Data. Values are shown and edited as plain text (they are
 * not secret); binary keys show their size only and can be removed. Edit opens the YAML, Delete the type-to-confirm dialog.
 */
export function ConfigMapDetailSheet({
  clusterId,
  target,
  onOpenChange,
}: {
  clusterId: string
  target: ConfigMapTarget | null
  onOpenChange: (open: boolean) => void
}) {
  return (
    <Sheet open={target !== null} onOpenChange={onOpenChange}>
      <SheetContent
        side="right"
        showCloseButton={false}
        className="w-full gap-0 data-[side=right]:w-full data-[side=right]:sm:max-w-2xl"
      >
        {/* Mounted only while open: unsaved edits never outlive the sheet. */}
        {target && (
          <ConfigMapDetailBody
            clusterId={clusterId}
            target={target}
            onClose={() => onOpenChange(false)}
          />
        )}
      </SheetContent>
    </Sheet>
  )
}

function ConfigMapDetailBody({
  clusterId,
  target,
  onClose,
}: {
  clusterId: string
  target: ConfigMapTarget
  onClose: () => void
}) {
  const workspaceId = useWorkspaceId()
  const detail = useGetResourceDetail(
    workspaceId,
    clusterId,
    "configmaps",
    target.name,
    target.namespace
  )
  const [yamlOpen, setYamlOpen] = useState(false)
  const [deleting, setDeleting] = useState(false)

  return (
    <>
      <div className="flex items-center gap-1 border-b px-4 py-3">
        <SheetTitle className="flex-1 truncate font-mono text-sm">
          ConfigMap: {target.name}
        </SheetTitle>
        <SheetDescription className="sr-only">
          Properties, events and data of ConfigMap {target.namespace}/{target.name}
        </SheetDescription>
        <IconButton
          icon="refresh"
          label="Refresh"
          spin={detail.isFetching}
          onClick={() => void detail.refetch()}
        />
        <IconButton icon="edit" label="Edit YAML" onClick={() => setYamlOpen(true)} />
        <IconButton
          icon="delete"
          label="Delete ConfigMap"
          tone="danger"
          disabled={!detail.data}
          onClick={() => setDeleting(true)}
        />
        <IconButton icon="close" label="Close" onClick={onClose} />
      </div>

      <div className="min-h-0 flex-1 overflow-y-auto">
        {detail.isLoading || detail.error ? (
          <div className="p-4">
            <QueryState isLoading={detail.isLoading} error={detail.error} />
          </div>
        ) : detail.data ? (
          <>
            <DetailProperties
              detail={detail.data}
              clusterId={clusterId}
              listRoute="/clusters/$clusterId/configmaps"
            />
            <DetailEvents detail={detail.data} />
            {/* Keyed by version: a refreshed detail restarts the form from the cluster's state. */}
            <DataSection
              key={detail.data.resourceVersion}
              clusterId={clusterId}
              target={target}
              detail={detail.data}
              onReload={() => void detail.refetch()}
            />
          </>
        ) : null}
      </div>

      <YamlDialog
        clusterId={clusterId}
        kind="configmaps"
        target={yamlOpen ? target : null}
        onOpenChange={(open) => {
          setYamlOpen(open)
          if (!open) void detail.refetch()
        }}
      />
      <DeleteResourceDialog
        clusterId={clusterId}
        kind="configmaps"
        target={deleting ? (detail.data?.meta ?? null) : null}
        onOpenChange={setDeleting}
        onDeleted={onClose}
      />
    </>
  )
}

type Draft = Record<string, string>

function DataSection({
  clusterId,
  target,
  detail,
  onReload,
}: {
  clusterId: string
  target: ConfigMapTarget
  detail: ResourceDetail
  onReload: () => void
}) {
  const workspaceId = useWorkspaceId()
  const update = useUpdateConfigMapData(workspaceId, clusterId, { meta: { skipErrorToast: true } })
  const [edits, setEdits] = useState<Draft>({})
  const [removed, setRemoved] = useState<Set<string>>(new Set())
  const [added, setAdded] = useState<{ key: string; value: string }[]>([])

  const values = detail.configMap?.values ?? []
  const addedKeys = added.map((a) => a.key.trim())
  const addedInvalid = added.some(
    (a, i) =>
      !DATA_KEY_PATTERN.test(a.key.trim()) ||
      values.some((v) => v.name === a.key.trim() && !removed.has(v.name)) ||
      addedKeys.indexOf(a.key.trim()) !== i
  )
  const changed = Object.keys(edits).length > 0 || removed.size > 0 || added.length > 0
  const conflict = getErrorCode(update.error) === CONFLICT

  const reset = () => {
    setEdits({})
    setRemoved(new Set())
    setAdded([])
    update.reset()
  }

  const save = () => {
    const set: Draft = { ...edits }
    for (const a of added) set[a.key.trim()] = a.value
    update.mutate(
      {
        name: target.name,
        namespace: target.namespace,
        request: {
          resourceVersion: detail.resourceVersion,
          set,
          remove: [...removed].filter((k) => !(k in set)),
        },
      },
      {
        onSuccess: () => {
          toast.success(
            `ConfigMap ${target.name} saved. Pods read environment values after a restart; mounted files follow within a minute.`
          )
          reset()
        },
      }
    )
  }

  return (
    <DetailSection title="Data">
      {detail.meta.appId && (
        <div className="mb-3">
          <ManagedWarning appId={detail.meta.appId} appName={detail.appName} />
        </div>
      )}

      {values.length === 0 && added.length === 0 && (
        <p className="mb-3 text-sm text-muted-foreground">This ConfigMap has no data.</p>
      )}

      <div className="space-y-4">
        {values.map((v) => {
          const isRemoved = removed.has(v.name)
          const current = edits[v.name] ?? v.value ?? ""
          return (
            <div key={v.name} className={cn(isRemoved && "opacity-50")}>
              <div className="mb-1.5 flex items-center gap-2 text-sm">
                <span className={cn("font-medium", isRemoved && "line-through")}>{v.name}</span>
                <span className="font-mono text-[11px] text-muted-foreground">
                  {formatBytes(v.bytes)}
                </span>
                <IconButton
                  icon={isRemoved ? "undo" : "delete"}
                  label={isRemoved ? `Keep ${v.name}` : `Remove ${v.name}`}
                  size="xs"
                  tone={isRemoved ? "default" : "danger"}
                  className="ml-auto"
                  onClick={() =>
                    setRemoved((prev) => {
                      const next = new Set(prev)
                      if (next.has(v.name)) next.delete(v.name)
                      else next.add(v.name)
                      return next
                    })
                  }
                />
              </div>
              {v.binary ? (
                <Input
                  value={`(binary, ${formatBytes(v.bytes)})`}
                  disabled
                  className="font-mono text-xs"
                />
              ) : (
                <Textarea
                  value={current}
                  rows={Math.min(12, Math.max(1, current.split("\n").length))}
                  disabled={isRemoved}
                  spellCheck={false}
                  autoComplete="off"
                  className="min-h-9 resize-y font-mono text-xs"
                  aria-label={`Value of ${v.name}`}
                  onChange={(e) =>
                    setEdits((prev) =>
                      e.target.value === v.value
                        ? Object.fromEntries(Object.entries(prev).filter(([key]) => key !== v.name))
                        : { ...prev, [v.name]: e.target.value }
                    )
                  }
                />
              )}
            </div>
          )
        })}

        {added.map((a, i) => (
          <div key={i} className="space-y-1.5 rounded-lg border border-dashed p-2">
            <div className="flex items-center gap-2">
              <Input
                value={a.key}
                placeholder="key or file.conf"
                aria-label="New key name"
                className="h-8 font-mono text-xs"
                onChange={(e) =>
                  setAdded((prev) =>
                    prev.map((x, j) => (j === i ? { ...x, key: e.target.value } : x))
                  )
                }
              />
              <IconButton
                icon="close"
                label="Discard new key"
                onClick={() => setAdded((prev) => prev.filter((_, j) => j !== i))}
              />
            </div>
            <Textarea
              value={a.value}
              placeholder="value"
              rows={1}
              spellCheck={false}
              autoComplete="off"
              aria-label="New key value"
              className="min-h-9 resize-y font-mono text-xs"
              onChange={(e) =>
                setAdded((prev) =>
                  prev.map((x, j) => (j === i ? { ...x, value: e.target.value } : x))
                )
              }
            />
          </div>
        ))}
      </div>

      <Button
        variant="ghost"
        size="sm"
        className="mt-3"
        onClick={() => setAdded((prev) => [...prev, { key: "", value: "" }])}
      >
        <Icon name="addKey" data-icon="inline-start" />
        Add key
      </Button>

      {addedInvalid && (
        <p className="mt-2 text-xs text-destructive">
          Key names: letters, digits, &quot;-&quot;, &quot;_&quot; and &quot;.&quot;; each name
          once.
        </p>
      )}
      {update.error && (
        <div
          role="alert"
          className="mt-3 flex items-center justify-between gap-3 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          <span>{getErrorMessage(update.error)}</span>
          {conflict && (
            <Button
              variant="outline"
              size="sm"
              onClick={() => {
                reset()
                onReload()
              }}
            >
              Reload (drops your changes)
            </Button>
          )}
        </div>
      )}

      <div className="mt-4 flex items-center gap-2">
        <Button onClick={save} disabled={!changed || addedInvalid || update.isPending}>
          {update.isPending && <Spinner data-icon="inline-start" />}
          Save
        </Button>
        {changed && (
          <Button variant="ghost" onClick={reset} disabled={update.isPending}>
            Discard
          </Button>
        )}
      </div>
    </DetailSection>
  )
}
