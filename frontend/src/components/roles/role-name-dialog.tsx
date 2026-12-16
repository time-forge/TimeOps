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
import { Field, FieldError, FieldLabel, FieldSet } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Spinner } from "@/components/ui/spinner"
import { useCreateRole, useRenameRole } from "@/hooks/api/use-role"
import { applyApiErrors } from "@/lib/form-errors"

const ROLE_NAME_MAX = 64
const schema = z.object({
  name: z.string().trim().min(1, "Enter a name.").max(ROLE_NAME_MAX),
})
type RoleForm = z.infer<typeof schema>
const FIELDS = ["name"] as const
const codeFields = { ROLE_NAME_TAKEN: "name" } as const

/** A new role; `onCreated` opens it, because it can only read until permissions are ticked. */
export function CreateRoleDialog({
  onClose,
  onCreated,
}: {
  onClose: () => void
  onCreated: (role: Role) => void
}) {
  const create = useCreateRole({ meta: { skipErrorToast: true } })
  return (
    <RoleNameDialog
      title="New role"
      description="The same in every workspace. It may only read until you tick its permissions on the next page."
      submitLabel="Create role"
      initialName=""
      onClose={onClose}
      onSave={async (name) => {
        const role = await create.mutateAsync({ name })
        toast.success(`Role ${role.name} created`)
        onCreated(role)
      }}
    />
  )
}

export function RenameRoleDialog({ role, onClose }: { role: Role; onClose: () => void }) {
  const rename = useRenameRole(role.id, { meta: { skipErrorToast: true } })
  return (
    <RoleNameDialog
      title="Rename role"
      description="Its users and permissions stay."
      submitLabel="Save"
      initialName={role.name}
      onClose={onClose}
      onSave={async (name) => {
        const saved = await rename.mutateAsync(name)
        toast.success(`Role renamed to ${saved.name}`)
        onClose()
      }}
    />
  )
}

/** Mounted while open. `onSave` throws the Api's error to show it here. */
function RoleNameDialog({
  title,
  description,
  submitLabel,
  initialName,
  onClose,
  onSave,
}: {
  title: string
  description: string
  submitLabel: string
  initialName: string
  onClose: () => void
  onSave: (name: string) => Promise<void>
}) {
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<RoleForm>({
    resolver: zodResolver(schema),
    defaultValues: { name: initialName },
  })
  const { errors, isSubmitting } = form.formState

  const onSubmit = form.handleSubmit(async ({ name }) => {
    setApiError(null)
    try {
      await onSave(name)
    } catch (error) {
      setApiError(applyApiErrors(error, FIELDS, form.setError, { codeFields }))
    }
  })

  return (
    <Dialog open onOpenChange={(next) => !next && !isSubmitting && onClose()}>
      <DialogContent className="sm:max-w-md">
        <DialogHeader>
          <DialogTitle>{title}</DialogTitle>
          <DialogDescription>{description}</DialogDescription>
        </DialogHeader>
        {apiError && <ErrorBanner code={null} message={apiError} />}
        <form onSubmit={(event) => void onSubmit(event)} noValidate>
          <FieldSet disabled={isSubmitting}>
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
            </Field>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" disabled={isSubmitting} onClick={onClose}>
              Cancel
            </Button>
            <Button type="submit" disabled={isSubmitting}>
              {isSubmitting && <Spinner data-icon="inline-start" />}
              {submitLabel}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
