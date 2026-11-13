import { useState } from "react"
import { Link, createFileRoute } from "@tanstack/react-router"
import { CircleAlert, CircleCheck, TriangleAlert } from "lucide-react"

import type { MonitoringCluster, MonitoringIssue, MonitoringServer } from "@/@types/models"
import { EnvironmentBadge } from "@/components/environments/environment-badge"
import { Sparkline } from "@/components/servers/sparkline"
import { UsageTrack } from "@/components/servers/usage-bar"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { MONITORING_REFRESH_MS, useGetMonitoringOverview } from "@/hooks/api/use-monitoring"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo, formatBytes } from "@/lib/format"
import { HEALTH_LABEL, HEALTH_ORDER, HEALTH_TONE, formatCores } from "@/lib/monitoring"
import { cn } from "@/lib/utils"

export const Route = createFileRoute("/_app/monitoring/")({
  component: MonitoringPage,
})

/**
 * Servers, clusters and applications now, and what needs attention (docs/api/monitoring.md). Step 1 of the monitoring
 * plan: read live every 30 seconds, no history beyond the servers' recent samples.
 */
function MonitoringPage() {
  const workspaceId = useWorkspaceId()
  const [live, setLive] = useState(true)
  const { data, isLoading, error, refetch, isFetching } = useGetMonitoringOverview(
    workspaceId,
    live
  )
  const applications = [...(data?.applications ?? [])].sort(
    (a, b) => HEALTH_ORDER[a.health] - HEALTH_ORDER[b.health] || a.name.localeCompare(b.name)
  )

  return (
    <div className="space-y-5 p-5">
      <PageHeader
        title="Monitoring"
        description={`Servers, clusters and applications right now. Live refreshes every ${MONITORING_REFRESH_MS / 1000} seconds.`}
        meta={data ? `Updated ${formatAgo(data.generatedAt)}` : undefined}
        actions={
          <div className="flex items-center gap-2">
            {/* Same control as the cluster pages: live = refetch every 30 s. */}
            <Button
              variant="outline"
              size="sm"
              onClick={() => setLive(!live)}
              aria-pressed={live}
              title={
                live
                  ? `Refreshing every ${MONITORING_REFRESH_MS / 1000} seconds. Click to pause.`
                  : `Paused. Click to refresh every ${MONITORING_REFRESH_MS / 1000} seconds.`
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
          </div>
        }
      />
      <QueryState isLoading={isLoading} error={error} />

      {data && (
        <>
          <IssuesCard issues={data.issues} />

          {/* Each section only when the workspace uses it (some run only servers, others only imported clusters). */}
          {data.servers.length > 0 && (
            <section className="space-y-3">
              <h2 className="text-sm font-semibold">Servers</h2>
              <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
                {data.servers.map((server) => (
                  <ServerCard key={server.id} server={server} />
                ))}
              </div>
            </section>
          )}

          {data.clusters.length > 0 && (
            <section className="space-y-3">
              <h2 className="text-sm font-semibold">Clusters</h2>
              <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
                {data.clusters.map((cluster) => (
                  <ClusterCard key={cluster.id} cluster={cluster} />
                ))}
              </div>
            </section>
          )}

          {data.applications.length > 0 && (
            <section className="space-y-3">
              <h2 className="text-sm font-semibold">Applications</h2>
              <Card className="py-0">
                <Table className="text-xs">
                  <TableHeader>
                    <TableRow className="bg-muted/50 text-[11px] hover:bg-muted/50">
                      <TableHead className="px-4">Application</TableHead>
                      <TableHead className="px-4">Health</TableHead>
                      <TableHead className="px-4">Pods</TableHead>
                      <TableHead className="px-4">Restarts</TableHead>
                      <TableHead className="px-4">CPU</TableHead>
                      <TableHead className="px-4">Memory</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {applications.length === 0 ? (
                      <TableRow className="hover:bg-transparent">
                        <TableCell colSpan={6} className="py-8 text-center text-muted-foreground">
                          No applications.
                        </TableCell>
                      </TableRow>
                    ) : (
                      applications.map((app) => (
                        <TableRow key={app.id}>
                          <TableCell className="px-4 py-2.5">
                            <Link
                              to="/applications/$appId"
                              params={{ appId: app.id }}
                              className="font-semibold hover:underline"
                            >
                              {app.name}
                            </Link>
                            <div className="flex items-center gap-1.5 text-[11px] text-muted-foreground">
                              <span>
                                {app.clusterName ?? "—"} / {app.namespace}
                              </span>
                              {app.environment && (
                                <EnvironmentBadge environment={app.environment} />
                              )}
                            </div>
                          </TableCell>
                          <TableCell className="px-4">
                            <ToneBadge tone={HEALTH_TONE[app.health]}>
                              {HEALTH_LABEL[app.health]}
                            </ToneBadge>
                          </TableCell>
                          <TableCell className="px-4 font-mono">
                            {app.podsTotal > 0 ? `${app.podsReady}/${app.podsTotal}` : "—"}
                          </TableCell>
                          <TableCell className="px-4 font-mono">{app.restarts || "—"}</TableCell>
                          <TableCell className="px-4 font-mono">
                            {app.cpuUsageMillicores != null
                              ? formatCores(app.cpuUsageMillicores)
                              : "—"}
                          </TableCell>
                          <TableCell className="px-4 font-mono">
                            {app.memoryUsageBytes != null ? formatBytes(app.memoryUsageBytes) : "—"}
                          </TableCell>
                        </TableRow>
                      ))
                    )}
                  </TableBody>
                </Table>
              </Card>
            </section>
          )}
        </>
      )}
    </div>
  )
}

function IssuesCard({ issues }: { issues: MonitoringIssue[] }) {
  if (issues.length === 0) {
    return (
      <Card>
        <CardContent className="flex items-center gap-2 text-sm">
          <CircleCheck className="size-4 text-success" />
          Nothing needs attention.
        </CardContent>
      </Card>
    )
  }
  return (
    <Card>
      <CardHeader>
        <CardTitle className="text-sm">Needs attention ({issues.length})</CardTitle>
      </CardHeader>
      <CardContent>
        <ul className="divide-y rounded-lg border">
          {issues.map((issue, i) => (
            <li key={i} className="flex items-start gap-2.5 px-3 py-2 text-xs">
              {issue.severity === "critical" ? (
                <CircleAlert className="mt-0.5 size-4 shrink-0 text-destructive" />
              ) : (
                <TriangleAlert className="mt-0.5 size-4 shrink-0 text-warning" />
              )}
              <div className="min-w-0 flex-1">
                <IssueTitle issue={issue} />
                <p className="text-muted-foreground">{issue.detail}</p>
              </div>
            </li>
          ))}
        </ul>
      </CardContent>
    </Card>
  )
}

/** The issue's title, linked to the page that shows the object. */
function IssueTitle({ issue }: { issue: MonitoringIssue }) {
  const className = "font-medium hover:underline"
  if (issue.appId && issue.kind === "application")
    return (
      <Link to="/applications/$appId" params={{ appId: issue.appId }} className={className}>
        {issue.title}
      </Link>
    )
  if (issue.serverId)
    return (
      <Link to="/servers/$serverId" params={{ serverId: issue.serverId }} className={className}>
        {issue.title}
      </Link>
    )
  if (issue.clusterId && issue.kind === "pod")
    return (
      <Link
        to="/clusters/$clusterId/$resource"
        params={{ clusterId: issue.clusterId, resource: "pods" }}
        search={{ ns: issue.namespace ?? undefined }}
        className={className}
      >
        {issue.title}
      </Link>
    )
  if (issue.clusterId)
    return (
      <Link to="/clusters/$clusterId" params={{ clusterId: issue.clusterId }} className={className}>
        {issue.title}
      </Link>
    )
  return <p className="font-medium">{issue.title}</p>
}

function ServerCard({ server }: { server: MonitoringServer }) {
  return (
    <Card>
      <CardHeader className="pb-0">
        <CardTitle className="flex items-center justify-between gap-2 text-sm">
          <Link
            to="/servers/$serverId"
            params={{ serverId: server.id }}
            className="truncate hover:underline"
          >
            {server.name}
          </Link>
          <ToneBadge
            tone={
              server.status === "ready"
                ? "success"
                : server.status === "unreachable"
                  ? "danger"
                  : "warning"
            }
          >
            {server.status}
          </ToneBadge>
        </CardTitle>
        <p className="truncate font-mono text-[11px] text-muted-foreground">{server.host}</p>
      </CardHeader>
      <CardContent className="space-y-2 text-xs">
        <Usage label="CPU" value={server.cpuPercent} />
        <Usage label="Memory" value={server.memoryPercent} />
        <Usage label="Disk" value={server.diskPercent} />
        {server.history.length > 1 && (
          <Sparkline values={server.history.map((p) => p.cpuPercent)} colorClass="text-info" />
        )}
        <p className="text-[11px] text-muted-foreground">
          {server.sampledAt ? `Sampled ${formatAgo(server.sampledAt)}` : "No sample yet"}
          {server.statusReason ? ` · ${server.statusReason}` : ""}
        </p>
      </CardContent>
    </Card>
  )
}

function Usage({ label, value }: { label: string; value: number | null | undefined }) {
  return (
    <div className="space-y-1">
      <div className="flex justify-between">
        <span className="text-muted-foreground">{label}</span>
        <span className="font-mono">{value != null ? `${value.toFixed(0)}%` : "—"}</span>
      </div>
      {value != null && <UsageTrack value={value} />}
    </div>
  )
}

function ClusterCard({ cluster }: { cluster: MonitoringCluster }) {
  const cpu =
    cluster.cpuUsageMillicores != null && cluster.cpuCapacityMillicores > 0
      ? (cluster.cpuUsageMillicores / cluster.cpuCapacityMillicores) * 100
      : null
  const memory =
    cluster.memoryUsageBytes != null && cluster.memoryCapacityBytes > 0
      ? (cluster.memoryUsageBytes / cluster.memoryCapacityBytes) * 100
      : null
  return (
    <Card>
      <CardHeader className="pb-0">
        <CardTitle className="flex items-center justify-between gap-2 text-sm">
          <Link
            to="/clusters/$clusterId"
            params={{ clusterId: cluster.id }}
            className="truncate hover:underline"
          >
            {cluster.name}
          </Link>
          {cluster.reachable ? (
            <ToneBadge tone={cluster.nodesReady === cluster.nodesTotal ? "success" : "warning"}>
              {cluster.nodesReady}/{cluster.nodesTotal} nodes
            </ToneBadge>
          ) : (
            <ToneBadge tone="danger">unreachable</ToneBadge>
          )}
        </CardTitle>
      </CardHeader>
      <CardContent className="space-y-2 text-xs">
        {cluster.reachable ? (
          <>
            {cluster.metricsAvailable ? (
              <>
                <Usage label={`CPU · ${formatCores(cluster.cpuCapacityMillicores)}`} value={cpu} />
                <Usage
                  label={`Memory · ${formatBytes(cluster.memoryCapacityBytes)}`}
                  value={memory}
                />
              </>
            ) : (
              <p className="text-muted-foreground">No usage: metrics-server does not answer.</p>
            )}
            <p className="text-muted-foreground">
              {cluster.podsTotal}
              {cluster.truncated ? "+" : ""} pods
              {cluster.podsProgressing > 0 && ` · ${cluster.podsProgressing} starting`}
              {cluster.podsFailing > 0 && (
                <span className="text-destructive"> · {cluster.podsFailing} failing</span>
              )}
            </p>
          </>
        ) : (
          <p className="text-destructive">{cluster.error}</p>
        )}
      </CardContent>
    </Card>
  )
}
