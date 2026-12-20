import { zodResolver } from "@hookform/resolvers/zod"
import { useEffect, useState } from "react"
import { Controller, useForm, useWatch } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import { SECRET_DESCRIPTION_MAX } from "@/components/secrets/create-secret-dialog"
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
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Spinner } from "@/components/ui/spinner"
import { VariableValueInput } from "@/components/variables/variable-value-input"
import { useGetVariableGroupList } from "@/hooks/api/use-variable-group"
import { useCreateVariable } from "@/hooks/api/use-variable"
import { applyApiErrors } from "@/lib/form-errors"
import { SECRET_NAME_MAX, normalizeSecretName } from "@/lib/secret-name"
import { variableReference, variableValueProblem } from "@/lib/variable-name"

const NAME_MESSAGE = "Use letters, digits, '_', '-', '.' or spaces, starting with a letter."

const schema = z.object({
  name: z
    .string()
    .max(SECRET_NAME_MAX * 2)
    .refine((v) => normalizeSecretName(v) !== null, NAME_MESSAGE),
  // Not trimmed: stored byte for byte.
  value: z.string().superRefine((v, ctx) => {
    const problem = variableValueProblem(v)
    if (problem) ctx.addIssue({ code: "custom", message: problem })
  }),
  description: z.string().max(SECRET_DESCRIPTION_MAX),
  groupId: z.string().min(1, "Choose a group."),
})
type CreateVariableForm = z.infer<typeof schema>
const FIELDS = ["name", "value", "description", "groupId"] as const

/**
 * A new workspace variable in a group (preselected: the page's group filter, else the default group); the name preview
 * shows the UPPER_SNAKE_CASE form the Api saves. Names are unique per group.
 */
export function CreateVariableDialog({
  open,
  onOpenChange,
  workspaceId,
  groupId,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
  groupId?: string
}) {
  const { data: groups } = useGetVariableGroupList(workspaceId)
  const groupItems = (groups ?? []).map((g) => ({ value: g.id, label: g.name }))
  const create = useCreateVariable(workspaceId, { meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<CreateVariableForm>({
    resolver: zodResolver(schema),
    defaultValues: { name: "", value: "", description: "", groupId: groupId ?? workspaceId ?? "" },
  })

  // The default group's id is the workspace id.
  useEffect(() => {
    if (open) form.setValue("groupId", groupId ?? workspaceId ?? "")
  }, [open, groupId, workspaceId, form])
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
        groupId: values.groupId,
      },
      {
        onSuccess: (variable) => {
          toast.success(`Variable ${variable.name} created`)
          setOpen(false)
        },
        onError: (error) =>
          setApiError(
            applyApiErrors(error, FIELDS, form.setError, {
              codeFields: { VARIABLE_NAME_TAKEN: "name" },
            })
          ),
      }
    )
  })

  return (
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>New variable</DialogTitle>
          <DialogDescription>
            Configuration that is not secret: everyone in the workspace sees the value. Applications
            reference it as{" "}
            <code className="font-mono">{variableReference(normalized ?? "NAME")}</code>.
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
              <Field data-invalid={Boolean(errors.groupId)}>
                <FieldLabel>Group</FieldLabel>
                <Controller
                  control={form.control}
                  name="groupId"
                  render={({ field }) => (
                    <Select
                      items={groupItems}
                      value={field.value}
                      onValueChange={(v) => v && field.onChange(v)}
                    >
                      <SelectTrigger className="w-full font-mono" aria-label="Group">
                        <SelectValue />
                      </SelectTrigger>
                      <SelectContent>
                        {groupItems.map((g) => (
                          <SelectItem key={g.value} value={g.value} className="font-mono">
                            {g.label}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  )}
                />
                <FieldError errors={[errors.groupId]} />
              </Field>
              <Field data-invalid={Boolean(errors.name)}>
                <FieldLabel htmlFor="variable-name">Name</FieldLabel>
                <Input
                  id="variable-name"
                  placeholder="api-url"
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
                <FieldLabel htmlFor="variable-value">Value</FieldLabel>
                <VariableValueInput
                  id="variable-value"
                  aria-invalid={Boolean(errors.value)}
                  {...form.register("value")}
                />
                <FieldError errors={[errors.value]} />
              </Field>
              <Field data-invalid={Boolean(errors.description)}>
                <FieldLabel htmlFor="variable-description">Description (optional)</FieldLabel>
                <Input
                  id="variable-description"
                  maxLength={SECRET_DESCRIPTION_MAX}
                  placeholder="Public address of the shop API"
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
              Create variable
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
