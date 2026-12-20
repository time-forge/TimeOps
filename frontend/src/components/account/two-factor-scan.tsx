import { zodResolver } from "@hookform/resolvers/zod"
import { QRCodeSVG } from "qrcode.react"
import { useState } from "react"
import { useForm } from "react-hook-form"
import { z } from "zod"

import { ErrorBanner } from "@/components/shared/error-banner"
import { IconButton } from "@/components/shared/icon-button"
import { Button } from "@/components/ui/button"
import { Field, FieldError, FieldGroup, FieldLabel, FieldSet } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Spinner } from "@/components/ui/spinner"
import { useEnableTwoFactor } from "@/hooks/api/use-two-factor"
import { useCopy } from "@/hooks/use-copy"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { appCodeSchema } from "@/lib/two-factor"
import type { TwoFactorSetup } from "@/services/api/two-factor-service"

const schema = z.object({ code: appCodeSchema })

const inGroups = (key: string) => key.match(/.{1,4}/g)?.join(" ") ?? key

/** Scan the QR code (drawn here, the key goes to no other service), then prove it with a first code. */
export function TwoFactorScan({
  setup,
  onEnabled,
  onExpired,
  onCancel,
}: {
  setup: TwoFactorSetup
  onEnabled: (recoveryCodes: string[]) => void
  /** The key is no longer valid: a new one needs the password again. */
  onExpired: (message: string) => void
  onCancel: () => void
}) {
  const enable = useEnableTwoFactor({ meta: { skipErrorToast: true } })
  const { copied, copy } = useCopy()
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm({ resolver: zodResolver(schema), defaultValues: { code: "" } })
  const { errors } = form.formState

  const onSubmit = form.handleSubmit(({ code }) => {
    setApiError(null)
    enable.mutate(
      { code },
      {
        onSuccess: ({ recoveryCodes }) => onEnabled(recoveryCodes),
        onError: (error) => {
          const code = getErrorCode(error)
          if (code === "AUTH_TWO_FACTOR_SETUP_EXPIRED") onExpired(getErrorMessage(error))
          else if (code === "AUTH_WRONG_CODE")
            form.setError("code", {
              message:
                "This code is not right. Type the one shown now, and check that the time on your phone is set automatically.",
            })
          else setApiError(getErrorMessage(error))
        },
      }
    )
  })

  return (
    <form onSubmit={(event) => void onSubmit(event)} noValidate>
      <FieldSet disabled={enable.isPending}>
        <FieldGroup className="max-w-md gap-5">
          {apiError && <ErrorBanner code={null} message={apiError} />}
          <div className="space-y-3">
            <p className="text-sm">
              <span className="font-semibold">1.</span> Scan this with your authenticator app.
            </p>
            {/* Black on white in both themes: many scanners cannot read an inverted code. */}
            <div className="flex justify-center">
              <QRCodeSVG
                value={setup.uri}
                size={208}
                marginSize={4}
                title="QR code for your authenticator app"
                className="rounded-lg border"
              />
            </div>
            <div className="space-y-1 text-xs text-muted-foreground">
              <p>Cannot scan it? Type this key in the app instead:</p>
              <div className="flex items-center gap-1">
                <code className="font-mono break-all text-foreground select-all">
                  {inGroups(setup.key)}
                </code>
                <IconButton
                  icon={copied ? "copied" : "copy"}
                  label={copied ? "Copied" : "Copy key"}
                  size="xs"
                  onClick={() => copy(setup.key)}
                />
              </div>
            </div>
          </div>
          <Field data-invalid={Boolean(errors.code)}>
            <FieldLabel htmlFor="first-code">
              <span>
                <span className="font-semibold">2.</span> Type the 6 digits the app shows
              </span>
            </FieldLabel>
            <Input
              id="first-code"
              className="font-mono"
              placeholder="123 456"
              inputMode="numeric"
              autoComplete="one-time-code"
              autoFocus
              aria-invalid={Boolean(errors.code)}
              {...form.register("code")}
            />
            <FieldError errors={[errors.code]} />
          </Field>
          <div className="flex justify-end gap-2">
            <Button type="button" variant="outline" onClick={onCancel}>
              Cancel
            </Button>
            <Button type="submit">
              {enable.isPending && <Spinner data-icon="inline-start" />}
              Turn on
            </Button>
          </div>
        </FieldGroup>
      </FieldSet>
    </form>
  )
}
