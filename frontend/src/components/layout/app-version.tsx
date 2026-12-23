import { useGetSystemInfo } from "@/hooks/api/use-system"
import { cn } from "@/lib/utils"
import { releaseUrl, versionLabel } from "@/lib/version"

/** The running TimeOps version, at the bottom of the sidebar; nothing while loading or when the call fails. */
export function AppVersion() {
  const { data } = useGetSystemInfo()
  if (!data) return null
  const { version } = data
  const label = versionLabel(version)
  const href = releaseUrl(version.number)
  const title = version.commit ? `Commit ${version.commit}` : undefined
  const className =
    "truncate px-2 text-xs text-muted-foreground group-data-[collapsible=icon]:hidden"

  return href ? (
    <a
      href={href}
      target="_blank"
      rel="noreferrer"
      title={title}
      className={cn(className, "hover:text-foreground hover:underline")}
    >
      {label}
    </a>
  ) : (
    <span title={title} className={className}>
      {label}
    </span>
  )
}
