import { Outlet, createFileRoute, redirect } from "@tanstack/react-router"

import { AppShell } from "@/components/layout/app-shell"
import { meQuery, setupStatusQuery } from "@/hooks/api/use-auth"
import { isUnauthorized } from "@/lib/api"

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
  },
  component: AppLayout,
})

function AppLayout() {
  return (
    <AppShell>
      <Outlet />
    </AppShell>
  )
}
