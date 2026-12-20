import { useEffect, useRef, useState } from "react"
import type { EditorView } from "@uiw/react-codemirror"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { z } from "zod"

import type { DockerApp, DockerAppRunMode, DockerTemplate } from "@/@types/models"
import { SecretPicker } from "@/components/apps/secret-picker"
import { VariablePicker } from "@/components/apps/variable-picker"
import {
  AppStateText,
  ContainerStateText,
  LastRunText,
  NeedsApplyBadge,
} from "@/components/docker/docker-app-status"
import { dockerAppState, formatPorts } from "@/lib/docker-app"
import { DockerRunModeBadge } from "@/components/docker/docker-badges"
import { DockerConnectionCard } from "@/components/docker/docker-connection-card"
import { DockerVolumesTab } from "@/components/docker/docker-volumes-tab"
import { DockerContainerLogs } from "@/components/docker/docker-container-logs"
import { DockerAppOverview } from "@/components/docker/docker-app-overview"
import { RESOURCE_VIEWS } from "@/lib/resource-graph"
import { DockerDomainsTab } from "@/components/docker/docker-domains"
import { DockerContainerShell } from "@/components/docker/docker-container-shell"
import { DockerRunInspector } from "@/components/docker/docker-run-inspector"
import { DockerVariableGroupField } from "@/components/docker/docker-variable-group-field"
import { TemplateInputsForm } from "@/components/docker/template-inputs-form"
import { ResourceLimitsFields } from "@/components/docker/resource-limits-fields"
import { DockerAppLogo } from "@/components/docker/template-logo"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { DockerEnvironmentField } from "@/components/docker/docker-environment-field"
import { EnvironmentBadge } from "@/components/environments/environment-badge"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import { CompactPagination } from "@/components/shared/data-list"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { RunStatusBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Field, FieldDescription, FieldGroup, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Skeleton } from "@/components/ui/skeleton"
import { Spinner } from "@/components/ui/spinner"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  useDeleteDockerApp,
  useGetDockerAppById,
  useGetDockerAppRunList,
  useGetDockerTemplateList,
  useControlDockerApp,
  useDockerContainerAction,
  useRefreshDockerApp,
  useRevealDockerTemplateValue,
  useStartDockerAppRun,
  useUpdateDockerApp,
} from "@/hooks/api/use-docker"
import { isActive } from "@/hooks/api/use-run"
import { useGetSecretList } from "@/hooks/api/use-secret"
import { useGetVariableList } from "@/hooks/api/use-variable"
import { useGetVariableGroupList } from "@/hooks/api/use-variable-group"
import { useCopy } from "@/hooks/use-copy"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorCode, getErrorDetails, getErrorMessage } from "@/lib/api-response"
import {
  hasAdvancedLimits,
  limitsForm,
  limitsProblems,
  limitsSummary,
  parseLimits,
  type LimitsForm,
} from "@/lib/docker-limits"
import { templateProblems, type TemplateValues } from "@/lib/docker-template"
import { formatAgo, formatDuration } from "@/lib/format"
import { resolvedSecrets, dockerGroupBinding } from "@/lib/variable-group"
import { secretReference } from "@/lib/secret-name"
import { cn } from "@/lib/utils"
import { PageTabs } from "@/components/shared/page-tabs"
import { StickyTop } from "@/components/shared/sticky-top"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"

const TABS = [
  "overview",
  "containers",
  "domains",
  "logs",
  "exec",
  "volumes",
  "configuration",
  "runs",
] as const
type Tab = (typeof TABS)[number]

const searchSchema = z.object({
  tab: z.enum(TABS).optional().catch(undefined),
  run: z.string().optional().catch(undefined),
  /** Logs and Exec tabs: the container shown (name); default the first. */
  container: z.string().optional().catch(undefined),
  /** Overview tab: Topology (default) or Tree view. */
  view: z.enum(RESOURCE_VIEWS).optional().catch(undefined),
})

export const Route = createFileRoute("/_app/docker-apps/$appId")({
  validateSearch: searchSchema,
  component: DockerAppPage,
})

/** Runs per page of the history: short enough to need no scrollbar of its own next to the page's. */
const RUN_PAGE = 10
/** Runs read to find the one keeping a host busy (newest first; one at most is active). */
const BUSY_LOOKUP = 5
const CONTAINER_COLUMNS = 6

type Failure = { code: string | null; message: string }
const failure = (error: unknown): Failure => ({
  code: getErrorCode(error) ?? null,
  message: getErrorMessage(error),
})

function DockerAppPage() {
  const { appId } = Route.useParams()
  const search = Route.useSearch()
  const tab: Tab = search.tab ?? "overview"
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data: app, isLoading, error, refetch } = useGetDockerAppById(workspaceId, appId)
  const { data: runs } = useGetDockerAppRunList(workspaceId, {
    appId,
    page: 1,
    pageSize: RUN_PAGE,
  })
  const [historyPage, setHistoryPage] = useState(1)
  const runPages = Math.max(1, Math.ceil((runs?.total ?? 0) / RUN_PAGE))
  const runPage = Math.min(historyPage, runPages)
  // Page 1 is the query above (same key); `runs` stays the newest runs, whatever page the history shows.
  const { data: history } = useGetDockerAppRunList(workspaceId, {
    appId,
    page: runPage,
    pageSize: RUN_PAGE,
  })
  const { data: templates } = useGetDockerTemplateList(workspaceId, true)
  const start = useStartDockerAppRun(workspaceId, { meta: { skipErrorToast: true } })
  const refresh = useRefreshDockerApp(workspaceId, { meta: { skipErrorToast: true } })
  const control = useControlDockerApp(workspaceId, { meta: { skipErrorToast: true } })
  const containerAction = useDockerContainerAction(workspaceId, { meta: { skipErrorToast: true } })
  const [controlConfirm, setControlConfirm] = useState<"stop" | "restart" | null>(null)
  const remove = useDeleteDockerApp(workspaceId)
  const revealValue = useRevealDockerTemplateValue(workspaceId)
  const [confirmMode, setConfirmMode] = useState<DockerAppRunMode | null>(null)
  const [deleting, setDeleting] = useState(false)
  const [deleteVolumes, setDeleteVolumes] = useState(false)
  const [uninstallFirst, setUninstallFirst] = useState(true)
  const [runError, setRunError] = useState<Failure | null>(null)
  const [refreshError, setRefreshError] = useState<Failure | null>(null)
  const [inspectBusy, setInspectBusy] = useState(false)

  // The containers are read at the end of a run: reload the app when the last active run of the page finishes.
  const active = runs?.items.some(isActive) ?? false
  const wasActive = useRef(active)
  useEffect(() => {
    if (wasActive.current && !active) void refetch()
    wasActive.current = active
  }, [active, refetch])

  const setSearch = (next: z.infer<typeof searchSchema>) =>
    void navigate({ to: ".", search: (prev) => ({ ...prev, ...next }), replace: true })

  if (isLoading || !workspaceId)
    return (
      <div className="space-y-6 p-6">
        <Skeleton className="h-8 w-64" />
        <Skeleton className="h-40 w-full rounded-xl" />
      </div>
    )
  if (!app) {
    return (
      <div className="space-y-4 p-6">
        <Button variant="outline" render={<Link to="/docker-apps" />}>
          <Icon name="back" data-icon="inline-start" />
          Back to Docker apps
        </Button>
        <ErrorBanner
          code={error ? getErrorCode(error) : null}
          message={error ? getErrorMessage(error) : "The Docker app was not found."}
        />
      </div>
    )
  }

  const template = app.template
    ? templates?.find((t: DockerTemplate) => t.name === app.template)
    : undefined
  const state = dockerAppState({
    deployed: app.deployed,
    containerCount: app.containers.length,
    runningCount: app.containers.filter((c) => c.state === "running").length,
    lastRun: app.lastRun,
  })
  const running = app.containers.filter((c) => c.state === "running").length
  const selectedRun = search.run ?? runs?.items[0]?.id
  // Start / stop / restart: an app with containers, never a system app (the proxy; TimeOps is hidden anyway).
  const controllable = app.containers.length > 0 && template?.category !== "system"
  // Something may run on the host: deployed, or containers left by a failed first apply.
  const onHost = app.deployed || app.containers.length > 0
  /** Apply and uninstall in a protected environment: the name to type. */
  const protectedName = app.environment?.protected ? app.environment.name : undefined
  const controlApp = (action: "start" | "stop" | "restart") => {
    setRunError(null)
    control.mutate(
      { appId, action },
      {
        onSettled: () => setControlConfirm(null),
        onError: (e) => setRunError(failure(e)),
      }
    )
  }
  /** One container of the app, through the host's container actions; then the stored containers are read again. */
  const actOnContainer = (name: string, action: "start" | "stop" | "restart") => {
    setRunError(null)
    containerAction.mutate(
      { hostId: app.dockerHostId, action, containers: [name] },
      { onSuccess: readContainers, onError: (e) => setRunError(failure(e)) }
    )
  }

  const run = (mode: DockerAppRunMode) => {
    setRunError(null)
    start.mutate(
      // The dialogs below made the user type a protected environment's name before this call.
      {
        appId,
        request: { mode, fromRunId: null, confirmEnvironment: app.environment?.name ?? null },
      },
      {
        onSuccess: (started) => {
          setConfirmMode(null)
          setHistoryPage(1)
          setSearch({ tab: "runs", run: started.id })
        },
        onError: (e) => {
          setConfirmMode(null)
          setRunError(failure(e))
        },
      }
    )
  }
  const readContainers = () => {
    setRefreshError(null)
    refresh.mutate(appId, { onError: (e) => setRefreshError(failure(e)) })
  }

  return (
    // The Logs and Exec tabs take the rest of the window: the page becomes a full-height column there only (the
    // other tabs grow with their content and the page scrolls).
    <div
      className={cn(
        "flex flex-col gap-6 p-6",
        (tab === "logs" || tab === "exec" || tab === "overview") && "h-full min-h-0"
      )}
    >
      {/* The header card and the tabs stay at the top while the page scrolls: state, actions and tabs in reach. */}
      <StickyTop padding="detail" className="gap-4">
        <div className="rounded-xl border bg-card p-5">
          <div className="flex flex-col gap-4 lg:flex-row lg:items-center lg:justify-between">
            <div className="min-w-0 space-y-1.5">
              <div className="flex flex-wrap items-center gap-3">
                <Button
                  variant="ghost"
                  size="icon-sm"
                  aria-label="Back to Docker apps"
                  render={<Link to="/docker-apps" />}
                >
                  <Icon name="back" />
                </Button>
                <DockerAppLogo
                  icon={templates?.find((t) => t.name === app.template)?.icon ?? null}
                  className="size-8"
                />
                <h1 className="truncate text-page-title">{app.name}</h1>
                <AppStateText state={state} />
                {app.needsApply && <NeedsApplyBadge />}
                {app.environment && <EnvironmentBadge environment={app.environment} />}
              </div>
              <div className="flex flex-wrap items-center gap-2 pt-0.5 text-xs text-muted-foreground tabular-nums">
                <span>
                  Host:{" "}
                  <span className="font-mono text-subtle-foreground">
                    {app.dockerHostName ?? "deleted host"}
                  </span>
                </span>
                <span aria-hidden>·</span>
                <ComposeProjectText project={app.composeProject} />
                <span aria-hidden>·</span>
                <span className="text-subtle-foreground">
                  {app.template
                    ? `Template: ${template?.title ?? app.template} v${app.templateVersion}`
                    : "Compose file"}
                </span>
                {limitsSummary(app.limits) && (
                  <>
                    <span aria-hidden>·</span>
                    <span>
                      Limits:{" "}
                      <span className="font-mono text-subtle-foreground">
                        {limitsSummary(app.limits)}
                      </span>
                    </span>
                  </>
                )}
                <span aria-hidden>·</span>
                <span>
                  Containers:{" "}
                  <span className="font-mono text-subtle-foreground">
                    {running}/{app.containers.length} up
                  </span>
                </span>
                <span aria-hidden>·</span>
                <span>
                  {app.lastAppliedAt
                    ? `Rev ${app.revision} applied ${formatAgo(app.lastAppliedAt)}`
                    : "Never applied"}
                </span>
                <span aria-hidden>·</span>
                <span>
                  Last run: <LastRunText run={app.lastRun} />
                </span>
              </div>
            </div>

            <div className="flex shrink-0 flex-wrap items-center gap-2">
              <Button
                disabled={start.isPending || app.composeUnreadable}
                onClick={() => setConfirmMode("apply")}
              >
                <Icon name="apply" data-icon="inline-start" />
                Apply
              </Button>
              <Button
                variant="outline"
                disabled={start.isPending || app.composeUnreadable}
                onClick={() => run("plan")}
              >
                <Icon name="plan" data-icon="inline-start" />
                Plan
              </Button>
              {controllable &&
                (running === 0 ? (
                  <Button
                    variant="outline"
                    disabled={control.isPending}
                    onClick={() => controlApp("start")}
                  >
                    <Icon name="play" data-icon="inline-start" />
                    {control.isPending ? "Starting…" : "Start"}
                  </Button>
                ) : (
                  <>
                    <Button
                      variant="outline"
                      disabled={control.isPending}
                      onClick={() => setControlConfirm("restart")}
                    >
                      <Icon name="restart" data-icon="inline-start" />
                      Restart
                    </Button>
                    <Button
                      variant="outline"
                      disabled={control.isPending}
                      onClick={() => setControlConfirm("stop")}
                    >
                      <Icon name="stop" data-icon="inline-start" />
                      Stop
                    </Button>
                  </>
                ))}
              {onHost && (
                <Button
                  variant="outline"
                  disabled={start.isPending}
                  onClick={() => setConfirmMode("uninstall")}
                >
                  <Icon name="pause" data-icon="inline-start" />
                  Uninstall
                </Button>
              )}
              <Button
                variant="outline"
                className="text-destructive hover:border-destructive/30 hover:bg-destructive/10 hover:text-destructive"
                onClick={() => {
                  setDeleteVolumes(false)
                  setUninstallFirst(true)
                  setDeleting(true)
                  // Read the containers again: the choice below depends on what really runs on the host.
                  refresh.mutate(appId)
                }}
              >
                <Icon name="delete" data-icon="inline-start" />
                Delete
              </Button>
            </div>
          </div>
        </div>

        <PageTabs
          value={tab}
          onValueChange={(next) => setSearch({ tab: next })}
          tabs={[
            { value: "overview", label: "Overview" },
            { value: "containers", label: `Containers (${app.containers.length})` },
            { value: "domains", label: "Domains" },
            { value: "logs", label: "Logs" },
            { value: "exec", label: "Exec" },
            { value: "volumes", label: "Volumes" },
            { value: "configuration", label: "Configuration" },
            { value: "runs", label: `Runs (${runs?.total ?? "…"})` },
          ]}
        />
      </StickyTop>

      {app.composeUnreadable && (
        <ErrorBanner
          title="Compose file unreadable"
          message={`The compose file cannot be decrypted (the encryption keys of this installation changed).${
            app.template ? " Save its configuration again." : " Paste it again in Configuration."
          }`}
        />
      )}

      {runError && (
        <ErrorBanner
          title={
            runError.code === "DOCKER_APP_HOST_BUSY" || runError.code === "DOCKER_APP_SERVER_BUSY"
              ? "Docker host busy"
              : "The run did not start"
          }
          code={runError.code}
          message={runError.message}
          onDismiss={() => setRunError(null)}
          action={
            runError.code === "DOCKER_APP_HOST_BUSY" && (
              <Button variant="outline" size="sm" onClick={() => setInspectBusy(true)}>
                <Icon name="logs" data-icon="inline-start" />
                Inspect active run
              </Button>
            )
          }
        />
      )}
      <BusyRunSheet
        open={inspectBusy}
        onOpenChange={setInspectBusy}
        workspaceId={workspaceId}
        dockerHostId={app.dockerHostId}
      />

      {tab === "domains" && (
        <DockerDomainsTab
          workspaceId={workspaceId}
          appId={appId}
          appName={app.name}
          dockerHostId={app.dockerHostId}
        />
      )}

      {tab === "overview" && (
        <div className="flex min-h-0 flex-1 flex-col gap-4">
          {refreshError && (
            <ErrorBanner
              tone="warning"
              title="Docker host unreachable"
              code={refreshError.code}
              message={refreshError.message}
            />
          )}
          <DockerAppOverview
            workspaceId={workspaceId}
            app={app}
            refreshing={refresh.isPending}
            onRefresh={readContainers}
            view={search.view ?? "graph"}
            onViewChange={(view) => setSearch({ tab: "overview", view })}
          />
        </div>
      )}

      {tab === "containers" && (
        <div className="space-y-4">
          <div className="flex items-center justify-between gap-4">
            <p className="text-xs text-muted-foreground">
              Container state read from{" "}
              <span className="font-mono text-subtle-foreground">{app.dockerHostName ?? "—"}</span>{" "}
              {app.containersAt ? formatAgo(app.containersAt) : "(not read yet)"}
            </p>
            <Button
              variant="outline"
              size="sm"
              disabled={refresh.isPending}
              onClick={readContainers}
            >
              <Icon
                name="refresh"
                data-icon="inline-start"
                className={refresh.isPending ? "animate-spin" : undefined}
              />
              {refresh.isPending ? "Reading the host…" : "Refresh"}
            </Button>
          </div>

          {refreshError && (
            <ErrorBanner
              tone="warning"
              title="Docker host unreachable"
              code={refreshError.code}
              message={refreshError.message}
              action={
                <Button variant="outline" size="sm" onClick={readContainers}>
                  Retry
                </Button>
              }
            />
          )}

          {app.connection && (
            <DockerConnectionCard
              connection={app.connection}
              deployed={app.deployed}
              variableGroupIds={app.variableGroupIds}
              onReveal={async (input) => (await revealValue.mutateAsync({ appId, input })).value}
            />
          )}

          <div className="overflow-hidden rounded-xl border bg-card">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead className="px-4">Service</TableHead>
                  <TableHead className="px-4">Image</TableHead>
                  <TableHead className="px-4">State</TableHead>
                  <TableHead className="px-4">Ports</TableHead>
                  <TableHead className="px-4 text-right">Status</TableHead>
                  <TableHead className="w-32 px-2">
                    <span className="sr-only">Actions</span>
                  </TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {app.containers.length === 0 ? (
                  <TableRow className="hover:bg-transparent">
                    <TableCell
                      colSpan={CONTAINER_COLUMNS}
                      className="px-4 py-10 text-center text-xs text-muted-foreground"
                    >
                      {app.deployed
                        ? "No containers: refresh to read them from the host."
                        : "No containers yet. Apply this app to start them."}
                    </TableCell>
                  </TableRow>
                ) : (
                  app.containers.map((c) => {
                    const ports = formatPorts(c.ports)
                    return (
                      <TableRow key={c.name}>
                        <TableCell className="px-4 py-3">
                          <div className="font-medium">{c.service}</div>
                          <div className="font-mono text-[11.5px] text-muted-foreground">
                            {c.name}
                          </div>
                        </TableCell>
                        <TableCell className="max-w-60 truncate px-4 font-mono text-xs text-subtle-foreground">
                          {c.image}
                        </TableCell>
                        <TableCell className="px-4">
                          <ContainerStateText state={c.state} health={c.health} />
                        </TableCell>
                        <TableCell className="px-4 font-mono text-xs text-subtle-foreground">
                          {ports.length > 0 ? ports.join(", ") : "—"}
                        </TableCell>
                        <TableCell className="px-4 text-right text-xs whitespace-nowrap text-muted-foreground">
                          {c.status || "—"}
                        </TableCell>
                        <TableCell className="px-2 text-right">
                          {controllable && (
                            <DropdownMenu>
                              <DropdownMenuTrigger
                                render={
                                  <Button
                                    variant="ghost"
                                    size="icon-xs"
                                    className="mr-1.5"
                                    aria-label={`Start, stop or restart ${c.name}`}
                                    disabled={containerAction.isPending}
                                  />
                                }
                              >
                                <Icon name="more" />
                              </DropdownMenuTrigger>
                              <DropdownMenuContent align="end" className="w-44">
                                {c.state !== "running" ? (
                                  <DropdownMenuItem onClick={() => actOnContainer(c.name, "start")}>
                                    <Icon name="play" />
                                    Start
                                  </DropdownMenuItem>
                                ) : (
                                  <>
                                    <DropdownMenuItem
                                      onClick={() => actOnContainer(c.name, "restart")}
                                    >
                                      <Icon name="restart" />
                                      Restart
                                    </DropdownMenuItem>
                                    <DropdownMenuItem
                                      onClick={() => actOnContainer(c.name, "stop")}
                                    >
                                      <Icon name="stop" />
                                      Stop
                                    </DropdownMenuItem>
                                  </>
                                )}
                              </DropdownMenuContent>
                            </DropdownMenu>
                          )}
                          <Button
                            variant="outline"
                            size="xs"
                            onClick={() => setSearch({ tab: "logs", container: c.name })}
                          >
                            Logs
                          </Button>
                          <Button
                            variant="outline"
                            size="xs"
                            className="ml-1.5"
                            disabled={c.state !== "running"}
                            onClick={() => setSearch({ tab: "exec", container: c.name })}
                          >
                            Exec
                          </Button>
                        </TableCell>
                      </TableRow>
                    )
                  })
                )}
              </TableBody>
            </Table>
          </div>
        </div>
      )}

      {tab === "logs" && (
        <LogsTab
          dockerHostId={app.dockerHostId}
          containers={app.containers}
          selected={search.container}
          onSelect={(container) => setSearch({ container })}
        />
      )}

      {tab === "exec" && (
        <ExecTab
          dockerHostId={app.dockerHostId}
          containers={app.containers}
          selected={search.container}
          onSelect={(container) => setSearch({ container })}
        />
      )}

      {tab === "volumes" && workspaceId && (
        <DockerVolumesTab
          workspaceId={workspaceId}
          hostId={app.dockerHostId}
          hostName={app.dockerHostName}
          project={app.composeProject}
        />
      )}

      {tab === "configuration" && (
        <ConfigurationForm
          // A new form after each save (or a change elsewhere) starts from the stored values.
          key={`${app.id}:${app.updatedAt ?? app.createdAt}`}
          app={app}
          template={template}
          workspaceId={workspaceId}
          onReveal={async (input) => (await revealValue.mutateAsync({ appId, input })).value}
        />
      )}

      {tab === "runs" && (
        <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-12">
          <div className="overflow-hidden rounded-xl border bg-card xl:col-span-4">
            <div className="flex h-10 items-center justify-between border-b px-4">
              <h3 className="text-xs font-semibold">Run history</h3>
              <span className="font-mono text-xs text-muted-foreground">{runs?.total ?? "…"}</span>
            </div>
            <div className="divide-y">
              {(history?.items.length ?? 0) === 0 ? (
                <p className="p-6 text-center text-xs text-muted-foreground">
                  No runs yet. Plan to check the compose file on the host.
                </p>
              ) : (
                history?.items.map((r) => (
                  <Button
                    key={r.id}
                    type="button"
                    variant="ghost"
                    onClick={() => setSearch({ run: r.id })}
                    aria-current={r.id === selectedRun}
                    className="block h-auto! w-full rounded-none px-4 py-3 text-left font-normal whitespace-normal hover:bg-raised aria-[current=true]:bg-primary-soft"
                  >
                    <div className="flex items-center justify-between gap-2">
                      <RunStatusBadge status={r.status} />
                      <span className="text-xs text-muted-foreground tabular-nums">
                        {formatAgo(r.queuedAt)}
                      </span>
                    </div>
                    <div className="mt-1.5 flex items-center justify-between gap-2 text-xs">
                      <span className="flex items-center gap-2">
                        <DockerRunModeBadge mode={r.mode} />
                        <span className="text-subtle-foreground">{r.triggeredBy}</span>
                      </span>
                      <span className="font-mono text-muted-foreground tabular-nums">
                        {r.startedAt ? formatDuration(r.startedAt, r.finishedAt) : "—"}
                      </span>
                    </div>
                  </Button>
                ))
              )}
            </div>
            <CompactPagination
              page={runPage}
              pages={runPages}
              onPageChange={setHistoryPage}
              previousLabel="Newer runs"
              nextLabel="Older runs"
            />
          </div>
          <div className="overflow-hidden rounded-xl border bg-card xl:col-span-8">
            {selectedRun ? (
              <DockerRunInspector key={selectedRun} workspaceId={workspaceId} runId={selectedRun} />
            ) : (
              <p className="p-12 text-center text-sm text-muted-foreground">
                Select a run, or start a plan to see its log here.
              </p>
            )}
          </div>
        </div>
      )}

      <ConfirmDialog
        open={controlConfirm !== null}
        onOpenChange={(open) => !open && setControlConfirm(null)}
        destructive={controlConfirm === "stop"}
        title={controlConfirm === "stop" ? `Stop ${app.name}` : `Restart ${app.name}`}
        description={[
          controlConfirm === "stop"
            ? "Stops the app's containers (dependents first). It stays stopped, also after a server reboot, until Start or Apply."
            : "Stops the app's containers and starts them again in dependency order: the same containers, so saved changes are not applied.",
          app.needsApply ? "This app has changes not applied: use Apply for them." : null,
        ]
          .filter(Boolean)
          .join(" ")}
        confirmLabel={controlConfirm === "stop" ? "Stop" : "Restart"}
        pendingLabel={controlConfirm === "stop" ? "Stopping…" : "Restarting…"}
        isPending={control.isPending}
        onConfirm={() => controlConfirm && controlApp(controlConfirm)}
      />
      <ConfirmDialog
        open={confirmMode !== null}
        onOpenChange={(open) => !open && setConfirmMode(null)}
        destructive={confirmMode === "uninstall"}
        title={confirmMode === "uninstall" ? `Uninstall ${app.name}` : `Apply ${app.name}`}
        description={[
          confirmMode === "uninstall"
            ? "Runs docker compose down on the host: the containers stop and are removed. Volumes and the project directory are kept: delete volumes in the Volumes tab."
            : "Writes the compose file on the host, pulls the images and starts the services (docker compose up).",
          protectedName && `${protectedName} is a protected environment: type its name.`,
        ]
          .filter(Boolean)
          .join(" ")}
        confirmLabel={confirmMode === "uninstall" ? "Uninstall" : "Apply"}
        confirmText={protectedName}
        pendingLabel="Starting…"
        isPending={start.isPending}
        onConfirm={() => confirmMode && run(confirmMode)}
      />
      <ConfirmDialog
        open={deleting}
        onOpenChange={setDeleting}
        destructive
        title={`Delete ${app.name}`}
        description={
          !onHost
            ? "Removes the Docker app from TimeOps. Its run history stays."
            : uninstallFirst
              ? `Its containers still run on the host: TimeOps uninstalls it first (docker compose down, a run you can follow in Runs), then removes it. If the uninstall fails, nothing is deleted.${protectedName ? ` ${protectedName} is a protected environment: type its name.` : ""}`
              : "Forgets the app in TimeOps and leaves its containers running on the host."
        }
        confirmLabel={!onHost ? "Delete" : uninstallFirst ? "Uninstall and delete" : "Forget"}
        // Uninstalling in a protected environment: its name confirms both the uninstall and the delete.
        confirmText={onHost && uninstallFirst && protectedName ? protectedName : app.name}
        pendingLabel={onHost && uninstallFirst ? "Uninstalling…" : "Deleting…"}
        isPending={remove.isPending}
        extra={
          <FieldGroup className="gap-3">
            {onHost && (
              <Field orientation="horizontal">
                <Checkbox
                  id="uninstall-first"
                  checked={uninstallFirst}
                  disabled={remove.isPending}
                  onCheckedChange={(checked) => setUninstallFirst(checked === true)}
                />
                <FieldLabel htmlFor="uninstall-first" className="text-xs font-normal">
                  Uninstall first (stop and remove its containers)
                </FieldLabel>
              </Field>
            )}
            <Field orientation="horizontal">
              <Checkbox
                id="delete-volumes"
                checked={deleteVolumes}
                disabled={remove.isPending}
                onCheckedChange={(checked) => setDeleteVolumes(checked === true)}
              />
              <FieldLabel htmlFor="delete-volumes" className="text-xs font-normal">
                <span>
                  Also delete its volumes{" "}
                  <span className="font-mono text-subtle-foreground">{app.composeProject}_*</span>
                  <span className="text-destructive"> (their data is lost)</span>
                </span>
              </FieldLabel>
            </Field>
          </FieldGroup>
        }
        onConfirm={() =>
          remove.mutate(
            {
              appId,
              forget: onHost && !uninstallFirst,
              uninstall: onHost && uninstallFirst,
              deleteVolumes,
              confirmEnvironment: app.environment?.name ?? null,
            },
            { onSuccess: () => void navigate({ to: "/docker-apps" }) }
          )
        }
      />
    </div>
  )
}

/**
 * The Configuration tab: template inputs (or the compose file), start timeout and
 * variable group. Saving changes the stored app only; the next apply changes the host.
 */
function ConfigurationForm({
  app,
  template,
  workspaceId,
  onReveal,
}: {
  app: DockerApp
  template: DockerTemplate | undefined
  workspaceId: string
  onReveal: (input: string) => Promise<string>
}) {
  const update = useUpdateDockerApp(workspaceId, { meta: { skipErrorToast: true } })
  const { data: allSecrets } = useGetSecretList(workspaceId)
  const { data: allVariables } = useGetVariableList(workspaceId)
  const { data: groups } = useGetVariableGroupList(workspaceId)
  const [compose, setCompose] = useState(app.compose ?? "")
  const [timeout, setTimeoutSeconds] = useState(String(app.timeoutSeconds))
  const [groupIds, setGroupIds] = useState<string[]>(app.variableGroupIds)
  const [environmentId, setEnvironmentId] = useState(app.environment?.id ?? "")
  const [environmentError, setEnvironmentError] = useState<string | null>(null)
  const [values, setValues] = useState<TemplateValues>(app.inputs)
  // Inputs referencing a workspace secret show their reference; stored values stay empty = keep.
  const [secrets, setSecrets] = useState<TemplateValues>(() =>
    Object.fromEntries(
      Object.entries(app.templateSecrets).map(([input, name]) => [input, secretReference(name)])
    )
  )
  const [problems, setProblems] = useState<Record<string, string>>({})
  const [limits, setLimits] = useState<LimitsForm>(() => limitsForm(app.limits))
  const [limitProblems, setLimitProblems] = useState<Record<string, string>>({})
  const [saveError, setSaveError] = useState<Failure | null>(null)
  const [saved, setSaved] = useState(false)
  const editor = useRef<EditorView | null>(null)
  const workspaceSecrets = resolvedSecrets(allSecrets ?? [], groupIds)
  const workspaceVariables = resolvedSecrets(allVariables ?? [], groupIds)
  const variableGroups = dockerGroupBinding(groups ?? [], workspaceId, groupIds, setGroupIds)
  const insert = (text: string) => {
    const view = editor.current
    if (!view) return
    view.dispatch(view.state.replaceSelection(text))
    view.focus()
  }

  if (app.template && !template)
    return (
      <ErrorBanner
        message={`The template "${app.template}" is not available in this TimeOps version.`}
      />
    )

  const save = (e: React.FormEvent) => {
    e.preventDefault()
    setSaveError(null)
    setProblems({})
    setEnvironmentError(null)
    setSaved(false)
    const parsed = app.template ? parseLimits(limits) : null
    setLimitProblems(parsed?.problems ?? {})
    if (parsed && !parsed.limits) return
    update.mutate(
      {
        appId: app.id,
        // A template app is edited through its inputs; an empty secret field keeps the stored value.
        request: app.template
          ? {
              compose: null,
              timeoutSeconds: Number(timeout) || null,
              variableGroupIds: groupIds,
              inputs: values,
              secretInputs: Object.fromEntries(
                Object.entries(secrets).filter(
                  ([input, v]) => v && v !== secretReference(app.templateSecrets[input] ?? "")
                )
              ),
              limits: parsed?.limits ?? null,
              // Null = none: the field always sends the current pick.
              environmentId: environmentId || null,
            }
          : {
              compose,
              timeoutSeconds: Number(timeout) || null,
              variableGroupIds: groupIds,
              environmentId: environmentId || null,
            },
      },
      {
        onSuccess: () => setSaved(true),
        onError: (error) => {
          const limitErrors = limitsProblems(getErrorDetails(error))
          const code = getErrorCode(error)
          if (code === "DOCKER_APP_TEMPLATE_INPUT_INVALID")
            setProblems(templateProblems(getErrorDetails(error)))
          else if (code === "ENVIRONMENT_NOT_ALLOWED" || code === "ENVIRONMENT_NOT_FOUND")
            setEnvironmentError(getErrorMessage(error))
          else if (Object.keys(limitErrors).length > 0) setLimitProblems(limitErrors)
          else setSaveError(failure(error))
        },
      }
    )
  }

  return (
    <form onSubmit={save} className="space-y-6">
      {saveError && (
        <ErrorBanner
          code={saveError.code}
          message={saveError.message}
          onDismiss={() => setSaveError(null)}
        />
      )}
      {saved && (
        <div
          role="status"
          className="rounded-lg border border-success/30 bg-success/10 px-4 py-3 text-sm"
        >
          Configuration saved. Apply to change the host.
        </div>
      )}

      <fieldset disabled={update.isPending} className="space-y-5 rounded-xl border bg-card p-5">
        <div className="grid gap-4 sm:grid-cols-2">
          <Field>
            <FieldLabel htmlFor="docker-app-timeout">Start timeout (seconds)</FieldLabel>
            <Input
              id="docker-app-timeout"
              type="number"
              value={timeout}
              onChange={(e) => setTimeoutSeconds(e.target.value)}
            />
            <FieldDescription className="text-xs">
              How long an apply waits for the services to become healthy.
            </FieldDescription>
          </Field>
          <Field>
            <FieldLabel>Variable group</FieldLabel>
            <DockerVariableGroupField
              groups={groups ?? []}
              workspaceId={workspaceId}
              value={groupIds}
              onChange={template ? undefined : setGroupIds}
              disabled={update.isPending}
            />
          </Field>
          {/* System apps (the proxy) are run by TimeOps itself and take no environment. */}
          {template?.category !== "system" && (
            <DockerEnvironmentField
              workspaceId={workspaceId}
              dockerHostId={app.dockerHostId}
              value={environmentId}
              onChange={(next) => {
                setEnvironmentId(next)
                setEnvironmentError(null)
              }}
              onPrefill={() => {}}
              prefill={false}
              disabled={update.isPending}
              error={environmentError}
            />
          )}
        </div>

        {template ? (
          <>
            <div className="space-y-4 border-t pt-4">
              <div>
                <h3 className="text-sm font-semibold">
                  Template inputs · {template.title} v{app.templateVersion}
                </h3>
                <p className="mt-0.5 text-xs text-muted-foreground">
                  A shown or copied password is fetched from the Api (recorded in the audit log) and
                  never cached.
                </p>
              </div>
              <TemplateInputsForm
                template={template}
                values={values}
                secrets={secrets}
                onValuesChange={setValues}
                onSecretsChange={setSecrets}
                problems={problems}
                editing
                disabled={update.isPending}
                workspaceSecrets={workspaceSecrets}
                variableGroups={variableGroups}
                storedInputs={template.inputs
                  .filter((i) => i.type === "secret" && !(i.name in app.templateSecrets))
                  .map((i) => i.name)}
                onReveal={onReveal}
              />
              <ResourceLimitsFields
                value={limits}
                onChange={(next) => {
                  setLimits(next)
                  setLimitProblems({})
                }}
                problems={limitProblems}
                disabled={update.isPending}
                defaultOpen={limitsSummary(app.limits) !== null || hasAdvancedLimits(app.limits)}
                defaultAdvancedOpen={hasAdvancedLimits(app.limits)}
              />
            </div>
            <div className="space-y-2 border-t pt-4">
              <div>
                <h3 className="text-sm font-semibold">Compose file</h3>
                <p className="text-xs text-muted-foreground">
                  Generated from the template (read-only; saving renders it again).
                </p>
              </div>
              <div className="h-96 overflow-hidden rounded-lg border">
                <YamlEditor value={app.compose ?? ""} readOnly />
              </div>
            </div>
          </>
        ) : (
          <div className="space-y-2 border-t pt-4">
            <div className="flex items-center justify-between gap-2">
              <div>
                <h3 className="text-sm font-semibold">Compose file</h3>
                <p className="text-xs text-muted-foreground">
                  Reference workspace variables with{" "}
                  <span className="font-mono">{"${{ vars.NAME }}"}</span> and secrets with{" "}
                  <span className="font-mono">{"${{ secrets.NAME }}"}</span>.
                </p>
              </div>
              <div className="flex gap-2">
                <VariablePicker
                  variables={workspaceVariables}
                  onInsert={insert}
                  disabled={update.isPending}
                />
                <SecretPicker
                  secrets={workspaceSecrets}
                  onInsert={insert}
                  disabled={update.isPending}
                  groups={variableGroups}
                />
              </div>
            </div>
            <div className="h-[28rem] overflow-hidden rounded-lg border">
              <YamlEditor
                value={compose}
                onChange={setCompose}
                onCreateEditor={(view) => (editor.current = view)}
              />
            </div>
          </div>
        )}

        <div className="flex items-center justify-end gap-2 border-t pt-4">
          <IconButton
            icon="undo"
            label="Discard changes"
            onClick={() => {
              setCompose(app.compose ?? "")
              setValues(app.inputs)
              setSecrets(
                Object.fromEntries(
                  Object.entries(app.templateSecrets).map(([input, name]) => [
                    input,
                    secretReference(name),
                  ])
                )
              )
              setTimeoutSeconds(String(app.timeoutSeconds))
              setGroupIds(app.variableGroupIds)
              setEnvironmentId(app.environment?.id ?? "")
              setEnvironmentError(null)
              setProblems({})
              setLimits(limitsForm(app.limits))
              setLimitProblems({})
            }}
          />
          <Button type="submit" disabled={update.isPending}>
            {update.isPending ? (
              <Spinner data-icon="inline-start" />
            ) : (
              <Icon name="upload" data-icon="inline-start" />
            )}
            {update.isPending ? "Saving…" : "Save configuration"}
          </Button>
        </div>
      </fieldset>
    </form>
  )
}

/**
 * The run keeping the Docker host busy (`DOCKER_APP_HOST_BUSY`, "Inspect active run"): the newest queued or
 * running run on the host, shown with its log and Cancel.
 */
function BusyRunSheet({
  open,
  onOpenChange,
  workspaceId,
  dockerHostId,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId: string
  dockerHostId: string
}) {
  const { data, isLoading } = useGetDockerAppRunList(open ? workspaceId : undefined, {
    dockerHostId,
    pageSize: BUSY_LOOKUP,
  })
  const active = data?.items.find(isActive)
  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent
        side="right"
        className="w-full gap-0 overflow-y-auto p-0 data-[side=right]:sm:max-w-3xl"
      >
        <div className="border-b p-4">
          <SheetTitle className="text-sm">
            Active run on this host{active ? `: ${active.appName}` : ""}
          </SheetTitle>
          <SheetDescription className="text-xs">
            Inspect or cancel the run that keeps this Docker host busy.
          </SheetDescription>
        </div>
        {active ? (
          <DockerRunInspector workspaceId={workspaceId} runId={active.id} />
        ) : (
          <p className="p-6 text-xs text-muted-foreground">
            {isLoading
              ? "Looking for the run…"
              : "No run is active on this host any more: start yours again."}
          </p>
        )}
      </SheetContent>
    </Sheet>
  )
}

/**
 * The Logs tab: a select of the app's containers (service, container name, state), then the container's log.
 * The selected container is in the URL (`?container=`), so the containers table opens it.
 */
function LogsTab({
  dockerHostId,
  containers,
  selected,
  onSelect,
}: {
  dockerHostId: string
  containers: DockerApp["containers"]
  selected: string | undefined
  onSelect: (container: string) => void
}) {
  if (containers.length === 0)
    return (
      <div className="space-y-1 rounded-xl border bg-card p-12 text-center">
        <p className="text-sm font-medium">No containers</p>
        <p className="text-xs text-muted-foreground">
          Apply this app to start its containers, then read their logs here.
        </p>
      </div>
    )
  const active = containers.find((c) => c.name === selected) ?? containers[0]
  const items = containers.map((c) => ({ value: c.name, label: `${c.service} (${c.name})` }))
  return (
    <div className="flex min-h-0 flex-1 flex-col overflow-hidden rounded-xl border bg-card">
      <DockerContainerLogs
        // A new viewer per container: its options and Live start fresh.
        key={active.name}
        dockerHostId={dockerHostId}
        container={active.name}
        running={active.state === "running"}
        leading={
          <>
            <Select items={items} value={active.name} onValueChange={(v) => v && onSelect(v)}>
              <SelectTrigger size="sm" className="w-64 font-mono text-xs" aria-label="Container">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {containers.map((c) => (
                  <SelectItem key={c.name} value={c.name} className="font-mono text-xs">
                    {c.service} ({c.name}) · {c.state}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            <ContainerStateText state={active.state} health={active.health} />
          </>
        }
      />
    </div>
  )
}

/**
 * The Exec tab: a select of the app's containers, then a shell in the chosen one. The shell opens on
 * Connect (switching to the tab opens nothing and records nothing in the audit log) and closes on Disconnect, when the
 * container changes, or when the page is left.
 */
function ExecTab({
  dockerHostId,
  containers,
  selected,
  onSelect,
}: {
  dockerHostId: string
  containers: DockerApp["containers"]
  selected: string | undefined
  onSelect: (container: string) => void
}) {
  const [connected, setConnected] = useState<string | null>(null)
  if (containers.length === 0)
    return (
      <div className="space-y-1 rounded-xl border bg-card p-12 text-center">
        <p className="text-sm font-medium">No containers</p>
        <p className="text-xs text-muted-foreground">
          Apply this app to start its containers, then open a shell in one here.
        </p>
      </div>
    )
  const active = containers.find((c) => c.name === selected) ?? containers[0]
  const running = active.state === "running"
  const items = containers.map((c) => ({ value: c.name, label: `${c.service} (${c.name})` }))
  const open = connected === active.name
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4">
      <div className="flex flex-wrap items-center gap-2.5 rounded-xl border bg-card p-3">
        <Select
          items={items}
          value={active.name}
          onValueChange={(v) => {
            if (!v) return
            setConnected(null)
            onSelect(v)
          }}
        >
          <SelectTrigger size="sm" className="w-64 font-mono text-xs" aria-label="Container">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {containers.map((c) => (
              <SelectItem key={c.name} value={c.name} className="font-mono text-xs">
                {c.service} ({c.name}) · {c.state}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <ContainerStateText state={active.state} health={active.health} />
        <span className="text-xs text-muted-foreground">
          bash, else sh · opening a shell is recorded in the audit log
        </span>
        <div className="ml-auto">
          {open ? (
            <Button variant="outline" size="sm" onClick={() => setConnected(null)}>
              <Icon name="close" data-icon="inline-start" />
              Disconnect
            </Button>
          ) : (
            <Button size="sm" disabled={!running} onClick={() => setConnected(active.name)}>
              <Icon name="shell" data-icon="inline-start" />
              Connect
            </Button>
          )}
        </div>
      </div>
      {open ? (
        <DockerContainerShell
          key={active.name}
          dockerHostId={dockerHostId}
          container={active.name}
          className="flex-1"
        />
      ) : (
        <div className="rounded-xl border bg-card p-12 text-center text-xs text-muted-foreground">
          {running
            ? "Connect to open a shell in this container."
            : "The container is not running: start it (apply the app) to open a shell."}
        </div>
      )}
    </div>
  )
}

/** The app's compose project on the host (containers and volumes carry it), with a copy button. */
function ComposeProjectText({ project }: { project: string }) {
  const { copied, copy } = useCopy()
  return (
    <span className="inline-flex items-center gap-1">
      Project: <span className="font-mono text-subtle-foreground">{project}</span>
      <IconButton
        icon={copied ? "copied" : "copy"}
        label={copied ? "Copied" : `Copy ${project}`}
        size="xs"
        iconClassName={copied ? "text-success" : undefined}
        onClick={() => copy(project)}
      />
    </span>
  )
}
