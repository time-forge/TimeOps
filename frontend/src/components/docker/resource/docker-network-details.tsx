import { DetailField, DetailLines, DetailList } from "@/components/docker/resource/detail-field"
import { QueryState } from "@/components/shared/query-state"
import { useGetDockerNetworks } from "@/hooks/api/use-docker"
import { formatAgo } from "@/lib/format"

/** A network, read from the host when the panel opens, with every container attached (other applications' too). */
export function DockerNetworkDetails({
  workspaceId,
  dockerHostId,
  name,
}: {
  workspaceId: string
  dockerHostId: string
  name: string
}) {
  const { data, isLoading, error } = useGetDockerNetworks(workspaceId, dockerHostId)
  const network = data?.items.find((n) => n.name === name)
  if (error || !data) return <QueryState isLoading={isLoading} error={error} />
  if (!network)
    return (
      <p className="text-xs text-muted-foreground">This network is no longer on the Docker host.</p>
    )
  return (
    <DetailList>
      <DetailField label="Driver">{network.driver}</DetailField>
      <DetailField label="Scope">{network.scope}</DetailField>
      <DetailField label="Internal">
        {network.internal ? "Yes (no access to the outside)" : "No"}
      </DetailField>
      <DetailField label="Created">
        {network.createdAt ? formatAgo(network.createdAt) : undefined}
      </DetailField>
      <DetailLines label="Subnets" lines={network.subnets.map((s) => ({ key: s, content: s }))} />
      <DetailLines
        label="Containers"
        lines={network.containers.map((c) => ({
          key: c.container,
          content: c.ipAddress ? `${c.container} ${c.ipAddress}` : c.container,
        }))}
      />
    </DetailList>
  )
}
