import { zodResolver } from "@hookform/resolvers/zod"
import { createFileRoute, useNavigate } from "@tanstack/react-router"
import { useState } from "react"
import { useForm } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import { PasswordInput } from "@/components/auth/password-input"
import { ErrorBanner } from "@/components/shared/error-banner"
import { PageHeader } from "@/components/shared/page-header"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardFooter } from "@/components/ui/card"
import {
  Field,
  FieldDescription,
  FieldError,
  FieldGroup,
  FieldLabel,
  FieldSet,
} from "@/components/ui/field"
import { Spinner } from "@/components/ui/spinner"
import { useChangePassword } from "@/hooks/api/use-auth"
import { applyApiErrors } from "@/lib/form-errors"
import { PASSWORD_HINT, PASSWORD_MIN_LENGTH } from "@/lib/password"

const schema = z
  .object({
    currentPassword: z.string().min(1, "Enter your current password."),
    newPassword: z
      .string()
      .min(PASSWORD_MIN_LENGTH, `Use at least ${PASSWORD_MIN_LENGTH} characters.`),
    confirmPassword: z.string(),
  })
  .refine((v) => v.newPassword !== v.currentPassword, {
    path: ["newPassword"],
    message: "Choose a password different from the current one.",
  })
  .refine((v) => v.newPassword === v.confirmPassword, {
    path: ["confirmPassword"],
    message: "The passwords do not match.",
  })
type PasswordForm = z.infer<typeof schema>
const API_FIELDS = ["currentPassword", "newPassword"] as const

export const Route = createFileRoute("/_app/account/password")({ component: ChangePasswordPage })

/** The signed-in user changes their own password (docs/api/auth.md). Opened from the account menu. */
function ChangePasswordPage() {
  const navigate = useNavigate()
  const change = useChangePassword({ meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<PasswordForm>({
    resolver: zodResolver(schema),
    defaultValues: { currentPassword: "", newPassword: "", confirmPassword: "" },
  })
  const { errors } = form.formState
  const pending = change.isPending

  const onSubmit = form.handleSubmit(({ currentPassword, newPassword }) => {
    setApiError(null)
    change.mutate(
      { currentPassword, newPassword },
      {
        onSuccess: () => {
          toast.success("Password changed")
          void navigate({ to: "/" })
        },
        onError: (error) =>
          setApiError(
            applyApiErrors(error, API_FIELDS, form.setError, {
              codeFields: { AUTH_WRONG_PASSWORD: "currentPassword" },
            })
          ),
      }
    )
  })

  return (
    <div className="mx-auto w-full max-w-3xl space-y-5 p-6">
      <PageHeader
        divider={false}
        title="Change password"
        description="Your other sessions are signed out within 5 minutes and your open terminals close. Access tokens keep working."
      />
      <Card>
        <form onSubmit={(event) => void onSubmit(event)} noValidate>
          {/* The fields stay narrow; the footer spans the card (hint left, button right). */}
          <FieldSet disabled={pending} className="gap-(--card-spacing)">
            <CardContent>
              <FieldGroup className="max-w-md gap-5">
                {apiError && <ErrorBanner code={null} message={apiError} />}
                <Field data-invalid={Boolean(errors.currentPassword)}>
                  <FieldLabel htmlFor="current-password">Current password</FieldLabel>
                  <PasswordInput
                    id="current-password"
                    autoComplete="current-password"
                    aria-invalid={Boolean(errors.currentPassword)}
                    {...form.register("currentPassword")}
                  />
                  <FieldError errors={[errors.currentPassword]} />
                </Field>
                <Field data-invalid={Boolean(errors.newPassword)}>
                  <FieldLabel htmlFor="new-password">New password</FieldLabel>
                  <PasswordInput
                    id="new-password"
                    autoComplete="new-password"
                    aria-invalid={Boolean(errors.newPassword)}
                    {...form.register("newPassword")}
                  />
                  <FieldError errors={[errors.newPassword]} />
                  <FieldDescription className="text-xs">{PASSWORD_HINT}</FieldDescription>
                </Field>
                <Field data-invalid={Boolean(errors.confirmPassword)}>
                  <FieldLabel htmlFor="confirm-password">Confirm new password</FieldLabel>
                  <PasswordInput
                    id="confirm-password"
                    autoComplete="new-password"
                    aria-invalid={Boolean(errors.confirmPassword)}
                    {...form.register("confirmPassword")}
                  />
                  <FieldError errors={[errors.confirmPassword]} />
                </Field>
              </FieldGroup>
            </CardContent>
            <CardFooter className="justify-between gap-4">
              <p className="text-xs text-muted-foreground">
                Access tokens keep working after the change.
              </p>
              <Button type="submit" disabled={pending}>
                {pending && <Spinner data-icon="inline-start" />}
                Change password
              </Button>
            </CardFooter>
          </FieldSet>
        </form>
      </Card>
    </div>
  )
}
