import { useMemo, useState } from "react"
import { Link, useNavigate } from "@tanstack/react-router"
import { toast } from "sonner"

import type { ResourceDetail, SecretValue } from "@/@types/models"
import { ManagedWarning } from "@/components/cluster-resources/managed-warning"
import { DeleteResourceDialog } from "@/components/cluster-resources/resource-dialogs"
import { YamlDialog } from "@/components/cluster-resources/yaml-dialog"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import { Spinner } from "@/components/ui/spinner"
import { Textarea } from "@/components/ui/textarea"
import {
  useGetResourceDetail,
  useRevealSecret,
  useUpdateSecretData,
} from "@/hooks/api/use-cluster-resource"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { formatAge } from "@/lib/cluster-resource"
import { formatBytes } from "@/lib/format"
import { cn } from "@/lib/utils"

const CONFLICT = "CLUSTER_RESOURCE_CONFLICT"
const MASK = "••••••••••••••••"
/** Same rule as the Api (`SecretData.IsValidKey`). */
const KEY_PATTERN = /^[-._a-zA-Z0-9]{1,253}$/

export type SecretTarget = { name: string; namespace: string }

/**
 * A Secret's detail (Lens-style sheet): Properties, Events, Data. Values are masked; the first eye click loads all
 * of them in one audited call. Edit opens the YAML (base64 `data`), Delete the type-to-confirm dialog.
 */
export function SecretDetailSheet({
  clusterId,
  target,
  onOpenChange,
}: {
  clusterId: string
  target: SecretTarget | null
  onOpenChange: (open: boolean) => void
}) {
  return (
    <Sheet open={target !== null} onOpenChange={onOpenChange}>
      <SheetContent
        side="right"
        showCloseButton={false}
        className="w-full gap-0 data-[side=right]:w-full data-[side=right]:sm:max-w-2xl"
      >
        {/* Mounted only while open: revealed values and edits never outlive the sheet. */}
        {target && (
          <SecretDetailBody
            clusterId={clusterId}
            target={target}
            onClose={() => onOpenChange(false)}
          />
        )}
      </SheetContent>
    </Sheet>
  )
}

function SecretDetailBody({
  clusterId,
  target,
  onClose,
}: {
  clusterId: string
  target: SecretTarget
  onClose: () => void
}) {
  const workspaceId = useWorkspaceId()
  const detail = useGetResourceDetail(
    workspaceId,
    clusterId,
    "secrets",
    target.name,
    target.namespace
  )
  const [yamlOpen, setYamlOpen] = useState(false)
  const [deleting, setDeleting] = useState(false)

  return (
    <>
      <div className="flex items-center gap-1 border-b px-4 py-3">
        <SheetTitle className="flex-1 truncate font-mono text-sm">Secret: {target.name}</SheetTitle>
        <SheetDescription className="sr-only">
          Properties, events and data of Secret {target.namespace}/{target.name}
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
          label="Delete Secret"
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
            <Properties detail={detail.data} clusterId={clusterId} />
            <Events detail={detail.data} />
            {/* Keyed by version: a refreshed detail restarts the form from the cluster's state. */}
            <DataSection
              key={detail.data.resourceVersion}
              clusterId={clusterId}
              target={target}
              detail={detail.data}
            />
          </>
        ) : null}
      </div>

      <YamlDialog
        clusterId={clusterId}
        kind="secrets"
        target={yamlOpen ? target : null}
        onOpenChange={(open) => {
          setYamlOpen(open)
          if (!open) void detail.refetch()
        }}
      />
      <DeleteResourceDialog
        clusterId={clusterId}
        kind="secrets"
        target={deleting ? (detail.data?.meta ?? null) : null}
        onOpenChange={setDeleting}
        onDeleted={onClose}
      />
    </>
  )
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section className="border-b px-4 py-4">
      <h3 className="mb-3 text-base font-semibold">{title}</h3>
      {children}
    </section>
  )
}

function Row({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="grid grid-cols-[9rem_1fr] gap-3 border-b border-border/50 py-2 text-sm last:border-b-0">
      <span className="text-muted-foreground">{label}</span>
      <div className="min-w-0">{children}</div>
    </div>
  )
}

function Chips({ values }: { values: Record<string, string> }) {
  const entries = Object.entries(values)
  if (entries.length === 0) return <span className="text-muted-foreground">—</span>
  return (
    <div className="flex flex-wrap gap-1.5">
      {entries.map(([key, value]) => (
        <ToneBadge key={key} tone="muted" className="max-w-full text-foreground">
          <span className="truncate" title={`${key}=${value}`}>
            {key}={value}
          </span>
        </ToneBadge>
      ))}
    </div>
  )
}

function Properties({ detail, clusterId }: { detail: ResourceDetail; clusterId: string }) {
  const navigate = useNavigate()
  const created = detail.meta.createdAt
  return (
    <Section title="Properties">
      <Row label="Created">
        {created ? `${formatAge(created)} ago (${new Date(created).toLocaleString()})` : "—"}
      </Row>
      <Row label="Name">{detail.meta.name}</Row>
      <Row label="Namespace">
        <button
          type="button"
          className="text-primary underline-offset-2 hover:underline"
          onClick={() =>
            void navigate({
              to: "/clusters/$clusterId/secrets",
              params: { clusterId },
              search: { ns: detail.meta.namespace ?? undefined },
            })
          }
        >
          {detail.meta.namespace}
        </button>
      </Row>
      <Row label="Labels">
        <Chips values={detail.labels} />
      </Row>
      <Row label="Annotations">
        <Chips values={detail.annotations} />
      </Row>
      <Row label="Type">{detail.secret?.type ?? "—"}</Row>
      {detail.meta.appId && (
        <Row label="Application">
          <Link
            to="/applications/$appId"
            params={{ appId: detail.meta.appId }}
            className="text-primary hover:underline"
          >
            {detail.appName ?? detail.meta.appId}
          </Link>
        </Row>
      )}
    </Section>
  )
}

function Events({ detail }: { detail: ResourceDetail }) {
  return (
    <Section title="Events">
      {detail.events.length === 0 ? (
        <p className="text-sm text-muted-foreground">No events found</p>
      ) : (
        <ul className="space-y-2">
          {detail.events.map((e) => (
            <li key={e.meta.uid || e.meta.name} className="rounded-lg border p-2 text-xs">
              <div className="flex items-center gap-2">
                <ToneBadge tone={e.type === "Warning" ? "warning" : "muted"}>
                  {e.type ?? "—"}
                </ToneBadge>
                <span className="font-mono font-semibold">{e.reason}</span>
                <span className="ml-auto font-mono text-muted-foreground">
                  {e.count > 1 && `×${e.count} · `}
                  {formatAge(e.lastSeenAt)}
                </span>
              </div>
              <p className="mt-1 text-muted-foreground">{e.message}</p>
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}

type Draft = Record<string, string>

function DataSection({
  clusterId,
  target,
  detail,
}: {
  clusterId: string
  target: SecretTarget
  detail: ResourceDetail
}) {
  const workspaceId = useWorkspaceId()
  const [wantValues, setWantValues] = useState(false)
  const reveal = useRevealSecret(workspaceId, clusterId, target.name, target.namespace, wantValues)
  const update = useUpdateSecretData(workspaceId, clusterId, { meta: { skipErrorToast: true } })
  const [shown, setShown] = useState<Set<string>>(new Set())
  const [edits, setEdits] = useState<Draft>({})
  const [removed, setRemoved] = useState<Set<string>>(new Set())
  const [added, setAdded] = useState<{ key: string; value: string }[]>([])

  const keys = detail.secret?.keys ?? []
  const storeKeys = useMemo(
    () => new Map((detail.secret?.storeKeys ?? []).map((k) => [k.key, k.secretName])),
    [detail.secret]
  )
  const values = useMemo(
    () => new Map<string, SecretValue>((reveal.data?.values ?? []).map((v) => [v.name, v])),
    [reveal.data]
  )

  const addedKeys = added.map((a) => a.key.trim())
  const addedInvalid = added.some(
    (a, i) =>
      !KEY_PATTERN.test(a.key.trim()) ||
      keys.some((k) => k.name === a.key.trim() && !removed.has(k.name)) ||
      addedKeys.indexOf(a.key.trim()) !== i
  )
  const changed = Object.keys(edits).length > 0 || removed.size > 0 || added.length > 0
  const conflict = getErrorCode(update.error) === CONFLICT

  const toggle = (key: string) => {
    setWantValues(true)
    setShown((prev) => {
      const next = new Set(prev)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })
  }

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
          resourceVersion: reveal.data?.resourceVersion ?? detail.resourceVersion,
          set,
          remove: [...removed].filter((k) => !(k in set)),
        },
      },
      {
        onSuccess: () => {
          toast.success(`Secret ${target.name} saved. Pods read the new values after a restart.`)
          reset()
        },
      }
    )
  }

  return (
    <Section title="Data">
      {detail.meta.appId && storeKeys.size === 0 && (
        <div className="mb-3">
          <ManagedWarning appId={detail.meta.appId} appName={detail.appName} />
        </div>
      )}
      {reveal.error && (
        <p role="alert" className="mb-3 text-xs text-destructive">
          {getErrorMessage(reveal.error)}
        </p>
      )}

      {keys.length === 0 && added.length === 0 && (
        <p className="mb-3 text-sm text-muted-foreground">This Secret has no data.</p>
      )}

      <div className="space-y-4">
        {keys.map((k) => {
          const value = values.get(k.name)
          const visible = shown.has(k.name) && value !== undefined
          const isRemoved = removed.has(k.name)
          const store = storeKeys.get(k.name)
          const current = edits[k.name] ?? value?.value ?? ""
          return (
            <div key={k.name} className={cn(isRemoved && "opacity-50")}>
              <div className="mb-1.5 flex items-center gap-2 text-sm">
                <span className={cn("font-medium", isRemoved && "line-through")}>{k.name}</span>
                <IconButton
                  icon={shown.has(k.name) ? "show" : "hide"}
                  label={shown.has(k.name) ? `Hide ${k.name}` : `Show ${k.name}`}
                  size="xs"
                  loading={reveal.isFetching && shown.has(k.name) && !value}
                  disabled={isRemoved}
                  onClick={() => toggle(k.name)}
                />
                <span className="font-mono text-[11px] text-muted-foreground">
                  {formatBytes(k.bytes)}
                </span>
                <IconButton
                  icon={isRemoved ? "undo" : "delete"}
                  label={isRemoved ? `Keep ${k.name}` : `Remove ${k.name}`}
                  size="xs"
                  tone={isRemoved ? "default" : "danger"}
                  className="ml-auto"
                  onClick={() =>
                    setRemoved((prev) => {
                      const next = new Set(prev)
                      if (next.has(k.name)) next.delete(k.name)
                      else next.add(k.name)
                      return next
                    })
                  }
                />
              </div>
              {value?.binary ? (
                <Input
                  value={`(binary, ${formatBytes(value.bytes)})`}
                  disabled
                  className="font-mono text-xs"
                />
              ) : visible ? (
                <Textarea
                  value={current}
                  rows={Math.min(8, Math.max(1, current.split("\n").length))}
                  disabled={isRemoved}
                  spellCheck={false}
                  autoComplete="off"
                  className="min-h-9 resize-y font-mono text-xs"
                  aria-label={`Value of ${k.name}`}
                  onChange={(e) =>
                    setEdits((prev) =>
                      e.target.value === value?.value
                        ? Object.fromEntries(Object.entries(prev).filter(([key]) => key !== k.name))
                        : { ...prev, [k.name]: e.target.value }
                    )
                  }
                />
              ) : (
                <Input
                  value={edits[k.name] !== undefined ? "(changed)" : MASK}
                  readOnly
                  onClick={() => toggle(k.name)}
                  className="cursor-pointer font-mono text-xs text-muted-foreground"
                  aria-label={`${k.name} (hidden, click to show)`}
                />
              )}
              {store && (
                <p className="mt-1.5 flex items-start gap-1.5 text-[11px] text-warning">
                  <Icon name="warning" className="mt-px size-3.5 shrink-0" />
                  <span>
                    Filled from workspace secret{" "}
                    <Link to="/secrets" className="font-mono font-semibold underline">
                      {store}
                    </Link>
                    : the next apply of {detail.appName ?? "its application"} writes it again.
                    Change it there to keep the change.
                  </span>
                </p>
              )}
            </div>
          )
        })}

        {added.map((a, i) => (
          <div key={i} className="space-y-1.5 rounded-lg border border-dashed p-2">
            <div className="flex items-center gap-2">
              <Input
                value={a.key}
                placeholder="KEY_NAME"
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
                void reveal.refetch()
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
    </Section>
  )
}
