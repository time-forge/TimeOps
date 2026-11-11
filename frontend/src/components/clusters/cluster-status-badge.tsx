import type { Cluster, ClusterStatus } from "@/@types/models"
import { ToneBadge, type Tone } from "@/components/shared/status"

const TONES: Record<ClusterStatus, Tone> = {
  ready: "success",
  unreachable: "danger",
  unknown: "muted",
}

export function ClusterStatusBadge({ status }: { status: ClusterStatus }) {
  return <ToneBadge tone={TONES[status]}>{status}</ToneBadge>
}

/** "imported" for kubeconfig clusters, plus a warning when the kubeconfig turns TLS verification off. */
export function ClusterSourceBadges({
  cluster,
}: {
  cluster: Pick<Cluster, "source" | "insecureTls">
}) {
  return (
    <>
      {cluster.source === "kubeconfig" && <ToneBadge tone="info">imported</ToneBadge>}
      {cluster.insecureTls && <ToneBadge tone="warning">TLS not verified</ToneBadge>}
    </>
  )
}
