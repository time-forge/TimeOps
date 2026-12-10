import { Link } from "@tanstack/react-router"

import type { DockerManagedBy } from "@/@types/models"
import { ToneBadge } from "@/components/shared/status"

/** Who owns a container, image, volume or network of a host: a link to the Docker app, or a badge for the others. */
export function ManagedByBadge({ owner }: { owner: DockerManagedBy }) {
  switch (owner.kind) {
    case "app":
      return owner.appId ? (
        <Link
          to="/docker-apps/$appId"
          params={{ appId: owner.appId }}
          className="text-xs font-medium text-primary hover:underline"
        >
          {owner.appName}
        </Link>
      ) : (
        <ToneBadge tone="info">{owner.appName}</ToneBadge>
      )
    case "proxy":
      return <ToneBadge tone="warning">Proxy</ToneBadge>
    case "instance":
      return <ToneBadge tone="danger">TimeOps</ToneBadge>
    case "docker":
      return <ToneBadge tone="muted">Docker</ToneBadge>
    case "project":
      return (
        <span
          className="text-xs text-subtle-foreground"
          title="A compose project TimeOps does not manage"
        >
          {owner.project}
        </span>
      )
    default:
      return <span className="text-xs text-muted-foreground">—</span>
  }
}
