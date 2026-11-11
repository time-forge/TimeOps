import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { useForm, useWatch } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import { SecretValueInput } from "@/components/secrets/secret-value-input"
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
import { useCreateSecret } from "@/hooks/api/use-secret"
import { applyApiErrors } from "@/lib/form-errors"
import { SECRET_NAME_MAX, normalizeSecretName, secretReference } from "@/lib/secret-name"

export const SECRET_DESCRIPTION_MAX = 500
const NAME_MESSAGE = "Use letters, digits, '_', '-', '.' or spaces, starting with a letter."

const schema = z.object({
  name: z
    .string()
    .max(SECRET_NAME_MAX * 2)
    .refine((v) => normalizeSecretName(v) !== null, NAME_MESSAGE),
  // Not trimmed: passwords may start or end with spaces, keys need their final newline.
  value: z.string().min(1, "Enter a value."),
  description: z.string().max(SECRET_DESCRIPTION_MAX),
})
type CreateSecretForm = z.infer<typeof schema>
const FIELDS = ["name", "value", "description"] as const

/** A new workspace secret; the name preview shows the UPPER_SNAKE_CASE form the Api saves. */
export function CreateSecretDialog({
  open,
  onOpenChange,
  workspaceId,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
}) {
  const create = useCreateSecret(workspaceId, { meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<CreateSecretForm>({
    resolver: zodResolver(schema),
    defaultValues: { name: "", value: "", description: "" },
  })
  const { errors } = form.formState
  const name = useWatch({ control: form.control, name: "name" })
  const normalized = normalizeSecretName(name)

  const setOpen = (next: boolean) => {
    if (!next) {
      form.reset()
      setApiError(null)
    }
    onOpenChange(next)
  }

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    create.mutate(
      {
        name: values.name,
        value: values.value,
        description: values.description.trim() || null,
      },
      {
        onSuccess: (secret) => {
          toast.success(`Secret ${secret.name} created`)
          setOpen(false)
        },
        onError: (error) =>
          setApiError(
            applyApiErrors(error, FIELDS, form.setError, {
              codeFields: { SECRET_NAME_TAKEN: "name" },
            })
          ),
      }
    )
  })

  return (
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>New secret</DialogTitle>
          <DialogDescription>
            Stored encrypted; never shown again. Applications reference it as{" "}
            <code className="font-mono">{secretReference(normalized ?? "NAME")}</code>.
          </DialogDescription>
        </DialogHeader>
        {apiError && (
          <div
            role="alert"
            className="rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
          >
            {apiError}
          </div>
        )}
        <form onSubmit={onSubmit} noValidate>
          <FieldSet disabled={create.isPending}>
            <FieldGroup className="gap-4">
              <Field data-invalid={Boolean(errors.name)}>
                <FieldLabel htmlFor="secret-name">Name</FieldLabel>
                <Input
                  id="secret-name"
                  placeholder="db-password"
                  autoComplete="off"
                  spellCheck={false}
                  aria-invalid={Boolean(errors.name)}
                  {...form.register("name")}
                />
                {name.trim() && (
                  <FieldDescription className="text-xs">
                    {normalized ? (
                      <>
                        Will be saved as{" "}
                        <code className="font-mono text-foreground">{normalized}</code>
                      </>
                    ) : (
                      NAME_MESSAGE
                    )}
                  </FieldDescription>
                )}
                <FieldError errors={[errors.name]} />
              </Field>
              <Field data-invalid={Boolean(errors.value)}>
                <FieldLabel htmlFor="secret-value">Value</FieldLabel>
                <SecretValueInput
                  id="secret-value"
                  aria-invalid={Boolean(errors.value)}
                  {...form.register("value")}
                />
                <FieldError errors={[errors.value]} />
              </Field>
              <Field data-invalid={Boolean(errors.description)}>
                <FieldLabel htmlFor="secret-description">Description (optional)</FieldLabel>
                <Input
                  id="secret-description"
                  maxLength={SECRET_DESCRIPTION_MAX}
                  placeholder="Postgres password of the shop database"
                  {...form.register("description")}
                />
                <FieldError errors={[errors.description]} />
              </Field>
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" onClick={() => setOpen(false)}>
              Cancel
            </Button>
            <Button type="submit" disabled={create.isPending}>
              {create.isPending && <Spinner data-icon="inline-start" />}
              Create secret
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
