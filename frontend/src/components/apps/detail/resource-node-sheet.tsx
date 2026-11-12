import type { AppResourceNode, ResourceDetail } from "@/@types/models"
import { HealthText } from "@/components/apps/detail/health-icon"
import { KindIcon } from "@/components/apps/detail/kind-icon"
import {
  NODE_ACTION,
  type NodeAction,
  nodeActions,
} from "@/components/apps/detail/use-node-actions"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import { useGetResourceDetail } from "@/hooks/api/use-cluster-resource"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { catalogKind } from "@/lib/app-tree"
import { formatAge } from "@/lib/cluster-resource"

/**
 * A node's detail (Argo CD's resource panel): health, the tree's fields, labels, annotations and events, with the
 * cluster pages' actions (YAML, logs, shell, restart, scale, delete).
 */
export function ResourceNodeSheet({
  clusterId,
  node,
  onOpenChange,
  onAction,
}: {
  clusterId: string
  node: AppResourceNode | null
  onOpenChange: (open: boolean) => void
  onAction: (action: NodeAction, node: AppResourceNode) => void
}) {
  return (
    <Sheet open={node !== null} onOpenChange={onOpenChange}>
      <SheetContent
        side="right"
        showCloseButton={false}
        className="w-full gap-0 data-[side=right]:w-full data-[side=right]:sm:max-w-2xl"
      >
        {node && (
          <Body
            clusterId={clusterId}
            node={node}
            onClose={() => onOpenChange(false)}
            onAction={onAction}
          />
        )}
      </SheetContent>
    </Sheet>
  )
}

function Body({
  clusterId,
  node,
  onClose,
  onAction,
}: {
  clusterId: string
  node: AppResourceNode
  onClose: () => void
  onAction: (action: NodeAction, node: AppResourceNode) => void
}) {
  const workspaceId = useWorkspaceId()
  const kind = catalogKind(node)
  // Labels, annotations and events come from the cluster page's detail (kinds it shows, objects that exist).
  const detail = useGetResourceDetail(
    workspaceId,
    clusterId,
    kind ?? "pods",
    kind && node.uid ? node.name : undefined,
    node.namespace
  )
  const actions = nodeActions(node)

  return (
    <>
      <div className="flex items-center gap-2 border-b px-4 py-3">
        <KindIcon kind={node.kind} />
        <div className="min-w-0 flex-1">
          <SheetTitle className="truncate font-mono text-sm">
            {node.kind}: {node.name}
          </SheetTitle>
          <SheetDescription className="truncate text-xs">
            {node.namespace ? `namespace ${node.namespace} · ` : ""}
            {node.apiVersion}
          </SheetDescription>
        </div>
        {kind && node.uid && (
          <IconButton
            icon="refresh"
            label="Refresh"
            spin={detail.isFetching}
            onClick={() => void detail.refetch()}
          />
        )}
        <IconButton icon="close" label="Close" onClick={onClose} />
      </div>

      <div className="min-h-0 flex-1 overflow-y-auto">
        <div className="space-y-3 border-b px-4 py-4">
          <div className="flex flex-wrap items-center gap-2">
            <HealthText health={node.health} className="text-base" />
            {node.healthMessage && (
              <span className="text-sm text-muted-foreground">{node.healthMessage}</span>
            )}
            <ToneBadge tone={node.managed ? "info" : "muted"} className="ml-auto">
              {node.managed ? "applied by TimeOps" : "created by the cluster"}
            </ToneBadge>
          </div>
          {actions.length > 0 && (
            <div className="flex flex-wrap gap-2">
              {actions.map((action) => (
                <Button
                  key={action}
                  size="sm"
                  variant={action === "delete" ? "destructive" : "outline"}
                  onClick={() => onAction(action, node)}
                >
                  <Icon name={NODE_ACTION[action].icon} data-icon="inline-start" />
                  {NODE_ACTION[action].label}
                </Button>
              ))}
            </div>
          )}
          {node.health === "missing" && (
            <p className="text-xs text-muted-foreground">
              The last apply created this object, but it is no longer in the cluster. Apply to
              create it again.
            </p>
          )}
        </div>

        <Section title="Properties">
          <Row label="Created">
            {node.createdAt
              ? `${formatAge(node.createdAt)} ago (${new Date(node.createdAt).toLocaleString()})`
              : "—"}
          </Row>
          {node.ready && <Row label="Ready">{node.ready}</Row>}
          {node.status && <Row label="Status">{node.status}</Row>}
          {node.restarts !== null && <Row label="Restarts">{node.restarts}</Row>}
          {node.revision && <Row label="Revision">{node.revision}</Row>}
          {node.serviceType && <Row label="Type">{node.serviceType}</Row>}
          {node.ports.length > 0 && <Row label="Ports">{<Mono values={node.ports} />}</Row>}
          {node.images.length > 0 && <Row label="Images">{<Mono values={node.images} />}</Row>}
          {detail.data && (
            <>
              <Row label="Labels">
                <Chips values={detail.data.labels} />
              </Row>
              <Row label="Annotations">
                <Chips values={detail.data.annotations} />
              </Row>
            </>
          )}
        </Section>

        {kind && node.uid && (
          <Section title="Events">
            {detail.isLoading || detail.error ? (
              <QueryState isLoading={detail.isLoading} error={detail.error} />
            ) : (
              detail.data && <Events detail={detail.data} />
            )}
          </Section>
        )}
      </div>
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

function Mono({ values }: { values: string[] }) {
  return (
    <div className="flex flex-wrap gap-1.5">
      {values.map((v) => (
        <ToneBadge key={v} tone="muted" className="max-w-full text-foreground">
          <span className="truncate" title={v}>
            {v}
          </span>
        </ToneBadge>
      ))}
    </div>
  )
}

function Chips({ values }: { values: Record<string, string> }) {
  const entries = Object.entries(values)
  if (entries.length === 0) return <span className="text-muted-foreground">—</span>
  return <Mono values={entries.map(([key, value]) => `${key}=${value}`)} />
}

function Events({ detail }: { detail: ResourceDetail }) {
  if (detail.events.length === 0)
    return <p className="text-sm text-muted-foreground">No events found</p>
  return (
    <ul className="space-y-2">
      {detail.events.map((e) => (
        <li key={e.meta.uid || e.meta.name} className="rounded-lg border p-2 text-xs">
          <div className="flex items-center gap-2">
            <ToneBadge tone={e.type === "Warning" ? "warning" : "muted"}>{e.type ?? "—"}</ToneBadge>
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
  )
}
