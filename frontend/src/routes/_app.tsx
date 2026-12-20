import { Outlet, createFileRoute, redirect } from "@tanstack/react-router"

import { AppShell } from "@/components/layout/app-shell"
import { WorkspaceGate } from "@/components/layout/workspace-gate"
import { meQuery, setupStatusQuery } from "@/hooks/api/use-auth"
import { selectWorkspace, workspaceListQuery } from "@/hooks/use-workspace-id"
import { isUnauthorized } from "@/lib/api"
import { WORKSPACE_SLUG, withWorkspace } from "@/lib/workspace-url"

// Every app page lives under this pathless layout: no page renders without a signed-in user.
export const Route = createFileRoute("/_app")({
  beforeLoad: async ({ context: { queryClient }, location }) => {
    const setup = await queryClient.ensureQueryData(setupStatusQuery)
    if (setup.needsSetup) throw redirect({ to: "/setup" })

    const me = await queryClient.ensureQueryData(meQuery).catch((error: unknown) => {
      if (isUnauthorized(error))
        throw redirect({ to: "/login", search: { redirect: location.href } })
      throw error
    })
    if (me.twoFactorSetupRequired)
      throw redirect({ to: "/two-factor-setup", search: { redirect: location.href } })

    // The address always names the workspace: `/servers` → `/w/default/servers` (or the first one the user has when
    // there is no default). A page load, because the workspace prefix is the router's basepath.
    if (!WORKSPACE_SLUG) {
      const workspaces = await queryClient.ensureQueryData(workspaceListQuery)
      const target = selectWorkspace(workspaces, undefined)
      const href = target && withWorkspace(target.slug, location.href)
      if (href) throw redirect({ href, reloadDocument: true, replace: true })
    }
  },
  component: AppLayout,
})

function AppLayout() {
  return (
    <AppShell>
      <WorkspaceGate>
        <Outlet />
      </WorkspaceGate>
    </AppShell>
  )
}
