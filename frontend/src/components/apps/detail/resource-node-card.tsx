import { Handle, type Node, type NodeProps, Position } from "@xyflow/react"

import type { AppHealth, AppResourceNode } from "@/@types/models"
import { HealthIcon, SyncIcon } from "@/components/apps/detail/health-icon"
import { AppIcon, KindIcon } from "@/components/apps/detail/kind-icon"
import { NODE_ACTION, type NodeAction } from "@/components/apps/detail/use-node-actions"
import { Icon } from "@/components/shared/icons"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { formatAge } from "@/lib/cluster-resource"
import { cn } from "@/lib/utils"

const POD_OK = "Running"
/** The card's chips: shadcn badges, sized down to fit the card. */
const CHIP = "h-4 px-1.5 text-[9.5px]"

/** Width and height of a card (the layout reserves this much per node). */
export const NODE_WIDTH = 260
export const NODE_HEIGHT = 68

export type ResourceCardData = {
  /** Null for the application's own node (the root). */
  resource: AppResourceNode | null
  /** Root only. */
  /** `synced` null: nothing deployed (no sync icon). */
  app?: { name: string; health: AppHealth; synced: boolean | null; createdAt: string }
  childCount: number
  collapsed: boolean
  dimmed: boolean
  actions: NodeAction[]
  onOpen: () => void
  onToggle: () => void
  onAction: (action: NodeAction) => void
}

export type ResourceCardNode = Node<ResourceCardData, "resource">

/** A node of the application graph (port of the reference's ArgoResourceNode, in theme tokens). */
export function ResourceNodeCard({ data, selected }: NodeProps<ResourceCardNode>) {
  const { resource, app } = data
  const name = resource?.name ?? app?.name ?? ""
  const health = resource?.health ?? app?.health ?? "unknown"
  const createdAt = resource?.createdAt ?? app?.createdAt ?? null

  return (
    <div className={cn("relative transition-opacity", data.dimmed && "opacity-35")}>
      <Handle
        type="target"
        position={Position.Left}
        className="!-left-1 !size-2 !border-0 !bg-muted-foreground opacity-0"
      />

      <div
        role="button"
        tabIndex={0}
        aria-label={resource ? `${resource.kind} ${name}` : `Application ${name}`}
        onClick={data.onOpen}
        onKeyDown={(e) => {
          if (e.target !== e.currentTarget || (e.key !== "Enter" && e.key !== " ")) return
          e.preventDefault()
          data.onOpen()
        }}
        style={{ width: NODE_WIDTH, height: NODE_HEIGHT }}
        className={cn(
          "flex cursor-pointer items-center justify-between gap-2.5 rounded-xl border bg-card px-3 py-2 text-card-foreground shadow-sm transition-all select-none hover:border-primary/60",
          selected && "border-primary ring-2 ring-primary",
          resource && !resource.managed && "bg-card/80"
        )}
      >
        <div className="flex shrink-0 items-center justify-center">
          {resource ? <KindIcon kind={resource.kind} /> : <AppIcon />}
        </div>

        {/* Name on its own line (room on the right for the ⋮ menu, which sits outside the card button), then health
            and the chips on one line; a long message or status truncates instead of hiding the name. */}
        <div className="min-w-0 flex-1">
          <div className="truncate pr-6 text-xs leading-tight font-bold" title={name}>
            {name}
          </div>
          <div className="mt-1.5 flex items-center gap-1.5">
            <HealthIcon health={health} />
            {app?.synced !== undefined && app.synced !== null && <SyncIcon synced={app.synced} />}
            <span
              className="min-w-0 flex-1 truncate text-[9.5px] text-muted-foreground"
              title={resource?.healthMessage ?? undefined}
            >
              {resource?.health !== "healthy" && resource?.healthMessage}
            </span>
            <div className="flex min-w-0 shrink items-center gap-1 font-mono">
              <ToneBadge tone="muted" className={CHIP}>
                {formatAge(createdAt)}
              </ToneBadge>
              {resource?.revision && (
                <ToneBadge tone="muted" className={cn(CHIP, "font-semibold")}>
                  rev:{resource.revision}
                </ToneBadge>
              )}
              {resource?.status && (
                <ToneBadge
                  tone={resource.status === POD_OK ? "muted" : "danger"}
                  className={cn(CHIP, "min-w-0 shrink font-semibold")}
                >
                  <span className="truncate" title={resource.status}>
                    {resource.status.toLowerCase()}
                  </span>
                </ToneBadge>
              )}
              {resource?.ready && (
                <ToneBadge tone="muted" className={CHIP}>
                  {resource.ready}
                </ToneBadge>
              )}
            </div>
          </div>
        </div>
      </div>

      {(data.actions.length > 0 || !resource) && (
        <div
          className="nodrag nopan absolute top-1.5 right-2 z-10"
          onKeyDown={(e) => e.stopPropagation()}
        >
          <DropdownMenu>
            <DropdownMenuTrigger
              render={
                <Button
                  variant="ghost"
                  size="icon-xs"
                  className="text-muted-foreground"
                  aria-label={`Actions for ${name}`}
                  onClick={(e) => e.stopPropagation()}
                />
              }
            >
              <Icon name="more" />
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end" className="w-48" onClick={(e) => e.stopPropagation()}>
              <DropdownMenuItem onClick={data.onOpen}>
                <Icon name="detail" />
                Details
              </DropdownMenuItem>
              {data.actions.map((action, i) => (
                <NodeMenuItem
                  key={action}
                  action={action}
                  separated={i === 0 || action === "delete"}
                  onClick={() => data.onAction(action)}
                />
              ))}
            </DropdownMenuContent>
          </DropdownMenu>
        </div>
      )}

      {/* Collapse tag on the right edge (the reference's "-"): hides or shows the node's children. */}
      {data.childCount > 0 && (
        <button
          type="button"
          aria-label={
            data.collapsed
              ? `Show ${data.childCount} children of ${name}`
              : `Hide children of ${name}`
          }
          title={data.collapsed ? `Show ${data.childCount} children` : "Hide children"}
          onClick={(e) => {
            e.stopPropagation()
            data.onToggle()
          }}
          className="nodrag nopan absolute top-1/2 -right-2.5 z-10 flex size-4 -translate-y-1/2 items-center justify-center rounded-full border border-muted-foreground/60 bg-muted text-[10px] leading-none font-bold text-foreground shadow-sm"
        >
          {data.collapsed ? "+" : "-"}
        </button>
      )}

      <Handle
        type="source"
        position={Position.Right}
        className="!-right-1 !size-2 !border-0 !bg-muted-foreground opacity-0"
      />
    </div>
  )
}

function NodeMenuItem({
  action,
  separated,
  onClick,
}: {
  action: NodeAction
  separated: boolean
  onClick: () => void
}) {
  const { label, icon } = NODE_ACTION[action]
  return (
    <>
      {separated && <DropdownMenuSeparator />}
      <DropdownMenuItem variant={action === "delete" ? "destructive" : "default"} onClick={onClick}>
        <Icon name={icon} />
        {label}
      </DropdownMenuItem>
    </>
  )
}
