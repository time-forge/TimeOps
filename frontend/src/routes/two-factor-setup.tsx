import { useState } from "react"
import { createFileRoute, redirect, useNavigate } from "@tanstack/react-router"
import { ShieldCheck } from "lucide-react"
import { z } from "zod"

import { RecoveryCodesView } from "@/components/account/recovery-codes"
import { TwoFactorConfirmForm } from "@/components/account/two-factor-confirm-form"
import { TwoFactorScan } from "@/components/account/two-factor-scan"
import { AuthError, AuthLayout } from "@/components/auth/auth-layout"
import { meQuery, useLogout } from "@/hooks/api/use-auth"
import { useBeginTwoFactorSetup } from "@/hooks/api/use-two-factor"
import { isUnauthorized } from "@/lib/api"
import { safeRedirect } from "@/lib/redirect"
import type { TwoFactorSetup } from "@/services/api/two-factor-service"

export const Route = createFileRoute("/two-factor-setup")({
  validateSearch: z.object({ redirect: z.string().optional() }),
  beforeLoad: async ({ context: { queryClient }, search }) => {
    const me = await queryClient.ensureQueryData(meQuery).catch((error: unknown) => {
      if (isUnauthorized(error)) throw redirect({ to: "/login", search })
      throw error
    })
    if (!me.twoFactorSetupRequired) throw redirect({ href: safeRedirect(search.redirect) })
  },
  component: TwoFactorSetupPage,
})

/** What the page shows. Keys and codes live only here: leaving the page drops them. */
type Step =
  | { name: "confirm"; expired?: string }
  | { name: "scan"; setup: TwoFactorSetup }
  | { name: "codes"; codes: string[] }

/**
 * The only page of a user for whom two-factor authentication is required and not set up (docs/api/auth.md). Outside the app
 * shell: its header and menus would ask the Api for things it refuses until then.
 */
function TwoFactorSetupPage() {
  const { redirect: redirectTo } = Route.useSearch()
  const navigate = useNavigate()
  const logout = useLogout()
  const beginSetup = useBeginTwoFactorSetup({ meta: { skipErrorToast: true } })
  const [step, setStep] = useState<Step>({ name: "confirm" })

  const signOut = () =>
    logout.mutate(undefined, { onSettled: () => void navigate({ to: "/login", replace: true }) })

  return (
    <AuthLayout
      icon={ShieldCheck}
      title="Set up two-factor authentication"
      description="It is required for your account. You need an authenticator app on your phone, or a password manager that shows 6-digit codes."
    >
      {step.name === "confirm" && (
        <>
          <AuthError message={step.expired ?? null} />
          <TwoFactorConfirmForm
            needsCode={false}
            submitLabel="Continue"
            cancelLabel="Sign out"
            onCancel={signOut}
            onConfirm={async (request) =>
              setStep({ name: "scan", setup: await beginSetup.mutateAsync(request) })
            }
          />
        </>
      )}
      {step.name === "scan" && (
        <TwoFactorScan
          setup={step.setup}
          onEnabled={(codes) => setStep({ name: "codes", codes })}
          onExpired={(expired) => setStep({ name: "confirm", expired })}
          onCancel={() => setStep({ name: "confirm" })}
        />
      )}
      {step.name === "codes" && (
        <RecoveryCodesView
          codes={step.codes}
          onDone={() => void navigate({ href: safeRedirect(redirectTo), replace: true })}
        />
      )}
    </AuthLayout>
  )
}
