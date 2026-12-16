import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { useForm } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import { PasswordInput } from "@/components/auth/password-input"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import {
  Field,
  FieldDescription,
  FieldError,
  FieldGroup,
  FieldLabel,
  FieldSet,
} from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Spinner } from "@/components/ui/spinner"
import { UserRoleFields } from "@/components/users/user-role-fields"
import { useGetRoleList } from "@/hooks/api/use-role"
import { useCreateUser } from "@/hooks/api/use-user"
import { useGetWorkspaceList } from "@/hooks/use-workspace-id"
import { applyApiErrors } from "@/lib/form-errors"
import { PASSWORD_HINT, PASSWORD_MIN_LENGTH } from "@/lib/password"
import { NEW_USER_ROLE, toRolesRequest } from "@/lib/user-role"

const schema = z.object({
  email: z.email("Enter a valid email."),
  password: z.string().min(PASSWORD_MIN_LENGTH, `Use at least ${PASSWORD_MIN_LENGTH} characters.`),
})
type UserForm = z.infer<typeof schema>
const FIELDS = ["email", "password"] as const

/** A new user: email, the password the admin types (handed over outside TimeOps), and the role. */
export function CreateUserDialog({
  open,
  onOpenChange,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
}) {
  const create = useCreateUser({ meta: { skipErrorToast: true } })
  const roles = useGetRoleList()
  const workspaces = useGetWorkspaceList()
  const [choice, setChoice] = useState(NEW_USER_ROLE)
  const [roleError, setRoleError] = useState<string | null>(null)
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<UserForm>({
    resolver: zodResolver(schema),
    defaultValues: { email: "", password: "" },
  })
  const { errors } = form.formState
  const pending = create.isPending

  /** Closing discards the draft (the password too) and the last error. */
  const close = () => {
    form.reset()
    setChoice(NEW_USER_ROLE)
    setRoleError(null)
    setApiError(null)
    onOpenChange(false)
  }

  const onSubmit = form.handleSubmit(({ email, password }) => {
    setApiError(null)
    const { request, error } = toRolesRequest(
      choice,
      (workspaces.data ?? []).map((w) => w.id)
    )
    if (!request) {
      setRoleError(error)
      return
    }
    create.mutate(
      { email: email.trim(), password, ...request },
      {
        onSuccess: (user) => {
          toast.success(`User ${user.email} created`)
          close()
        },
        onError: (error) => setApiError(applyApiErrors(error, FIELDS, form.setError)),
      }
    )
  })

  return (
    <Dialog open={open} onOpenChange={(next) => (next ? onOpenChange(true) : !pending && close())}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>New user</DialogTitle>
          <DialogDescription>
            Choose the password and give it to the person yourself: TimeOps sends no email.
          </DialogDescription>
        </DialogHeader>
        {apiError && <ErrorBanner code={null} message={apiError} />}
        <form onSubmit={(event) => void onSubmit(event)} noValidate>
          <FieldSet disabled={pending}>
            <FieldGroup className="gap-5">
              <Field data-invalid={Boolean(errors.email)}>
                <FieldLabel htmlFor="user-email">Email</FieldLabel>
                <Input
                  id="user-email"
                  type="email"
                  autoComplete="off"
                  placeholder="name@company.com"
                  aria-invalid={Boolean(errors.email)}
                  {...form.register("email")}
                />
                <FieldError errors={[errors.email]} />
              </Field>

              <Field data-invalid={Boolean(errors.password)}>
                <FieldLabel htmlFor="user-password">Password</FieldLabel>
                <PasswordInput
                  id="user-password"
                  autoComplete="new-password"
                  aria-invalid={Boolean(errors.password)}
                  {...form.register("password")}
                />
                <FieldError errors={[errors.password]} />
                <FieldDescription className="text-xs">{PASSWORD_HINT}</FieldDescription>
              </Field>

              <UserRoleFields
                value={choice}
                onChange={(next) => {
                  setChoice(next)
                  setRoleError(null)
                }}
                error={roleError}
                roles={roles}
                workspaces={workspaces}
              />
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" disabled={pending} onClick={close}>
              Cancel
            </Button>
            <Button type="submit" disabled={pending || !workspaces.data || !roles.data}>
              {pending && <Spinner data-icon="inline-start" />}
              Create user
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
