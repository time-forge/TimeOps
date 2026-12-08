import type { ReactNode } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"

import type {
  Overview,
  OverviewCluster,
  OverviewDockerHost,
  OverviewRun,
  OverviewRunKind,
  RuntimeMode,
} from "@/@types/models"
import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { RunStatusBadge, StatusDot } from "@/components/shared/status"
import { Card, CardAction, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { useGetOverview } from "@/hooks/api/use-overview"
import { useGetNavigationSettings } from "@/hooks/api/use-navigation-settings"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { clusterHealth } from "@/lib/cluster"
import { formatAgo } from "@/lib/format"
import { cn } from "@/lib/utils"

export const Route = createFileRoute("/_app/")({
  component: OverviewPage,
})

// The page follows the workspace's runtime mode: the Api leaves out (null) what the mode hides
// (docs/api/overview.md).
const DESCRIPTION: Record<RuntimeMode, string> = {
  docker: "Servers, Docker hosts and recent activity.",
  kubernetes: "Servers, clusters and recent activity.",
  all: "Servers, Docker hosts, clusters and recent activity.",
}

const RUN_KIND_LABEL: Record<OverviewRunKind, string> = {
  provision: "Server",
  docker_app: "Docker app",
  application: "Kubernetes",
}

// Stat labels while the overview loads, so the tiles do not change places once it answers.
const STAT_LABELS: Record<RuntimeMode, string[]> = {
  docker: ["Servers", "Docker hosts", "Docker apps", "Runs in progress"],
  kubernetes: ["Servers", "Clusters", "Nodes", "Runs in progress"],
  all: ["Servers", "Docker hosts", "Clusters", "Runs in progress"],
}

const ROW = "flex items-center gap-3 rounded-md px-2 py-2"

const plural = (count: number, one: string, many = `${one}s`) =>
  `${count} ${count === 1 ? one : many}`

function OverviewPage() {
  const workspaceId = useWorkspaceId()
  const navigation = useGetNavigationSettings(workspaceId)
  const { data, isLoading, error } = useGetOverview(workspaceId)
  // Until the overview answers, the placeholders follow the saved mode once it is known (never a guess).
  const mode = data?.runtimeMode ?? navigation.data?.runtimeMode
  const both = Boolean(data?.docker && data?.kubernetes)

  return (
    <div className="space-y-5 p-5">
      <PageHeader title="Overview" description={mode ? DESCRIPTION[mode] : "\u00a0"} />

      <QueryState isLoading={false} error={error} />

      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {(data
          ? stats(data)
          : (mode ? STAT_LABELS[mode] : ["…", "… ", "…  ", "…   "]).map((label) => ({
              label,
              hint: "",
            }))
        ).map((s) => (
          <Stat key={s.label} {...s} />
        ))}
      </div>

      <div className="grid gap-4 lg:grid-cols-2">
        {data?.docker && (
          <SectionCard title="Docker hosts" to="/docker-hosts">
            {data.docker.hosts.length === 0 ? (
              <Empty>No Docker hosts yet</Empty>
            ) : (
              data.docker.hosts.map((host) => <DockerHostRow key={host.id} host={host} />)
            )}
          </SectionCard>
        )}

        {data?.kubernetes && (
          <SectionCard title="Clusters" to="/clusters">
            {data.kubernetes.clusters.length === 0 ? (
              <Empty>No clusters yet</Empty>
            ) : (
              data.kubernetes.clusters.map((cluster) => (
                <ClusterRow key={cluster.id} cluster={cluster} />
              ))
            )}
          </SectionCard>
        )}

        <SectionCard title="Recent runs" to="/runs" className={cn(both && "lg:col-span-2")}>
          <QueryState isLoading={isLoading || !workspaceId} error={null} rows={3} />
          {data &&
            (data.runs.recent.length === 0 ? (
              <Empty>No runs yet</Empty>
            ) : (
              data.runs.recent.map((run) => <RunRow key={`${run.kind}-${run.id}`} run={run} />)
            ))}
        </SectionCard>
      </div>
    </div>
  )
}

type StatProps = { label: string; value?: number; hint: string }

function stats(data: Overview): StatProps[] {
  const servers = {
    label: "Servers",
    value: data.servers.total,
    hint: `${data.servers.ready} ready`,
  }
  const runs = {
    label: "Runs in progress",
    value: data.runs.running,
    hint: `${plural(data.runs.total, "run")} in all`,
  }
  const docker = data.docker
  const kubernetes = data.kubernetes
  const failing = docker?.hosts.filter((h) => h.checkError).length ?? 0
  const dockerHosts = docker && {
    label: "Docker hosts",
    value: docker.hostCount,
    hint: failing > 0 ? `${failing} with ${failing === 1 ? "error" : "errors"}` : "all reachable",
  }
  const clusters = kubernetes && {
    label: "Clusters",
    value: kubernetes.clusterCount,
    hint: `${kubernetes.readyClusterCount} ready`,
  }

  if (dockerHosts && clusters) return [servers, dockerHosts, clusters, runs]
  if (dockerHosts && docker)
    return [
      servers,
      dockerHosts,
      {
        label: "Docker apps",
        value: docker.deployedAppCount,
        hint: `of ${docker.appCount} deployed`,
      },
      runs,
    ]
  if (clusters && kubernetes)
    return [
      servers,
      clusters,
      { label: "Nodes", value: kubernetes.nodeCount, hint: "across all clusters" },
      runs,
    ]
  return [servers, runs]
}

function Stat({ label, value, hint }: StatProps) {
  return (
    <Card size="sm">
      <CardContent>
        <p className="text-sm text-muted-foreground">{label}</p>
        <p className="mt-1 font-mono text-3xl font-semibold">{value ?? "–"}</p>
        <p className="mt-1 min-h-4 text-xs text-muted-foreground">{hint}</p>
      </CardContent>
    </Card>
  )
}

function SectionCard({
  title,
  to,
  className,
  children,
}: {
  title: string
  to: "/docker-hosts" | "/clusters" | "/runs"
  className?: string
  children: ReactNode
}) {
  return (
    <Card className={className}>
      <CardHeader>
        <CardTitle>{title}</CardTitle>
        <CardAction className="self-center">
          <Link to={to} className="text-xs text-primary hover:underline">
            View all
          </Link>
        </CardAction>
      </CardHeader>
      <CardContent className="space-y-1">{children}</CardContent>
    </Card>
  )
}

function Empty({ children }: { children: ReactNode }) {
  return <p className="py-8 text-center text-sm text-muted-foreground">{children}</p>
}

function DockerHostRow({ host }: { host: OverviewDockerHost }) {
  // No Docker host page yet: rows are plain; "View all" opens the list.
  return (
    <div className={ROW}>
      {host.checkError ? (
        <Tooltip>
          <TooltipTrigger
            render={<span className="inline-flex" tabIndex={0} aria-label={host.checkError} />}
          >
            <StatusDot status="warning" />
          </TooltipTrigger>
          <TooltipContent>{host.checkError}</TooltipContent>
        </Tooltip>
      ) : (
        <StatusDot status={host.checkedAt ? "healthy" : "unknown"} />
      )}
      <span className="flex-1 truncate text-sm font-medium">{host.name}</span>
      <span className="font-mono text-xs text-muted-foreground">{host.dockerVersion ?? "—"}</span>
      <span className="w-16 text-right text-xs text-muted-foreground">
        {plural(host.appCount, "app")}
      </span>
    </div>
  )
}

function ClusterRow({ cluster }: { cluster: OverviewCluster }) {
  return (
    <Link
      to="/clusters/$clusterId"
      params={{ clusterId: cluster.id }}
      className={cn(ROW, "hover:bg-muted/50")}
    >
      <StatusDot status={clusterHealth(cluster.status)} />
      <span className="flex-1 truncate text-sm font-medium">{cluster.name}</span>
      <span className="font-mono text-xs text-muted-foreground">{cluster.kubeVersion ?? "—"}</span>
      <span className="w-16 text-right text-xs text-muted-foreground">
        {plural(cluster.nodeCount, "node")}
      </span>
    </Link>
  )
}

function RunRow({ run }: { run: OverviewRun }) {
  const body = (
    <>
      <span className="w-20 shrink-0 text-xs text-muted-foreground">
        {RUN_KIND_LABEL[run.kind]}
      </span>
      <span className="shrink-0 font-mono text-xs text-subtle-foreground">{run.action}</span>
      <span className="flex-1 truncate text-sm">{run.target}</span>
      <RunStatusBadge status={run.status} />
      <span className="w-16 text-right text-xs text-muted-foreground">
        {formatAgo(run.queuedAt)}
      </span>
    </>
  )
  const className = cn(ROW, "hover:bg-muted/50")
  const params = { runId: run.id }

  // Each kind has its own run page.
  switch (run.kind) {
    case "provision":
      return (
        <Link to="/runs/$runId" params={params} className={className}>
          {body}
        </Link>
      )
    case "docker_app":
      return (
        <Link to="/docker-app-runs/$runId" params={params} className={className}>
          {body}
        </Link>
      )
    case "application":
      return (
        <Link to="/application-runs/$runId" params={params} className={className}>
          {body}
        </Link>
      )
  }
}
