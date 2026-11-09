import { createFileRoute, redirect } from "@tanstack/react-router"

import { setupStatusQuery } from "@/hooks/api/use-auth"

export const Route = createFileRoute("/setup")({
  beforeLoad: async ({ context: { queryClient } }) => {
    const setup = await queryClient.ensureQueryData(setupStatusQuery)
    if (!setup.needsSetup) throw redirect({ to: "/login" })
  },
  component: SetupPage,
})

function SetupPage() {
  return null
}
