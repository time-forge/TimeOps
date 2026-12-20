import { Link } from "@tanstack/react-router"

import type { VariableUsage } from "@/@types/models"

/** The application using a variable, linked to its page (a Kubernetes or a Docker application) when `link` is set. */
export function VariableUsageName({ usage, link }: { usage: VariableUsage; link?: boolean }) {
  if (!link) return <span className="font-semibold">{usage.appName}</span>
  const props = { params: { appId: usage.appId }, className: "hover:underline" }
  return usage.runtime === "docker" ? (
    <Link to="/docker-apps/$appId" {...props}>
      {usage.appName}
    </Link>
  ) : (
    <Link to="/applications/$appId" {...props}>
      {usage.appName}
    </Link>
  )
}
