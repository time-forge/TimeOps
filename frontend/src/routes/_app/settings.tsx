import { createFileRoute, useNavigate } from "@tanstack/react-router"
import { z } from "zod"

import { ApiTokensCard } from "@/components/api-tokens/api-tokens-card"
import { InstanceDomainCard } from "@/components/settings/instance-domain-card"
import { NavigationCard } from "@/components/settings/navigation-card"
import { PageHeader } from "@/components/shared/page-header"
import { useGetMe } from "@/hooks/api/use-auth"
import { useIsWorkspaceAdmin, useWorkspaceId } from "@/hooks/use-workspace-id"
import { SYSTEM_ADMIN_ROLE } from "@/lib/api-token"
import { PageTabs } from "@/components/shared/page-tabs"

const TABS = ["general", "access-tokens", "instance-domain"] as const
type Tab = (typeof TABS)[number]

const TAB_LABELS: Record<Tab, string> = {
  general: "General",
  "access-tokens": "Access tokens",
  "instance-domain": "Instance domain",
}

const searchSchema = z.object({
  tab: z.enum(TABS).optional().catch(undefined),
})

export const Route = createFileRoute("/_app/settings")({
  validateSearch: searchSchema,
  component: SettingsPage,
})

/** Settings (docs/ui.md): one tab per area, the tab in the URL (`?tab=`), full width like an application's page. */
function SettingsPage() {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate({ from: Route.fullPath })
  const search = Route.useSearch()
  const isWorkspaceAdmin = useIsWorkspaceAdmin()
  const isSystemAdmin = useGetMe().data?.roles.includes(SYSTEM_ADMIN_ROLE) ?? false
  // Instance domain is for system admins only; a link to it opens General for everyone else.
  const tabs = TABS.filter((t) => t !== "instance-domain" || isSystemAdmin)
  const tab: Tab = search.tab && tabs.includes(search.tab) ? search.tab : "general"

  return (
    <div className="flex flex-col gap-5 px-6 pt-5 pb-6">
      <PageHeader divider={false} title="Settings" />
      <PageTabs
        value={tab}
        onValueChange={(next) => void navigate({ search: { tab: next }, replace: true })}
        tabs={tabs.map((t) => ({ value: t, label: TAB_LABELS[t] }))}
      />

      {tab === "general" && <NavigationCard workspaceId={workspaceId} canEdit={isWorkspaceAdmin} />}
      {tab === "access-tokens" && <ApiTokensCard />}
      {tab === "instance-domain" && <InstanceDomainCard workspaceId={workspaceId} />}
    </div>
  )
}
