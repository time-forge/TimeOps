import { useState, type ReactNode } from "react"
import { Link, createFileRoute, useNavigate } from "@tanstack/react-router"
import { z } from "zod"

import type { DockerContainerDetail } from "@/@types/models"
import { useContainerActions } from "@/components/docker/docker-container-actions"
import { DockerContainerLogs } from "@/components/docker/docker-container-logs"
import { DockerContainerShell } from "@/components/docker/docker-container-shell"
import { ManagedByBadge } from "@/components/docker/managed-by-badge"
import { Icon } from "@/components/shared/icons"
import { IconButton } from "@/components/shared/icon-button"
import { PageTabs } from "@/components/shared/page-tabs"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { StickyTop } from "@/components/shared/sticky-top"
import { Button } from "@/components/ui/button"
import { Card, CardAction, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import {
  DOCKER_HOST_POLL_MS,
  useGetDockerContainer,
  useGetDockerHostList,
} from "@/hooks/api/use-docker"
import { useCopy } from "@/hooks/use-copy"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorCode } from "@/lib/api-response"
import { CONTAINER_NOT_FOUND, containerStateTone, isProtected } from "@/lib/docker-host"
import { formatAgo, formatBytes } from "@/lib/format"
import { cn } from "@/lib/utils"
import { useUiStore } from "@/store/ui"

const TABS = ["overview", "logs", "exec"] as const
type Tab = (typeof TABS)[number]

const searchSchema = z.object({
  tab: z.enum(TABS).optional().catch(undefined),
})

export const Route = createFileRoute("/_app/docker-hosts/$hostId/containers/$container")({
  validateSearch: searchSchema,
  component: DockerContainerPage,
})

const NANO_CPUS_PER_CPU = 1_000_000_000
const SHORT_ID = 12

/**
 * One container of a Docker host (any container, not only TimeOps' apps): Overview from Docker's inspect (never its
 * environment, command or health-check output), its log, and a shell in it. Start / Restart / Stop / Delete as on the
 * host's list (the same confirmations); TimeOps itself is protected.
 */
function DockerContainerPage() {
  const { hostId, container } = Route.useParams()
  const search = Route.useSearch()
  const tab: Tab = search.tab ?? "overview"
  const navigate = useNavigate({ from: Route.fullPath })
  const workspaceId = useWorkspaceId()
  const host = useGetDockerHostList(workspaceId).data?.find((h) => h.id === hostId)
  const live = useUiStore((s) => s.livePolling)
  const setLive = useUiStore((s) => s.setLivePolling)
  const { data, isLoading, isFetching, error, refetch } = useGetDockerContainer(
    workspaceId,
    hostId,
    container,
    live
  )
  const actions = useContainerActions(hostId, {
    onDeleted: () => void navigate({ to: "/docker-hosts/$hostId/containers", params: { hostId } }),
  })

  if (!data) {
    if (getErrorCode(error) === CONTAINER_NOT_FOUND) {
      return (
        <div className="p-6">
          <div className="space-y-2 rounded-xl border bg-card p-12 text-center">
            <p className="text-sm font-medium">No container {container}</p>
            <p className="text-xs text-muted-foreground">
              It was deleted, or created again under another name.
            </p>
            <Button
              variant="outline"
              size="sm"
              render={<Link to="/docker-hosts/$hostId/containers" params={{ hostId }} />}
            >
              <Icon name="back" data-icon="inline-start" />
              All containers
            </Button>
          </div>
        </div>
      )
    }
    return (
      <div className="p-6">
        <QueryState isLoading={isLoading} error={error} />
      </div>
    )
  }

  const c = data
  const running = c.state === "running"
  const locked = isProtected(c.managedBy)
  const busy = actions.busy

  return (
    // The Logs and Exec tabs take the rest of the window: the page is a full-height column there only.
    <div className={cn("flex flex-col gap-6 p-6", (tab === "logs" || tab === "exec") && "h-full min-h-0")}>
      <StickyTop padding="detail" className="gap-4">
        <div className="rounded-xl border bg-card p-5">
          <div className="flex flex-col gap-4 lg:flex-row lg:items-center lg:justify-between">
            <div className="min-w-0 space-y-1.5">
              <div className="flex flex-wrap items-center gap-3">
                <Button
                  variant="ghost"
                  size="icon-sm"
                  aria-label="Back to containers"
                  render={<Link to="/docker-hosts/$hostId/containers" params={{ hostId }} />}
                >
                  <Icon name="back" />
                </Button>
                <h1 className="truncate font-mono text-page-title">{c.name}</h1>
                <ToneBadge tone={containerStateTone(c.state)}>{c.state}</ToneBadge>
                {c.health && <HealthText health={c.health} />}
                <ManagedByBadge owner={c.managedBy} />
              </div>
              <div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted-foreground">
                <span>{host?.name ?? "Docker host"}</span>
                <span aria-hidden>·</span>
                <span
                  className="max-w-md truncate font-mono text-subtle-foreground"
                  title={c.image}
                >
                  {c.image}
                </span>
                {c.createdAt && (
                  <>
                    <span aria-hidden>·</span>
                    <span>Created {formatAgo(c.createdAt)}</span>
                  </>
                )}
                {running && c.startedAt && (
                  <>
                    <span aria-hidden>·</span>
                    <span>Started {formatAgo(c.startedAt)}</span>
                  </>
                )}
              </div>
              {locked && (
                <p className="text-xs text-muted-foreground">
                  TimeOps itself: not changed from here.
                </p>
              )}
            </div>

            <div className="flex shrink-0 flex-wrap items-center gap-2">
              <Button
                variant="outline"
                size="sm"
                onClick={() => setLive(!live)}
                aria-pressed={live}
                title={
                  live
                    ? `Reading the container every ${DOCKER_HOST_POLL_MS / 1000} seconds. Click to pause.`
                    : `Paused. Click to read the container every ${DOCKER_HOST_POLL_MS / 1000} seconds.`
                }
                className={cn(live && "border-success/30 bg-success/10 text-success")}
              >
                <Icon name={live ? "pause" : "play"} data-icon="inline-start" />
                {live ? "Live" : "Paused"}
              </Button>
              <IconButton
                icon="refresh"
                label="Refresh now"
                variant="outline"
                spin={isFetching}
                onClick={() => void refetch()}
              />
              {running ? (
                <>
                  <Button
                    variant="outline"
                    disabled={locked || busy}
                    onClick={() => actions.request(c, "restart")}
                  >
                    <Icon name="restart" data-icon="inline-start" />
                    Restart
                  </Button>
                  <Button
                    variant="outline"
                    disabled={locked || busy}
                    onClick={() => actions.request(c, "stop")}
                  >
                    <Icon name="stop" data-icon="inline-start" />
                    Stop
                  </Button>
                </>
              ) : (
                <Button
                  variant="outline"
                  disabled={locked || busy}
                  onClick={() => actions.request(c, "start")}
                >
                  <Icon name="play" data-icon="inline-start" />
                  Start
                </Button>
              )}
              <Button
                variant="outline"
                disabled={locked || busy}
                className="text-destructive hover:border-destructive/30 hover:bg-destructive/10 hover:text-destructive"
                onClick={() => actions.request(c, "delete")}
              >
                <Icon name="delete" data-icon="inline-start" />
                Delete
              </Button>
            </div>
          </div>
        </div>

        <PageTabs
          value={tab}
          onValueChange={(next) => void navigate({ search: { tab: next } })}
          tabs={[
            { value: "overview", label: "Overview" },
            { value: "logs", label: "Logs" },
            { value: "exec", label: "Exec" },
          ]}
        />
      </StickyTop>

      {tab === "overview" && <Overview hostId={hostId} c={c} />}

      {tab === "logs" && (
        <div className="flex min-h-0 flex-1 flex-col overflow-hidden rounded-xl border bg-card">
          <DockerContainerLogs dockerHostId={hostId} container={c.name} running={running} />
        </div>
      )}

      {tab === "exec" && <ExecPanel hostId={hostId} container={c.name} running={running} />}

      {actions.dialog}
    </div>
  )
}

function HealthText({ health }: { health: NonNullable<DockerContainerDetail["health"]> }) {
  const tone =
    health.status === "healthy" ? "success" : health.status === "unhealthy" ? "danger" : "warning"
  return (
    <ToneBadge tone={tone}>
      {health.status}
      {health.failingStreak > 0 && ` · ${health.failingStreak} failed`}
    </ToneBadge>
  )
}

/** A label and its value in the General card. */
function Field({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="grid grid-cols-[9rem_1fr] gap-3 py-1.5 text-xs">
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="min-w-0 break-all text-foreground">{children}</dd>
    </div>
  )
}

function CopyValue({ value, shown }: { value: string; shown?: string }) {
  const { copied, copy } = useCopy()
  return (
    <span className="inline-flex items-center gap-1">
      <span className="font-mono">{shown ?? value}</span>
      <IconButton
        icon={copied ? "copied" : "copy"}
        label={copied ? "Copied" : `Copy ${value}`}
        size="xs"
        iconClassName={copied ? "text-success" : undefined}
        onClick={() => copy(value)}
      />
    </span>
  )
}

const shortId = (id: string) => id.replace(/^sha256:/, "").slice(0, SHORT_ID)

function EmptyRow({ columns, text }: { columns: number; text: string }) {
  return (
    <TableRow className="hover:bg-transparent">
      <TableCell colSpan={columns} className="py-6 text-center text-xs text-muted-foreground">
        {text}
      </TableCell>
    </TableRow>
  )
}

/** Docker's inspect in cards: general facts and limits, ports, mounts, networks, labels (folded). */
function Overview({ hostId, c }: { hostId: string; c: DockerContainerDetail }) {
  const [labelsOpen, setLabelsOpen] = useState(false)
  const labels = Object.entries(c.labels)
  const restart =
    c.restartPolicy.name === "on-failure" && c.restartPolicy.maximumRetryCount > 0
      ? `on-failure (max ${c.restartPolicy.maximumRetryCount})`
      : c.restartPolicy.name

  return (
    <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-2">
      <Card>
        <CardHeader>
          <CardTitle className="text-sm">General</CardTitle>
        </CardHeader>
        <CardContent>
          <dl className="divide-y">
            <Field label="Container id">
              <CopyValue value={c.id} shown={shortId(c.id)} />
            </Field>
            <Field label="Image">
              <span className="font-mono">{c.image || "—"}</span>
            </Field>
            <Field label="Image id">
              {c.imageId ? <CopyValue value={c.imageId} shown={shortId(c.imageId)} /> : "—"}
            </Field>
            <Field label="State">
              {c.state}
              {c.exitCode != null && ` (exit code ${c.exitCode})`}
            </Field>
            <Field label="Health">
              {c.health ? <HealthText health={c.health} /> : "No health check"}
            </Field>
            <Field label="Restart policy">
              <span className="font-mono">{restart}</span>
              {c.restartCount > 0 && ` · restarted ${c.restartCount}×`}
            </Field>
            <Field label="Created">{c.createdAt ? formatAgo(c.createdAt) : "—"}</Field>
            <Field label="Started">{c.startedAt ? formatAgo(c.startedAt) : "Never"}</Field>
            {!["running", "created"].includes(c.state) && (
              <Field label="Finished">{c.finishedAt ? formatAgo(c.finishedAt) : "—"}</Field>
            )}
            <Field label="Memory limit">
              {c.memoryLimitBytes ? formatBytes(c.memoryLimitBytes) : "No limit"}
            </Field>
            <Field label="CPU limit">
              {c.nanoCpus ? `${+(c.nanoCpus / NANO_CPUS_PER_CPU).toFixed(2)} CPU` : "No limit"}
            </Field>
            {c.project && (
              <Field label="Compose">
                <span className="font-mono">{c.project}</span>
                {c.service && (
                  <span className="text-muted-foreground">
                    {" "}
                    · service <span className="font-mono text-foreground">{c.service}</span>
                  </span>
                )}
              </Field>
            )}
          </dl>
          <p className="mt-3 text-xs text-muted-foreground">
            Environment variables and the command line are not shown: they may hold secrets. Open
            Exec and run <span className="font-mono">env</span> to read them.
          </p>
        </CardContent>
      </Card>

      <div className="flex flex-col gap-6">
        <Card className="gap-0 pb-0">
          <CardHeader className="pb-3">
            <CardTitle className="text-sm">Ports</CardTitle>
          </CardHeader>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead className="px-4">Host</TableHead>
                <TableHead className="px-4">Container</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {c.ports.length === 0 ? (
                <EmptyRow columns={2} text="No ports exposed." />
              ) : (
                c.ports.map((p) => (
                  <TableRow key={`${p.hostIp}:${p.hostPort}:${p.containerPort}/${p.protocol}`}>
                    <TableCell className="px-4 font-mono text-xs">
                      {p.hostPort ? `${p.hostIp || "*"}:${p.hostPort}` : "Not published"}
                    </TableCell>
                    <TableCell className="px-4 font-mono text-xs">
                      {p.containerPort}/{p.protocol}
                    </TableCell>
                  </TableRow>
                ))
              )}
            </TableBody>
          </Table>
        </Card>

        <Card className="gap-0 pb-0">
          <CardHeader className="pb-3">
            <CardTitle className="text-sm">Networks</CardTitle>
            <CardAction>
              <Link
                to="/docker-hosts/$hostId/networks"
                params={{ hostId }}
                className="text-xs text-primary hover:underline"
              >
                All networks
              </Link>
            </CardAction>
          </CardHeader>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead className="px-4">Network</TableHead>
                <TableHead className="px-4">IP address</TableHead>
                <TableHead className="px-4">Aliases</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {c.networks.length === 0 ? (
                <EmptyRow columns={3} text="On no network." />
              ) : (
                c.networks.map((n) => (
                  <TableRow key={n.name}>
                    <TableCell className="px-4 font-mono text-xs">{n.name}</TableCell>
                    <TableCell className="px-4 font-mono text-xs text-subtle-foreground">
                      {n.ipAddress ?? "—"}
                    </TableCell>
                    <TableCell className="px-4 font-mono text-xs text-subtle-foreground">
                      {n.aliases.length ? n.aliases.join(", ") : "—"}
                    </TableCell>
                  </TableRow>
                ))
              )}
            </TableBody>
          </Table>
        </Card>
      </div>

      <Card className="gap-0 pb-0 xl:col-span-2">
        <CardHeader className="pb-3">
          <CardTitle className="text-sm">Mounts</CardTitle>
          <CardAction>
            <Link
              to="/docker-hosts/$hostId/volumes"
              params={{ hostId }}
              className="text-xs text-primary hover:underline"
            >
              Host volumes
            </Link>
          </CardAction>
        </CardHeader>
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead className="px-4">Type</TableHead>
              <TableHead className="px-4">Source</TableHead>
              <TableHead className="px-4">Path in the container</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {c.mounts.length === 0 ? (
              <EmptyRow columns={3} text="No mounts." />
            ) : (
              c.mounts.map((m) => (
                <TableRow key={m.destination}>
                  <TableCell className="px-4 text-xs">{m.type}</TableCell>
                  <TableCell className="px-4 text-xs">
                    {m.name || m.source ? <CopyValue value={(m.name ?? m.source)!} /> : "—"}
                  </TableCell>
                  <TableCell className="px-4 text-xs">
                    <span className="font-mono">{m.destination}</span>
                    {m.readOnly && (
                      <ToneBadge tone="muted" className="ml-2">
                        read-only
                      </ToneBadge>
                    )}
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </Card>

      <Card className="gap-0 pb-0 xl:col-span-2">
        <CardHeader className={cn(labelsOpen && "pb-3")}>
          <CardTitle className="text-sm">Labels ({labels.length})</CardTitle>
          {labels.length > 0 && (
            <CardAction>
              <Button variant="ghost" size="sm" onClick={() => setLabelsOpen(!labelsOpen)}>
                {labelsOpen ? "Hide" : "Show"}
              </Button>
            </CardAction>
          )}
        </CardHeader>
        {labelsOpen ? (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead className="px-4">Key</TableHead>
                <TableHead className="px-4">Value</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {labels.map(([key, value]) => (
                <TableRow key={key}>
                  <TableCell className="px-4 font-mono text-xs">{key}</TableCell>
                  <TableCell className="max-w-xl px-4 font-mono text-xs break-all whitespace-normal text-subtle-foreground">
                    {value}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        ) : (
          <div className="pb-4" />
        )}
      </Card>
    </div>
  )
}

/**
 * A shell in the container: opens on Connect only (switching to the tab opens nothing and records nothing in the audit
 * log), closes on Disconnect or when the page is left.
 */
function ExecPanel({
  hostId,
  container,
  running,
}: {
  hostId: string
  container: string
  running: boolean
}) {
  const [open, setOpen] = useState(false)
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4">
      <div className="flex flex-wrap items-center gap-2.5 rounded-xl border bg-card p-3">
        <span className="font-mono text-xs">{container}</span>
        <span className="text-xs text-muted-foreground">
          bash, else sh · opening a shell is recorded in the audit log
        </span>
        <div className="ml-auto">
          {open ? (
            <Button variant="outline" size="sm" onClick={() => setOpen(false)}>
              <Icon name="close" data-icon="inline-start" />
              Disconnect
            </Button>
          ) : (
            <Button size="sm" disabled={!running} onClick={() => setOpen(true)}>
              <Icon name="shell" data-icon="inline-start" />
              Connect
            </Button>
          )}
        </div>
      </div>
      {open && running ? (
        <DockerContainerShell dockerHostId={hostId} container={container} className="flex-1" />
      ) : (
        <div className="rounded-xl border bg-card p-12 text-center text-xs text-muted-foreground">
          {running
            ? "Connect to open a shell in this container."
            : "The container is not running: start it to open a shell."}
        </div>
      )}
    </div>
  )
}
