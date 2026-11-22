import { Link, useNavigate } from "@tanstack/react-router"

import type { ResourceDetail } from "@/@types/models"
import { ToneBadge } from "@/components/shared/status"
import { formatAge } from "@/lib/cluster-resource"

/** Same rule as the Api (`SecretData.IsValidKey`, also used for ConfigMaps). */
export const DATA_KEY_PATTERN = /^[-._a-zA-Z0-9]{1,253}$/

/** The cluster pages a detail sheet's namespace link can open. */
type DetailListRoute = "/clusters/$clusterId/secrets" | "/clusters/$clusterId/configmaps"

/** Parts shared by the Lens-style detail sheets (Secret, ConfigMap): sections, property rows, events. */
export function DetailSection({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section className="border-b px-4 py-4">
      <h3 className="mb-3 text-base font-semibold">{title}</h3>
      {children}
    </section>
  )
}

export function DetailRow({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="grid grid-cols-[9rem_1fr] gap-3 border-b border-border/50 py-2 text-sm last:border-b-0">
      <span className="text-muted-foreground">{label}</span>
      <div className="min-w-0">{children}</div>
    </div>
  )
}

function Chips({ values }: { values: Record<string, string> }) {
  const entries = Object.entries(values)
  if (entries.length === 0) return <span className="text-muted-foreground">—</span>
  return (
    <div className="flex flex-wrap gap-1.5">
      {entries.map(([key, value]) => (
        <ToneBadge key={key} tone="muted" className="max-w-full text-foreground">
          <span className="truncate" title={`${key}=${value}`}>
            {key}={value}
          </span>
        </ToneBadge>
      ))}
    </div>
  )
}

/** Created, name, namespace (opens the list filtered to it), labels, annotations, `extra` rows, application. */
export function DetailProperties({
  detail,
  clusterId,
  listRoute,
  extra,
}: {
  detail: ResourceDetail
  clusterId: string
  listRoute: DetailListRoute
  extra?: React.ReactNode
}) {
  const navigate = useNavigate()
  const created = detail.meta.createdAt
  return (
    <DetailSection title="Properties">
      <DetailRow label="Created">
        {created ? `${formatAge(created)} ago (${new Date(created).toLocaleString()})` : "—"}
      </DetailRow>
      <DetailRow label="Name">{detail.meta.name}</DetailRow>
      <DetailRow label="Namespace">
        <button
          type="button"
          className="text-primary underline-offset-2 hover:underline"
          onClick={() =>
            void navigate({
              to: listRoute,
              params: { clusterId },
              search: { ns: detail.meta.namespace ?? undefined },
            })
          }
        >
          {detail.meta.namespace}
        </button>
      </DetailRow>
      <DetailRow label="Labels">
        <Chips values={detail.labels} />
      </DetailRow>
      <DetailRow label="Annotations">
        <Chips values={detail.annotations} />
      </DetailRow>
      {extra}
      {detail.meta.appId && (
        <DetailRow label="Application">
          <Link
            to="/applications/$appId"
            params={{ appId: detail.meta.appId }}
            className="text-primary hover:underline"
          >
            {detail.appName ?? detail.meta.appId}
          </Link>
        </DetailRow>
      )}
    </DetailSection>
  )
}

export function DetailEvents({ detail }: { detail: ResourceDetail }) {
  return (
    <DetailSection title="Events">
      {detail.events.length === 0 ? (
        <p className="text-sm text-muted-foreground">No events found</p>
      ) : (
        <ul className="space-y-2">
          {detail.events.map((e) => (
            <li key={e.meta.uid || e.meta.name} className="rounded-lg border p-2 text-xs">
              <div className="flex items-center gap-2">
                <ToneBadge tone={e.type === "Warning" ? "warning" : "muted"}>
                  {e.type ?? "—"}
                </ToneBadge>
                <span className="font-mono font-semibold">{e.reason}</span>
                <span className="ml-auto font-mono text-muted-foreground">
                  {e.count > 1 && `×${e.count} · `}
                  {formatAge(e.lastSeenAt)}
                </span>
              </div>
              <p className="mt-1 text-muted-foreground">{e.message}</p>
            </li>
          ))}
        </ul>
      )}
    </DetailSection>
  )
}
