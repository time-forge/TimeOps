import { zodResolver } from "@hookform/resolvers/zod"
import { createFileRoute, redirect, useNavigate } from "@tanstack/react-router"
import { isAxiosError } from "axios"
import { ArrowRight, Mail, ShieldCheck } from "lucide-react"
import { useForm } from "react-hook-form"
import { z } from "zod"

import type { ApiErrorResponse } from "@/@types/common"
import { AuthError, AuthLayout } from "@/components/auth/auth-layout"
import { PasswordInput } from "@/components/auth/password-input"
import { Button } from "@/components/ui/button"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import { Label } from "@/components/ui/label"
import { setupStatusQuery, useCompleteSetup } from "@/hooks/api/use-auth"
import { getErrorMessage } from "@/lib/api-response"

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

function SetupPage() {
  const navigate = useNavigate()
  const setup = useCompleteSetup()
  const form = useForm<SetupForm>({
    resolver: zodResolver(setupSchema),
    defaultValues: { email: "", password: "", confirmPassword: "" },
  })
  const { errors } = form.formState
  const fieldError =
    errors.email?.message ?? errors.password?.message ?? errors.confirmPassword?.message

  const onSubmit = form.handleSubmit(({ email, password }) =>
    setup.mutate(
      { email: email.trim(), password },
      {
        onSuccess: () => void navigate({ to: "/", replace: true }),
        onError: (error) => {
          if (
            isAxiosError<ApiErrorResponse>(error) &&
            error.response?.data?.error?.code === SETUP_COMPLETED
          )
            void navigate({ to: "/login", replace: true })
        },
      }
    )
  )

  return (
    <AuthLayout
      icon={ShieldCheck}
      title="Create the admin account"
      description="This account becomes the first system admin."
    >
      <AuthError message={setup.error ? getErrorMessage(setup.error) : (fieldError ?? null)} />

      <form onSubmit={onSubmit} className="space-y-4 text-xs" noValidate>
        <div className="space-y-1.5">
          <Label htmlFor="email">Email</Label>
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
        </div>

        <div className="space-y-1.5">
          <Label htmlFor="password">Password</Label>
          <PasswordInput
            id="password"
            autoComplete="new-password"
            aria-invalid={Boolean(errors.password)}
            {...form.register("password")}
          />
          <p className="text-[11px] text-muted-foreground">
            At least {PASSWORD_MIN_LENGTH} characters with upper and lower case, a digit and a
            symbol.
          </p>
        </div>

        <div className="space-y-1.5">
          <Label htmlFor="confirmPassword">Confirm password</Label>
          <PasswordInput
            id="confirmPassword"
            autoComplete="new-password"
            aria-invalid={Boolean(errors.confirmPassword)}
            {...form.register("confirmPassword")}
          />
        </div>

        <Button
          type="submit"
          disabled={setup.isPending}
          className="w-full shadow-lg shadow-primary/25"
        >
          {setup.isPending ? (
            "Creating…"
          ) : (
            <>
              Create account
              <ArrowRight />
            </>
          )}
        </Button>
      </form>
    </AuthLayout>
  )
}
