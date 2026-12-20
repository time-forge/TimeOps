import { useState } from "react"
import { useForm } from "react-hook-form"

import { PasswordInput } from "@/components/auth/password-input"
import { SecondFactorField } from "@/components/auth/second-factor-field"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Button } from "@/components/ui/button"
import { Field, FieldError, FieldGroup, FieldLabel, FieldSet } from "@/components/ui/field"
import { Spinner } from "@/components/ui/spinner"
import { applyApiErrors } from "@/lib/form-errors"
import { secondFactorProblem, secondFactorRequest, type SecondFactorMode } from "@/lib/two-factor"
import type { ConfirmTwoFactorRequest } from "@/services/api/two-factor-service"

/**
 * "It is really you": the password and, while two-factor is on, a code. `onConfirm` rejects with the Api's error, which is
 * shown here.
 */
export function TwoFactorConfirmForm({
  needsCode,
  submitLabel,
  cancelLabel = "Cancel",
  destructive = false,
  onConfirm,
  onCancel,
}: {
  needsCode: boolean
  submitLabel: string
  cancelLabel?: string
  destructive?: boolean
  onConfirm: (request: ConfirmTwoFactorRequest) => Promise<unknown>
  onCancel: () => void
}) {
  const [mode, setMode] = useState<SecondFactorMode>("app")
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm({ defaultValues: { currentPassword: "", code: "" } })
  const { errors, isSubmitting } = form.formState

  const changeMode = (next: SecondFactorMode) => {
    setMode(next)
    form.resetField("code")
  }

  const onSubmit = form.handleSubmit(async ({ currentPassword, code }) => {
    setApiError(null)
    const problem = needsCode ? secondFactorProblem(mode, code) : null
    if (problem) {
      form.setError("code", { message: problem })
      return
    }
    try {
      await onConfirm({ currentPassword, ...(needsCode && secondFactorRequest(mode, code)) })
    } catch (error) {
      setApiError(
        applyApiErrors(error, ["currentPassword", "code"], form.setError, {
          codeFields: { AUTH_WRONG_PASSWORD: "currentPassword", AUTH_WRONG_CODE: "code" },
          fieldMap: { recoveryCode: "code" },
        })
      )
    }
  })

  return (
    <form onSubmit={(event) => void onSubmit(event)} noValidate>
      <FieldSet disabled={isSubmitting}>
        <FieldGroup className="max-w-md gap-5">
          {apiError && <ErrorBanner code={null} message={apiError} />}
          <Field data-invalid={Boolean(errors.currentPassword)}>
            <FieldLabel htmlFor="current-password">Your password</FieldLabel>
            <PasswordInput
              id="current-password"
              autoComplete="current-password"
              autoFocus
              aria-invalid={Boolean(errors.currentPassword)}
              {...form.register("currentPassword", { required: "Enter your password." })}
            />
            <FieldError errors={[errors.currentPassword]} />
          </Field>
          {needsCode && (
            <SecondFactorField
              id="second-factor"
              mode={mode}
              onModeChange={changeMode}
              error={errors.code}
              {...form.register("code")}
            />
          )}
          <div className="flex justify-end gap-2">
            <Button type="button" variant="outline" onClick={onCancel}>
              {cancelLabel}
            </Button>
            <Button type="submit" variant={destructive ? "destructive" : "default"}>
              {isSubmitting && <Spinner data-icon="inline-start" />}
              {submitLabel}
            </Button>
          </div>
        </FieldGroup>
      </FieldSet>
    </form>
  )
}
