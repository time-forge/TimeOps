import type { DockerDomain } from "@/@types/models"
import { CertificateStatus } from "@/components/domains/certificate-status"
import { DetailField, DetailList } from "@/components/docker/resource/detail-field"
import { ToneBadge } from "@/components/shared/status"
import { domainUrl } from "@/lib/docker-app-graph"
import { dnsLabel, dnsTone, routeLabel, routeTone } from "@/lib/domain"
import { formatAgo } from "@/lib/format"

/** A domain of the application: where it leads, and the state of its route, DNS and certificate. */
export function DockerDomainDetails({
  domain: d,
  redirectTo,
}: {
  domain: DockerDomain
  /** The hostname it redirects to; null = it serves its service. */
  redirectTo: string | null
}) {
  const url = domainUrl(d)
  return (
    <DetailList>
      <DetailField label="Address">
        <a
          href={url}
          target="_blank"
          rel="noreferrer"
          className="font-mono break-all hover:underline"
        >
          {url}
        </a>
      </DetailField>
      <DetailField label="Target">
        <span className="font-mono">
          {redirectTo ? `redirects to ${redirectTo}` : `${d.service}:${d.port}`}
        </span>
      </DetailField>
      <DetailField label="Route">
        <ToneBadge tone={routeTone[d.routeStatus]}>{routeLabel[d.routeStatus]}</ToneBadge>
        {d.routeError && <p className="mt-1 text-destructive">{d.routeError}</p>}
        {d.routeSyncedAt && !d.routeError && (
          <p className="mt-1 text-muted-foreground">synced {formatAgo(d.routeSyncedAt)}</p>
        )}
      </DetailField>
      <DetailField label="DNS">
        <ToneBadge tone={dnsTone[d.dnsStatus]}>{dnsLabel[d.dnsStatus]}</ToneBadge>
        {d.dnsAddresses.length > 0 && (
          <p className="mt-1 font-mono text-subtle-foreground">{d.dnsAddresses.join(", ")}</p>
        )}
      </DetailField>
      <DetailField label="Certificate">
        <CertificateStatus cert={d} />
        {d.certError && (
          <p className="mt-1 font-mono break-words whitespace-pre-wrap text-destructive">
            {d.certError}
          </p>
        )}
        {d.certHint && <p className="mt-1 text-subtle-foreground">{d.certHint}</p>}
      </DetailField>
      {d.warnings.length > 0 && (
        <DetailField label="Warnings">
          {d.warnings.map((w) => (
            <p key={w} className="text-warning">
              {w}
            </p>
          ))}
        </DetailField>
      )}
    </DetailList>
  )
}
