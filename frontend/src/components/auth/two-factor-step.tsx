import { useState } from "react"
import { useForm } from "react-hook-form"

import { AuthError } from "@/components/auth/auth-layout"
import { SecondFactorField } from "@/components/auth/second-factor-field"
import { SubmitButton } from "@/components/auth/submit-button"
import { Button } from "@/components/ui/button"
import { FieldGroup, FieldSet } from "@/components/ui/field"
import { useLogin } from "@/hooks/api/use-auth"
import { applyApiErrors } from "@/lib/form-errors"
import { secondFactorProblem, secondFactorRequest, type SecondFactorMode } from "@/lib/two-factor"
import type { LoginRequest } from "@/services/api/auth-service"

/**
 * Second step of signing in: the same request again with a code (docs/api/auth.md). The credentials stay in the memory of
 * the sign-in page, never in storage.
 */
export function TwoFactorStep({
  credentials,
  onSignedIn,
  onBack,
}: {
  credentials: LoginRequest
  onSignedIn: () => void
  onBack: () => void
}) {
  const login = useLogin({ meta: { skipErrorToast: true } })
  const [mode, setMode] = useState<SecondFactorMode>("app")
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm({ defaultValues: { code: "" } })

  const changeMode = (next: SecondFactorMode) => {
    setMode(next)
    setApiError(null)
    form.reset()
  }

  const onSubmit = form.handleSubmit(({ code }) => {
    setApiError(null)
    const problem = secondFactorProblem(mode, code)
    if (problem) {
      form.setError("code", { message: problem })
      return
    }
    login.mutate(
      { ...credentials, ...secondFactorRequest(mode, code) },
      {
        onSuccess: onSignedIn,
        onError: (error) =>
          setApiError(
            applyApiErrors(error, ["code"], form.setError, {
              codeFields: { AUTH_TWO_FACTOR_INVALID: "code" },
              fieldMap: { recoveryCode: "code" },
            })
          ),
      }
    )
  })

  return (
    <>
      <AuthError message={apiError} />
      <form onSubmit={(event) => void onSubmit(event)} noValidate>
        <FieldSet disabled={login.isPending}>
          <FieldGroup className="gap-4">
            <SecondFactorField
              id="second-factor"
              mode={mode}
              onModeChange={changeMode}
              error={form.formState.errors.code}
              autoFocus
              {...form.register("code")}
            />
            <SubmitButton pending={login.isPending} label="Verify" pendingLabel="Verifying…" />
            <Button type="button" variant="ghost" className="w-full" onClick={onBack}>
              Back to sign in
            </Button>
          </FieldGroup>
        </FieldSet>
      </form>
    </>
  )
}
