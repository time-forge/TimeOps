import { createFileRoute, useNavigate } from "@tanstack/react-router"
import { z } from "zod"

import { ApiTokensCard } from "@/components/api-tokens/api-tokens-card"
import {
  SecurityRulesCard,
  SecurityRulesIgnoredBanner,
} from "@/components/security-rules/security-rules-card"
import { InstanceDomainCard } from "@/components/settings/instance-domain-card"
import { NavigationCard } from "@/components/settings/navigation-card"
import { TwoFactorRequirementCard } from "@/components/settings/two-factor-requirement-card"
import { WorkspaceCard } from "@/components/settings/workspace-card"
import { WorkspaceDeleteCard } from "@/components/settings/workspace-delete-card"
import { PageHeader } from "@/components/shared/page-header"
import { useGetMe } from "@/hooks/api/use-auth"
import { useCurrentWorkspace } from "@/hooks/use-workspace-id"
import { SYSTEM_ADMIN_ROLE } from "@/lib/api-token"
import { PageTabs } from "@/components/shared/page-tabs"

const TABS = ["general", "access-tokens", "instance-domain", "security"] as const
type Tab = (typeof TABS)[number]
/** Installation-wide: a link to one opens General for everyone but system admins. */
const SYSTEM_ADMIN_TABS: readonly Tab[] = ["instance-domain", "security"]

const TAB_LABELS: Record<Tab, string> = {
  general: "General",
  "access-tokens": "Access tokens",
  "instance-domain": "Instance domain",
  security: "Security",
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
  const workspace = useCurrentWorkspace()
  const workspaceId = workspace?.id
  const navigate = useNavigate({ from: Route.fullPath })
  const search = Route.useSearch()
  const isSystemAdmin = useGetMe().data?.roles.includes(SYSTEM_ADMIN_ROLE) ?? false
  const tabs = TABS.filter((t) => isSystemAdmin || !SYSTEM_ADMIN_TABS.includes(t))
  const tab: Tab = search.tab && tabs.includes(search.tab) ? search.tab : "general"

  return (
    <div className="flex flex-col gap-5 px-6 pt-5 pb-6">
      <PageHeader divider={false} title="Settings" />
      <PageTabs
        value={tab}
        onValueChange={(next) => void navigate({ search: { tab: next }, replace: true })}
        tabs={tabs.map((t) => ({ value: t, label: TAB_LABELS[t] }))}
      />

      {tab === "general" && (
        <>
          {/* Keyed by id and slug: the form starts again from the saved values. */}
          {workspace && (
            <WorkspaceCard key={`${workspace.id}:${workspace.slug}`} workspace={workspace} />
          )}
          <NavigationCard workspaceId={workspaceId} />
          {workspace && <WorkspaceDeleteCard workspace={workspace} />}
        </>
      )}
      {tab === "access-tokens" && <ApiTokensCard />}
      {tab === "instance-domain" && <InstanceDomainCard workspaceId={workspaceId} />}
      {tab === "security" && (
        <>
          <TwoFactorRequirementCard />
          <SecurityRulesIgnoredBanner />
          <SecurityRulesCard kind="custom" />
          <SecurityRulesCard kind="rate_limit" />
        </>
      )}
    </div>
  )
}
