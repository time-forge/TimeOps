import { useState } from "react"

import { DetailField, DetailLines, DetailList } from "@/components/docker/resource/detail-field"
import { QueryState } from "@/components/shared/query-state"
import { Button } from "@/components/ui/button"
import { useGetDockerVolumes } from "@/hooks/api/use-docker"
import { getErrorMessage } from "@/lib/api-response"
import { formatAgo, formatBytes } from "@/lib/format"

type Props = { workspaceId: string; dockerHostId: string; name: string }

/**
 * A named volume, read from the host when the panel opens. From the host's whole list, not the project's: a compose
 * file may use a volume it did not create (`external`), and another application may mount it too.
 */
export function DockerVolumeDetails({ workspaceId, dockerHostId, name }: Props) {
  const { data, isLoading, error } = useGetDockerVolumes(
    workspaceId,
    dockerHostId,
    undefined,
    false
  )
  const volume = data?.volumes.find((v) => v.name === name)
  if (error || !data) return <QueryState isLoading={isLoading} error={error} />
  if (!volume)
    return (
      <p className="text-xs text-muted-foreground">This volume is no longer on the Docker host.</p>
    )
  return (
    <DetailList>
      <DetailField label="Compose volume">{volume.volume}</DetailField>
      <DetailField label="Driver">{volume.driver}</DetailField>
      <DetailField label="Created">
        {volume.createdAt ? formatAgo(volume.createdAt) : undefined}
      </DetailField>
      <DetailField label="Path on the host">
        {volume.mountpoint && <span className="font-mono break-all">{volume.mountpoint}</span>}
      </DetailField>
      <DetailField label="Size">
        <VolumeSize workspaceId={workspaceId} dockerHostId={dockerHostId} name={name} />
      </DetailField>
      <DetailLines
        label="Mounted by"
        lines={volume.mounts.map((m) => ({
          key: `${m.container}:${m.destination}`,
          content: `${m.container} → ${m.destination}${m.readOnly ? " (read-only)" : ""}`,
        }))}
      />
    </DetailList>
  )
}

/** Measured only when asked: Docker walks every file, slow on large volumes. */
function VolumeSize(props: Props) {
  const [asked, setAsked] = useState(false)
  if (asked) return <MeasuredSize {...props} />
  return (
    <Button variant="outline" size="sm" onClick={() => setAsked(true)}>
      Measure size
    </Button>
  )
}

function MeasuredSize({ workspaceId, dockerHostId, name }: Props) {
  const { data, error } = useGetDockerVolumes(workspaceId, dockerHostId, undefined, true)
  if (error) return <span className="text-destructive">{getErrorMessage(error)}</span>
  if (!data) return <span className="text-muted-foreground">Measuring…</span>
  const size = data.volumes.find((v) => v.name === name)?.sizeBytes
  return <>{size === null || size === undefined ? "—" : formatBytes(size)}</>
}
