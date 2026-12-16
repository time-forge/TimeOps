import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { useForm } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import type { Role } from "@/@types/models"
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
import { Field, FieldDescription, FieldError, FieldLabel, FieldSet } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Spinner } from "@/components/ui/spinner"
import { useCreateRole } from "@/hooks/api/use-role"
import { applyApiErrors } from "@/lib/form-errors"

const ROLE_NAME_MAX = 64
/** The same rule as the Api (TimeOps.Domains Role). */
const ROLE_NAME = /^[A-Za-z]+(?:[ -][A-Za-z]+)*$/
const schema = z.object({
  name: z
    .string()
    .trim()
    .min(1, "Enter a name.")
    .max(ROLE_NAME_MAX)
    .regex(ROLE_NAME, "Use letters A to Z, with single spaces or hyphens between words."),
})
type RoleForm = z.infer<typeof schema>
const FIELDS = ["name"] as const
const codeFields = { ROLE_NAME_TAKEN: "name" } as const

/** A new role, mounted while open; `onCreated` opens it, because it can only read until permissions are ticked. */
export function CreateRoleDialog({
  onClose,
  onCreated,
}: {
  onClose: () => void
  onCreated: (role: Role) => void
}) {
  const create = useCreateRole({ meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<RoleForm>({ resolver: zodResolver(schema), defaultValues: { name: "" } })
  const { errors } = form.formState
  const pending = create.isPending

  const onSubmit = form.handleSubmit(({ name }) => {
    setApiError(null)
    create.mutate(
      { name },
      {
        onSuccess: (role) => {
          toast.success(`Role ${role.name} created`)
          onCreated(role)
        },
        onError: (error) =>
          setApiError(applyApiErrors(error, FIELDS, form.setError, { codeFields })),
      }
    )
  })

  return (
    <Dialog open onOpenChange={(next) => !next && !pending && onClose()}>
      <DialogContent className="sm:max-w-md">
        <DialogHeader>
          <DialogTitle>New role</DialogTitle>
          <DialogDescription>
            The same in every workspace. It may only read until you tick its permissions on the next
            page.
          </DialogDescription>
        </DialogHeader>
        {apiError && <ErrorBanner code={null} message={apiError} />}
        <form onSubmit={(event) => void onSubmit(event)} noValidate>
          <FieldSet disabled={pending}>
            <Field data-invalid={Boolean(errors.name)}>
              <FieldLabel htmlFor="role-name">Name</FieldLabel>
              <Input
                id="role-name"
                autoFocus
                autoComplete="off"
                placeholder="Developer"
                aria-invalid={Boolean(errors.name)}
                {...form.register("name")}
              />
              <FieldError errors={[errors.name]} />
              <FieldDescription className="text-xs">
                Letters, spaces and hyphens. It cannot be changed later.
              </FieldDescription>
            </Field>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" disabled={pending} onClick={onClose}>
              Cancel
            </Button>
            <Button type="submit" disabled={pending}>
              {pending && <Spinner data-icon="inline-start" />}
              Create role
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
