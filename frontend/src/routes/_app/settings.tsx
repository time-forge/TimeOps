import { createFileRoute } from "@tanstack/react-router"

import { ApiTokensCard } from "@/components/api-tokens/api-tokens-card"
import { InstanceDomainCard } from "@/components/settings/instance-domain-card"
import { NavigationCard } from "@/components/settings/navigation-card"
import { PageHeader } from "@/components/shared/page-header"
import { useGetMe } from "@/hooks/api/use-auth"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { isAdminRole, SYSTEM_ADMIN_ROLE } from "@/lib/api-token"

export const Route = createFileRoute("/_app/settings")({
  component: SettingsPage,
})

function SettingsPage() {
  const workspaceId = useWorkspaceId()
  const roles = useGetMe().data?.roles
  const isSystemAdmin = roles?.includes(SYSTEM_ADMIN_ROLE) ?? false
  return (
    <div className="space-y-5 p-5">
      <PageHeader title="Settings" />
      <NavigationCard workspaceId={workspaceId} canEdit={isAdminRole(roles)} />
      <ApiTokensCard />
      {isSystemAdmin && <InstanceDomainCard workspaceId={workspaceId} />}
    </div>
  )
}
