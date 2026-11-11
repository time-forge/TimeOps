import { zodResolver } from "@hookform/resolvers/zod"
import { createFileRoute, redirect, useNavigate } from "@tanstack/react-router"
import { KeyRound, Mail } from "lucide-react"
import { useState } from "react"
import { Controller, useForm } from "react-hook-form"
import { z } from "zod"

import { AuthError, AuthLayout } from "@/components/auth/auth-layout"
import { applyApiErrors } from "@/lib/form-errors"
import { PasswordInput } from "@/components/auth/password-input"
import { SubmitButton } from "@/components/auth/submit-button"
import { Checkbox } from "@/components/ui/checkbox"
import {
  Field,
  FieldDescription,
  FieldError,
  FieldGroup,
  FieldLabel,
  FieldSet,
} from "@/components/ui/field"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import { meQuery, setupStatusQuery, useLogin } from "@/hooks/api/use-auth"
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

const loginSchema = z.object({
  email: z.string().trim().min(1, "Enter your email."),
  password: z.string().min(1, "Enter your password."),
  rememberMe: z.boolean(),
})

type LoginForm = z.infer<typeof loginSchema>

const FIELDS = ["email", "password"] as const

function LoginPage() {
  const { redirect: redirectTo } = Route.useSearch()
  const navigate = useNavigate()
  const login = useLogin({ meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<LoginForm>({
    resolver: zodResolver(loginSchema),
    defaultValues: { email: "", password: "", rememberMe: true },
  })
  const { errors } = form.formState

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    login.mutate(values, {
      onSuccess: () => void navigate({ href: safeRedirect(redirectTo), replace: true }),
      onError: (error) => setApiError(applyApiErrors(error, FIELDS, form.setError)),
    })
  })

  return (
    <AuthLayout
      icon={KeyRound}
      title="Sign in to TimeOps"
      description="Manage servers, Kubernetes clusters and access."
    >
      <AuthError message={apiError} />

      <form onSubmit={onSubmit} noValidate>
        <FieldSet disabled={login.isPending}>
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
                autoComplete="current-password"
                placeholder="••••••••••••"
                aria-invalid={Boolean(errors.password)}
                {...form.register("password")}
              />
              <FieldError errors={[errors.password]} />
              <FieldDescription className="text-xs">
                Forgot your password? Ask a system admin.
              </FieldDescription>
            </Field>

            <Controller
              control={form.control}
              name="rememberMe"
              render={({ field }) => (
                <Field orientation="horizontal">
                  <Checkbox
                    id="rememberMe"
                    checked={field.value}
                    onCheckedChange={field.onChange}
                  />
                  <FieldLabel htmlFor="rememberMe" className="font-normal text-muted-foreground">
                    Keep me signed in
                  </FieldLabel>
                </Field>
              )}
            />

            <SubmitButton pending={login.isPending} label="Sign in" pendingLabel="Signing in…" />
          </FieldGroup>
        </FieldSet>
      </form>
    </AuthLayout>
  )
}
