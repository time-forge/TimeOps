import { createFileRoute } from "@tanstack/react-router"
import { useState } from "react"
import { toast } from "sonner"

import { RecoveryCodesView } from "@/components/account/recovery-codes"
import { TwoFactorConfirmForm } from "@/components/account/two-factor-confirm-form"
import { TwoFactorScan } from "@/components/account/two-factor-scan"
import { ErrorBanner } from "@/components/shared/error-banner"
import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { ToneBadge } from "@/components/shared/status"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import {
  useBeginTwoFactorSetup,
  useDisableTwoFactor,
  useGetTwoFactor,
  useReplaceRecoveryCodes,
} from "@/hooks/api/use-two-factor"
import { FEW_RECOVERY_CODES } from "@/lib/two-factor"
import type { TwoFactorSetup, TwoFactorStatus } from "@/services/api/two-factor-service"

export const Route = createFileRoute("/_app/account/two-factor")({ component: TwoFactorPage })

/** What the page shows. Keys and codes live only here: leaving the page drops them. */
type Step =
  | { name: "status" }
  | { name: "confirm"; action: "setup" | "codes" | "disable" }
  | { name: "scan"; setup: TwoFactorSetup }
  | { name: "codes"; codes: string[] }

const CONFIRM = {
  setup: {
    title: "Set up your authenticator app",
    description: "First confirm that it is you.",
    submit: "Continue",
  },
  codes: {
    title: "New recovery codes",
    description: "The new codes replace all the ones you have now.",
    submit: "Create new codes",
  },
  disable: {
    title: "Turn off two-factor authentication",
    description: "Your password alone will be enough to sign in. Your recovery codes are deleted.",
    submit: "Turn off",
  },
} as const

/** The signed-in user's two-factor authentication (docs/api/auth.md). Opened from the account menu. */
function TwoFactorPage() {
  const { data: status, isLoading, error } = useGetTwoFactor()
  const [step, setStep] = useState<Step>({ name: "status" })
  const toStatus = () => setStep({ name: "status" })

  return (
    <div className="mx-auto w-full max-w-3xl space-y-5 p-6">
      <PageHeader
        divider={false}
        title="Two-factor authentication"
        description="After your password, TimeOps asks for a code from an app on your phone. A stolen password alone is then not enough to sign in."
      />
      <QueryState isLoading={isLoading} error={error} rows={3} />
      {status && step.name === "status" && (
        <StatusCard status={status} onAction={(action) => setStep({ name: "confirm", action })} />
      )}
      {status && step.name === "confirm" && (
        <ConfirmCard
          action={step.action}
          needsCode={status.enabled}
          onStep={setStep}
          onCancel={toStatus}
        />
      )}
      {step.name === "scan" && (
        <Card>
          <CardHeader>
            <CardTitle>Connect your app</CardTitle>
            <CardDescription>
              Any authenticator app or password manager that shows 6-digit codes works.
            </CardDescription>
          </CardHeader>
          <CardContent>
            <TwoFactorScan
              setup={step.setup}
              onEnabled={(codes) => {
                toast.success("Two-factor authentication is on")
                setStep({ name: "codes", codes })
              }}
              onExpired={(message) => {
                toast.error(message)
                setStep({ name: "confirm", action: "setup" })
              }}
              onCancel={toStatus}
            />
          </CardContent>
        </Card>
      )}
      {step.name === "codes" && (
        <Card>
          <CardHeader>
            <CardTitle>Your recovery codes</CardTitle>
          </CardHeader>
          <CardContent>
            <RecoveryCodesView codes={step.codes} onDone={toStatus} />
          </CardContent>
        </Card>
      )}
    </div>
  )
}

function StatusCard({
  status,
  onAction,
}: {
  status: TwoFactorStatus
  onAction: (action: keyof typeof CONFIRM) => void
}) {
  if (!status.enabled)
    return (
      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-2">
            Authenticator app <ToneBadge tone="muted">Off</ToneBadge>
          </CardTitle>
          <CardDescription>
            You need an authenticator app on your phone, or a password manager that shows 6-digit
            codes. Your other sessions are signed out and your open terminals close when you turn it
            on.
          </CardDescription>
        </CardHeader>
        <CardContent>
          <Button onClick={() => onAction("setup")}>Set up</Button>
        </CardContent>
      </Card>
    )

  const left = status.recoveryCodesLeft
  return (
    <>
      {left <= FEW_RECOVERY_CODES && (
        <ErrorBanner
          tone="warning"
          message={
            left === 0
              ? "You have no recovery codes left. Create new ones, or you cannot sign in without your phone."
              : `Only ${left} recovery ${left === 1 ? "code is" : "codes are"} left. Create new ones.`
          }
        />
      )}
      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-2">
            Authenticator app <ToneBadge tone="success">On</ToneBadge>
          </CardTitle>
          {status.enabledAt && (
            <CardDescription>Since {new Date(status.enabledAt).toLocaleString()}</CardDescription>
          )}
        </CardHeader>
        <CardContent className="space-y-4">
          <ActionRow
            title="New phone or app"
            text="Scan a new QR code. The old app works until the new one is confirmed."
            button={
              <Button variant="outline" onClick={() => onAction("setup")}>
                Set up again
              </Button>
            }
          />
          <ActionRow
            title="Recovery codes"
            text={`${left} unused. Each signs you in once without the app.`}
            button={
              <Button variant="outline" onClick={() => onAction("codes")}>
                New codes
              </Button>
            }
          />
          {status.required ? (
            <p className="border-t pt-4 text-xs text-muted-foreground">
              Two-factor authentication is required for your account, so you cannot turn it off.
            </p>
          ) : (
            <ActionRow
              title="Turn off"
              text="Sign in with your password alone."
              button={
                <Button variant="destructive" onClick={() => onAction("disable")}>
                  Turn off
                </Button>
              }
            />
          )}
        </CardContent>
      </Card>
    </>
  )
}

function ActionRow({
  title,
  text,
  button,
}: {
  title: string
  text: string
  button: React.ReactNode
}) {
  return (
    <div className="flex items-center justify-between gap-4 border-t pt-4">
      <div className="min-w-0">
        <p className="text-sm font-medium">{title}</p>
        <p className="text-xs text-muted-foreground">{text}</p>
      </div>
      <div className="shrink-0">{button}</div>
    </div>
  )
}

function ConfirmCard({
  action,
  needsCode,
  onStep,
  onCancel,
}: {
  action: keyof typeof CONFIRM
  needsCode: boolean
  onStep: (step: Step) => void
  onCancel: () => void
}) {
  const shown = { meta: { skipErrorToast: true } }
  const beginSetup = useBeginTwoFactorSetup(shown)
  const replaceCodes = useReplaceRecoveryCodes(shown)
  const disable = useDisableTwoFactor(shown)
  const text = CONFIRM[action]

  return (
    <Card>
      <CardHeader>
        <CardTitle>{text.title}</CardTitle>
        <CardDescription>{text.description}</CardDescription>
      </CardHeader>
      <CardContent>
        <TwoFactorConfirmForm
          needsCode={needsCode}
          submitLabel={text.submit}
          destructive={action === "disable"}
          onCancel={onCancel}
          onConfirm={async (request) => {
            if (action === "setup")
              onStep({ name: "scan", setup: await beginSetup.mutateAsync(request) })
            else if (action === "codes")
              onStep({
                name: "codes",
                codes: (await replaceCodes.mutateAsync(request)).recoveryCodes,
              })
            else {
              await disable.mutateAsync(request)
              toast.success("Two-factor authentication is off")
              onStep({ name: "status" })
            }
          }}
        />
      </CardContent>
    </Card>
  )
}
