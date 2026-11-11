import { zodResolver } from "@hookform/resolvers/zod"
import { createFileRoute, redirect, useNavigate } from "@tanstack/react-router"
import { isAxiosError } from "axios"
import { Mail, ShieldCheck } from "lucide-react"
import { useState } from "react"
import { useForm } from "react-hook-form"
import { z } from "zod"

import type { ApiErrorResponse } from "@/@types/common"
import { AuthError, AuthLayout } from "@/components/auth/auth-layout"
import { applyApiErrors } from "@/lib/form-errors"
import { PasswordInput } from "@/components/auth/password-input"
import { SubmitButton } from "@/components/auth/submit-button"
import {
  Field,
  FieldDescription,
  FieldError,
  FieldGroup,
  FieldLabel,
  FieldSet,
} from "@/components/ui/field"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import { setupStatusQuery, useCompleteSetup } from "@/hooks/api/use-auth"

/** docs/api/auth.md: someone else finished setup first. */
const SETUP_COMPLETED = "AUTH_SETUP_COMPLETED"
const PASSWORD_MIN_LENGTH = 8

export const Route = createFileRoute("/setup")({
  beforeLoad: async ({ context: { queryClient } }) => {
    const setup = await queryClient.ensureQueryData(setupStatusQuery)
    if (!setup.needsSetup) throw redirect({ to: "/login" })
  },
  component: SetupPage,
})

const setupSchema = z
  .object({
    email: z.email("Enter a valid email."),
    password: z
      .string()
      .min(PASSWORD_MIN_LENGTH, `Use at least ${PASSWORD_MIN_LENGTH} characters.`),
    confirmPassword: z.string(),
  })
  .refine((v) => v.password === v.confirmPassword, {
    path: ["confirmPassword"],
    message: "Passwords do not match.",
  })

type SetupForm = z.infer<typeof setupSchema>

const FIELDS = ["email", "password"] as const

function SetupPage() {
  const navigate = useNavigate()
  const setup = useCompleteSetup({ meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<SetupForm>({
    resolver: zodResolver(setupSchema),
    defaultValues: { email: "", password: "", confirmPassword: "" },
  })
  const { errors } = form.formState

  const onSubmit = form.handleSubmit(({ email, password }) => {
    setApiError(null)
    setup.mutate(
      { email: email.trim(), password },
      {
        onSuccess: () => void navigate({ to: "/", replace: true }),
        onError: (error) => {
          if (
            isAxiosError<ApiErrorResponse>(error) &&
            error.response?.data?.error?.code === SETUP_COMPLETED
          ) {
            void navigate({ to: "/login", replace: true })
            return
          }
          setApiError(applyApiErrors(error, FIELDS, form.setError))
        },
      }
    )
  })

  return (
    <AuthLayout
      icon={ShieldCheck}
      title="Create the admin account"
      description="This account becomes the first system admin."
    >
      <AuthError message={apiError} />

      <form onSubmit={onSubmit} noValidate>
        <FieldSet disabled={setup.isPending}>
          <FieldGroup className="gap-4">
            <Field data-invalid={Boolean(errors.email)}>
              <FieldLabel htmlFor="email">Email</FieldLabel>
              <InputGroup>
                <InputGroupAddon>
                  <Mail />
                </InputGroupAddon>
                <InputGroupInput
                  id="email"
                  type="email"
                  autoComplete="username"
                  autoFocus
                  placeholder="name@company.com"
                  aria-invalid={Boolean(errors.email)}
                  {...form.register("email")}
                />
              </InputGroup>
              <FieldError errors={[errors.email]} />
            </Field>

            <Field data-invalid={Boolean(errors.password)}>
              <FieldLabel htmlFor="password">Password</FieldLabel>
              <PasswordInput
                id="password"
                autoComplete="new-password"
                aria-invalid={Boolean(errors.password)}
                {...form.register("password")}
              />
              <FieldError errors={[errors.password]} />
              <FieldDescription className="text-xs">
                At least {PASSWORD_MIN_LENGTH} characters with upper and lower case, a digit and a
                symbol.
              </FieldDescription>
            </Field>

            <Field data-invalid={Boolean(errors.confirmPassword)}>
              <FieldLabel htmlFor="confirmPassword">Confirm password</FieldLabel>
              <PasswordInput
                id="confirmPassword"
                autoComplete="new-password"
                aria-invalid={Boolean(errors.confirmPassword)}
                {...form.register("confirmPassword")}
              />
              <FieldError errors={[errors.confirmPassword]} />
            </Field>

            <SubmitButton
              pending={setup.isPending}
              label="Create account"
              pendingLabel="Creating…"
            />
          </FieldGroup>
        </FieldSet>
      </form>
    </AuthLayout>
  )
}
