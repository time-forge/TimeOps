import { createFileRoute, redirect } from "@tanstack/react-router"
import { z } from "zod"

import { meQuery, setupStatusQuery } from "@/hooks/api/use-auth"
import { safeRedirect } from "@/lib/redirect"

export const Route = createFileRoute("/login")({
  validateSearch: z.object({ redirect: z.string().optional() }),
  beforeLoad: async ({ context: { queryClient }, search }) => {
    const setup = await queryClient.ensureQueryData(setupStatusQuery)
    if (setup.needsSetup) throw redirect({ to: "/setup" })
    // Already signed in: go where the user was heading.
    const me = await queryClient.ensureQueryData(meQuery).catch(() => null)
    if (me) throw redirect({ href: safeRedirect(search.redirect) })
  },
  component: LoginPage,
})

function LoginPage() {
  return null
}
