import { useCallback, useEffect, useMemo, useState } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { ArrowLeft, ChevronDown, GitFork, LayoutGrid, Search, type LucideIcon } from "lucide-react"
import { toast } from "sonner"

import type { AppResourceNode, AppRunMode } from "@/@types/models"
import { AppDetailsSheet } from "@/components/apps/detail/app-details-sheet"
import { AppHistoryDialog } from "@/components/apps/detail/app-history-dialog"
import { AppResourceGraph } from "@/components/apps/detail/app-resource-graph"
import { AppResourceTreeView } from "@/components/apps/detail/app-resource-tree-view"
import { AppStatusBanner } from "@/components/apps/detail/app-status-banner"
import { ResourceNodeSheet } from "@/components/apps/detail/resource-node-sheet"
import { type NodeAction, useNodeActions } from "@/components/apps/detail/use-node-actions"
import { PodShellPanel } from "@/components/cluster-resources/pod-shell-panel"
import {
  SecretDetailSheet,
  type SecretTarget,
} from "@/components/cluster-resources/secret-detail-sheet"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { Icon, type IconName } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuCheckboxItem,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import {
  useDeleteApp,
  useGetAppById,
  useGetAppResources,
  useGetAppRunList,
  useStartAppRun,
} from "@/hooks/api/use-app"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorMessage } from "@/lib/api-response"
import { HEALTH_LABEL, nodeId, sourceLabel } from "@/lib/app-tree"
import { cn } from "@/lib/utils"
import { usePodShellStore } from "@/store/pod-shell"
import { useUiStore } from "@/store/ui"

export const Route = createFileRoute("/_app/applications/$appId")({
  component: ApplicationPage,
})

/** Runs read for "Last sync" (the newest apply among them). */
const RECENT_RUNS = 20

type View = "graph" | "tree"
type Confirm = "apply" | "uninstall" | "delete" | "forget" | null

/**
 * An application (reference: KubeLens ApplicationDetailView, Argo CD's application page): breadcrumb with a node
 * filter and the Topology / Tree switch, action pills, the three status columns, then the live graph or tree.
 */
function ApplicationPage() {
  const { appId } = Route.useParams()
  // Another application gets a fresh page (selection, filter, view).
  return <ApplicationView key={appId} appId={appId} />
}

function ApplicationView({ appId }: { appId: string }) {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const live = useUiStore((s) => s.livePolling)
  const setLive = useUiStore((s) => s.setLivePolling)
  const { data: app, isLoading, refetch: refetchApp } = useGetAppById(workspaceId, appId)
  const tree = useGetAppResources(workspaceId, appId, live)
  const runs = useGetAppRunList(workspaceId, { appId, pageSize: RECENT_RUNS })
  const start = useStartAppRun(workspaceId)
  const remove = useDeleteApp(workspaceId)
  const closeShell = usePodShellStore((s) => s.close)
  const [view, setView] = useState<View>("graph")
  const [search, setSearch] = useState("")
  const [confirm, setConfirm] = useState<Confirm>(null)
  const [detailsOpen, setDetailsOpen] = useState(false)
  const [historyOpen, setHistoryOpen] = useState(false)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [secretOf, setSecretOf] = useState<SecretTarget | null>(null)
  const { run: runNodeAction, dialogs: nodeDialogs } = useNodeActions(
    app?.clusterId ?? "",
    appId,
    () => setSelectedId(null)
  )

  // Leaving the application ends a pod shell opened from its graph.
  useEffect(() => closeShell, [appId, closeShell])

  const lastApply = useMemo(
    () => runs.data?.items.find((r) => r.mode === "apply") ?? null,
    [runs.data]
  )
  const nodes = useMemo(() => tree.data?.nodes ?? [], [tree.data])
  // The sheet shows the node as of the last poll; it closes when the object leaves the tree.
  const selected = useMemo(
    () => (selectedId ? (nodes.find((n) => nodeId(n) === selectedId) ?? null) : null),
    [nodes, selectedId]
  )

  const openNode = useCallback((node: AppResourceNode | null) => {
    if (!node) return setDetailsOpen(true)
    if (node.kind === "Secret" && node.resourceKind === "secrets" && node.uid && node.namespace)
      return setSecretOf({ name: node.name, namespace: node.namespace })
    setSelectedId(nodeId(node))
  }, [])
  const runAction = useCallback(
    (action: NodeAction, node: AppResourceNode) => void runNodeAction(action, node),
    [runNodeAction]
  )

  if (isLoading || !workspaceId)
    return <div className="p-6 text-xs text-muted-foreground">Loading application…</div>
  if (!app) {
    return (
      <div className="space-y-3 p-6">
        <p className="text-sm font-semibold">Application not found</p>
        <Button variant="outline" render={<Link to="/applications" />}>
          <ArrowLeft data-icon="inline-start" />
          Back to applications
        </Button>
      </div>
    )
  }

  const deployed = app.inventoryCount > 0
  const pending = deployed && (app.sourceChanged || app.secretsChanged)
  const health = tree.data?.health ?? (tree.error ? "unknown" : "progressing")
  const healthNote = tree.error
    ? `Cluster not readable: ${getErrorMessage(tree.error)}`
    : tree.data?.truncated
      ? "Some children are not shown (a namespace has too many objects)."
      : null
  const run = (mode: AppRunMode) =>
    start.mutate(
      { appId, request: { mode, fromRunId: null } },
      {
        onSuccess: (next) => {
          setConfirm(null)
          void navigate({ to: "/application-runs/$runId", params: { runId: next.id } })
        },
      }
    )
  const refresh = async () => {
    const [, latest] = await Promise.all([refetchApp(), tree.refetch(), runs.refetch()])
    if (latest.isError) toast.error(`Cluster not readable: ${getErrorMessage(latest.error)}`)
    else toast.success("Refreshed from the cluster")
  }

  return (
    <div className="flex min-h-full flex-col">
      {/* 1. Breadcrumb with a node filter, view switcher and destination. */}
      <div className="flex flex-wrap items-center justify-between gap-3 border-b bg-card/60 px-6 py-2.5">
        <div className="flex min-w-0 items-center gap-2 text-xs font-medium">
          <Link to="/applications" className="font-semibold text-primary hover:underline">
            Applications
          </Link>
          <span className="text-muted-foreground">/</span>
          <span className="font-semibold">{app.name}</span>
          <div className="relative ml-2 flex items-center">
            <Search className="absolute left-2 size-3.5 text-muted-foreground" />
            <input
              type="search"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Filter resources"
              aria-label="Filter resources by name or kind"
              className="w-48 rounded-lg border bg-muted/40 py-1 pr-3 pl-7 text-xs font-semibold outline-none focus:border-primary"
            />
          </div>
        </div>
        <div className="flex items-center gap-3">
          <div className="flex items-center rounded-lg border bg-muted/40 p-0.5 text-xs">
            <ViewButton
              active={view === "graph"}
              icon={LayoutGrid}
              label="Topology"
              onClick={() => setView("graph")}
            />
            <ViewButton
              active={view === "tree"}
              icon={GitFork}
              label="Tree view"
              onClick={() => setView("tree")}
            />
          </div>
          <div className="hidden font-mono text-xs text-muted-foreground md:block">
            cluster:{" "}
            <Link
              to="/clusters/$clusterId"
              params={{ clusterId: app.clusterId }}
              className="font-semibold text-foreground hover:underline"
            >
              {app.clusterName ?? app.clusterId}
            </Link>{" "}
            · ns: <span className="font-semibold text-foreground">{app.namespace}</span>
          </div>
        </div>
      </div>

      {/* 2. Action pills (reference: Details, Diff, Sync, Sync status, History and rollback, Delete, Refresh). */}
      <div className="flex flex-wrap items-center gap-2 border-b bg-muted/30 px-6 py-2.5">
        <Pill icon="detail" label="Details" onClick={() => setDetailsOpen(true)} />
        <Pill
          icon="plan"
          label="Plan"
          title="Compare the source with the cluster (dry run): what an apply would change"
          tone={pending ? "warning" : "default"}
          dot={pending}
          disabled={start.isPending || app.sourceUnreadable}
          onClick={() => run("plan")}
        />
        <Pill
          icon="apply"
          label="Apply"
          title="Deploy the source (sync)"
          tone={pending || !deployed ? "primary" : "default"}
          disabled={start.isPending || app.sourceUnreadable}
          onClick={() => setConfirm("apply")}
        />
        <Pill icon="history" label="History and rollback" onClick={() => setHistoryOpen(true)} />
        {deployed && (
          <Pill
            icon="undo"
            label="Uninstall"
            tone="danger"
            disabled={start.isPending}
            onClick={() => setConfirm("uninstall")}
          />
        )}
        <Pill
          icon="delete"
          label={deployed ? "Forget" : "Delete"}
          tone="danger"
          onClick={() => setConfirm(deployed ? "forget" : "delete")}
        />
        <DropdownMenu>
          <DropdownMenuTrigger render={<PillButton />}>
            <Icon name="refresh" className={cn("size-3.5", tree.isFetching && "animate-spin")} />
            <span>Refresh</span>
            <ChevronDown className="size-3" />
          </DropdownMenuTrigger>
          <DropdownMenuContent align="start" className="w-56">
            <DropdownMenuItem onClick={() => void refresh()}>
              <Icon name="refresh" />
              Refresh now
            </DropdownMenuItem>
            <DropdownMenuSeparator />
            <DropdownMenuCheckboxItem
              checked={live}
              onCheckedChange={(checked) => setLive(Boolean(checked))}
            >
              Live (every 5 seconds)
            </DropdownMenuCheckboxItem>
          </DropdownMenuContent>
        </DropdownMenu>
      </div>

      {app.sourceUnreadable && (
        <div
          role="alert"
          className="border-b border-warning/30 bg-warning/10 px-6 py-3 text-xs text-warning"
        >
          The stored {app.sourceType === "yaml" ? "YAML" : "values"} could not be decrypted (the
          encryption keys of this installation changed). Paste the source again in Details and save
          before planning or applying. Uninstall and delete still work.
        </div>
      )}

      {/* 3. App health, sync status, last sync. */}
      <AppStatusBanner
        app={app}
        health={health}
        healthNote={healthNote}
        lastApply={lastApply}
        onPlan={() => run("plan")}
      />

      {/* 4. Graph or tree. */}
      <div className="flex min-h-[640px] flex-1 flex-col p-4">
        {tree.isLoading ? (
          <QueryState isLoading error={null} />
        ) : view === "graph" ? (
          <AppResourceGraph
            app={{
              name: app.name,
              health,
              synced: deployed ? !pending : null,
              createdAt: app.createdAt,
            }}
            nodes={nodes}
            search={search}
            selectedId={selectedId}
            onOpen={openNode}
            onAction={runAction}
          />
        ) : (
          <AppResourceTreeView
            app={{
              name: app.name,
              namespace: app.namespace,
              clusterName: app.clusterName ?? app.clusterId,
              health,
            }}
            nodes={nodes}
            search={search}
            onOpen={openNode}
            onAction={runAction}
          />
        )}
      </div>

      <ResourceNodeSheet
        clusterId={app.clusterId}
        node={selected}
        onOpenChange={(open) => !open && setSelectedId(null)}
        onAction={runAction}
      />
      <SecretDetailSheet
        clusterId={app.clusterId}
        target={secretOf}
        onOpenChange={(open) => !open && setSecretOf(null)}
      />
      <AppDetailsSheet app={app} open={detailsOpen} onOpenChange={setDetailsOpen} />
      <AppHistoryDialog
        appId={appId}
        appName={app.name}
        currentRevision={app.revision}
        open={historyOpen}
        onOpenChange={setHistoryOpen}
      />
      {nodeDialogs}
      <PodShellPanel clusterId={app.clusterId} />

      {/* Apply changes the cluster: confirm with a click (no name to type; that is for deletes). Plan only reads. */}
      <ConfirmDialog
        open={confirm === "apply"}
        onOpenChange={(next) => !next && setConfirm(null)}
        title={`${deployed ? "Apply" : "Install"} ${app.name}`}
        description={
          deployed
            ? `Deploys ${sourceLabel(app)} to ${app.clusterName ?? app.clusterId} / ${app.namespace} as a new revision. Changes made in the cluster are overwritten and objects removed from the source are deleted. Plan shows the changes first.`
            : `Installs ${sourceLabel(app)} to ${app.clusterName ?? app.clusterId} / ${app.namespace}.`
        }
        confirmLabel={deployed ? "Apply" : "Install"}
        pendingLabel="Starting…"
        isPending={start.isPending}
        onConfirm={() => run("apply")}
      />
      <ConfirmDialog
        open={confirm === "uninstall"}
        onOpenChange={(next) => !next && setConfirm(null)}
        destructive
        title={`Uninstall ${app.name}`}
        description="Deletes every object TimeOps applied for this application, in reverse order. Namespaces and CRDs are kept."
        confirmLabel="Uninstall"
        pendingLabel="Starting…"
        confirmText={app.name}
        isPending={start.isPending}
        onConfirm={() => run("uninstall")}
      />
      <ConfirmDialog
        open={confirm === "delete" || confirm === "forget"}
        onOpenChange={(next) => !next && setConfirm(null)}
        destructive
        title={confirm === "forget" ? `Forget ${app.name}` : `Delete ${app.name}`}
        description={
          confirm === "forget"
            ? "Removes the application from TimeOps only. Its objects stay in the cluster, unmanaged. Run history stays."
            : "Nothing is deployed, so nothing in the cluster changes. Run history stays."
        }
        confirmLabel={confirm === "forget" ? "Forget" : "Delete"}
        pendingLabel="Deleting…"
        confirmText={app.name}
        isPending={remove.isPending}
        onConfirm={() =>
          remove.mutate(
            { appId, forget: confirm === "forget" },
            {
              onSuccess: () => {
                toast.success(`Application ${app.name} removed`)
                void navigate({ to: "/applications" })
              },
            }
          )
        }
      />
      {/* The status text for screen readers (the banner shows it visually). */}
      <span className="sr-only" aria-live="polite">
        {HEALTH_LABEL[health]}, {pending ? "out of sync" : deployed ? "synced" : "not deployed"},{" "}
        {sourceLabel(app)}
      </span>
    </div>
  )
}

const PILL =
  "flex items-center gap-1.5 rounded-full border px-3 py-1.5 text-[11px] font-bold tracking-wider uppercase transition-all disabled:pointer-events-none disabled:opacity-50"
const PILL_TONE = {
  default: "bg-card text-muted-foreground hover:bg-accent hover:text-foreground",
  primary: "border-primary bg-primary text-primary-foreground shadow-md hover:bg-primary/90",
  warning: "border-warning/40 bg-warning/15 text-warning hover:bg-warning/25",
  danger: "bg-card text-destructive hover:bg-destructive/10",
} as const

/** A button styled as a toolbar pill (also the Refresh menu's trigger). */
function PillButton({ className, ...props }: React.ComponentProps<"button">) {
  return <button type="button" className={cn(PILL, PILL_TONE.default, className)} {...props} />
}

function Pill({
  icon,
  label,
  title,
  tone = "default",
  dot = false,
  disabled = false,
  onClick,
}: {
  icon: IconName
  label: string
  title?: string
  tone?: keyof typeof PILL_TONE
  dot?: boolean
  disabled?: boolean
  onClick: () => void
}) {
  return (
    <button
      type="button"
      title={title}
      disabled={disabled}
      onClick={onClick}
      className={cn(PILL, PILL_TONE[tone])}
    >
      <Icon name={icon} className="size-3.5" />
      <span>{label}</span>
      {dot && <span className="size-2 animate-ping rounded-full bg-current" />}
    </button>
  )
}

function ViewButton({
  active,
  icon: ViewIcon,
  label,
  onClick,
}: {
  active: boolean
  icon: LucideIcon
  label: string
  onClick: () => void
}) {
  return (
    <button
      type="button"
      aria-pressed={active}
      onClick={onClick}
      className={cn(
        "flex items-center gap-1.5 rounded-md px-2.5 py-1 font-semibold transition-all",
        active
          ? "bg-primary text-primary-foreground shadow-sm"
          : "text-muted-foreground hover:text-foreground"
      )}
    >
      <ViewIcon className="size-3.5" />
      {label}
    </button>
  )
}
