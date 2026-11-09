import { zodResolver } from "@hookform/resolvers/zod"
import { createFileRoute, redirect, useNavigate } from "@tanstack/react-router"
import { ArrowRight, KeyRound, Mail } from "lucide-react"
import { Controller, useForm } from "react-hook-form"
import { z } from "zod"

import { AuthError, AuthLayout } from "@/components/auth/auth-layout"
import { PasswordInput } from "@/components/auth/password-input"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import { Label } from "@/components/ui/label"
import { meQuery, setupStatusQuery, useLogin } from "@/hooks/api/use-auth"
import { getErrorMessage } from "@/lib/api-response"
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

function LoginPage() {
  const { redirect: redirectTo } = Route.useSearch()
  const navigate = useNavigate()
  const login = useLogin()
  const form = useForm<LoginForm>({
    resolver: zodResolver(loginSchema),
    defaultValues: { email: "", password: "", rememberMe: true },
  })
  const fieldError = form.formState.errors.email?.message ?? form.formState.errors.password?.message

  const onSubmit = form.handleSubmit((values) =>
    login.mutate(values, {
      onSuccess: () => void navigate({ href: safeRedirect(redirectTo), replace: true }),
    })
  )

  return (
    <AuthLayout
      icon={KeyRound}
      title="Sign in to TimeOps"
      description="Manage servers, Kubernetes clusters and access."
    >
      <AuthError message={login.error ? getErrorMessage(login.error) : (fieldError ?? null)} />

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
              aria-invalid={Boolean(form.formState.errors.email)}
              {...form.register("email")}
            />
          </InputGroup>
        </div>

        <div className="space-y-1.5">
          <Label htmlFor="password">Password</Label>
          <PasswordInput
            id="password"
            autoComplete="current-password"
            placeholder="••••••••••••"
            aria-invalid={Boolean(form.formState.errors.password)}
            {...form.register("password")}
          />
          <p className="text-[11px] text-muted-foreground">
            Forgot your password? Ask a system admin.
          </p>
        </div>

        <div className="flex items-center pt-1">
          <Controller
            control={form.control}
            name="rememberMe"
            render={({ field }) => (
              <Label className="cursor-pointer font-normal text-muted-foreground">
                <Checkbox checked={field.value} onCheckedChange={field.onChange} />
                Keep me signed in
              </Label>
            )}
          />
        </div>

        <Button
          type="submit"
          disabled={login.isPending}
          className="w-full shadow-lg shadow-primary/25"
        >
          {login.isPending ? (
            "Signing in…"
          ) : (
            <>
              Sign in
              <ArrowRight />
            </>
          )}
        </Button>
      </form>
    </AuthLayout>
  )
}
