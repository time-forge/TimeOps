import type { DockerContainer, DockerContainerStats } from "@/@types/models"
import { HealthText } from "@/components/apps/detail/health-icon"
import { ContainerStateText } from "@/components/docker/docker-app-status"
import { DetailField, DetailLines, DetailList } from "@/components/docker/resource/detail-field"
import { useGetDockerContainer } from "@/hooks/api/use-docker"
import { getErrorMessage } from "@/lib/api-response"
import { formatPorts } from "@/lib/docker-app"
import { containerHealth, cpuText, memoryText } from "@/lib/docker-app-graph"
import { formatAgo, formatBytes } from "@/lib/format"

const RUNNING = "running"
const ON_FAILURE = "on-failure"
const SHORT_ID = 19
const NANO_CPUS_PER_CPU = 1_000_000_000
const NO_LIMIT = "No limit"

/**
 * A container: the stored snapshot at once, then what only the host knows (addresses, restart policy, limits, labels),
 * read when the panel opens. Never its environment or command (the Api does not read them).
 */
export function DockerContainerDetails({
  workspaceId,
  dockerHostId,
  container: c,
  stats,
}: {
  workspaceId: string
  dockerHostId: string
  container: DockerContainer
  stats: DockerContainerStats | undefined
}) {
  const { data: live, error } = useGetDockerContainer(workspaceId, dockerHostId, c.name, false)
  const running = c.state === RUNNING
  const policy = live?.restartPolicy
  const networks =
    live?.networks.map((n) => ({ name: n.name, address: n.ipAddress })) ??
    (c.networks ?? []).map((name) => ({ name, address: null }))
  return (
    <div className="space-y-4">
      {error && (
        <p className="text-xs text-warning">
          Addresses, limits and labels could not be read: {getErrorMessage(error)}
        </p>
      )}
      <DetailList>
        <DetailField label="Health">
          <HealthText health={containerHealth(c)} />
        </DetailField>
        <DetailField label="State">
          <ContainerStateText state={c.state} health={c.health} />
        </DetailField>
        <DetailField label="Status">{c.status || undefined}</DetailField>
        <DetailField label="Image">
          <span className="font-mono break-all">{c.image}</span>
        </DetailField>
        <DetailField label="Image id">
          {c.imageId && <span className="font-mono">{c.imageId.slice(0, SHORT_ID)}…</span>}
        </DetailField>
        <DetailField label="Started">
          {c.startedAt ? formatAgo(c.startedAt) : undefined}
        </DetailField>
        {!running && (
          <DetailField label="Finished">
            {c.finishedAt ? formatAgo(c.finishedAt) : undefined}
          </DetailField>
        )}
        {!running && <DetailField label="Exit code">{c.exitCode}</DetailField>}
        <DetailField label="Restarts">{c.restartCount}</DetailField>
        <DetailField label="Restart policy">
          {policy &&
            (policy.name === ON_FAILURE && policy.maximumRetryCount > 0
              ? `${ON_FAILURE} (max ${policy.maximumRetryCount})`
              : policy.name)}
        </DetailField>
        <DetailField label="CPU">{stats && cpuText(stats.cpuPercent)}</DetailField>
        <DetailField label="CPU limit">
          {live &&
            (live.nanoCpus ? `${+(live.nanoCpus / NANO_CPUS_PER_CPU).toFixed(2)} CPU` : NO_LIMIT)}
        </DetailField>
        <DetailField label="Memory">
          {stats && memoryText(stats.memoryUsedBytes, stats.memoryLimitBytes)}
        </DetailField>
        <DetailField label="Memory limit">
          {live && (live.memoryLimitBytes ? formatBytes(live.memoryLimitBytes) : NO_LIMIT)}
        </DetailField>
        <DetailLines
          label="Ports"
          lines={formatPorts(c.ports).map((p) => ({ key: p, content: p }))}
        />
        <DetailLines
          label="Networks"
          lines={networks.map((n) => ({
            key: n.name,
            content: n.address ? `${n.name} ${n.address}` : n.name,
          }))}
        />
        <DetailLines
          label="Mounts"
          lines={(c.mounts ?? []).map((m) => ({
            key: m.destination,
            content: `${m.name ?? m.source ?? m.type} → ${m.destination}${m.readOnly ? " (read-only)" : ""}`,
          }))}
        />
        <DetailLines
          label="Labels"
          lines={Object.entries(live?.labels ?? {})
            .sort(([a], [b]) => a.localeCompare(b))
            .map(([key, value]) => ({ key, content: `${key}=${value}` }))}
        />
      </DetailList>
    </div>
  )
}
