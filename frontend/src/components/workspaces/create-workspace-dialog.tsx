import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { useForm, useWatch } from "react-hook-form"
import { z } from "zod"

import type { Workspace } from "@/@types/models"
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
import { Textarea } from "@/components/ui/textarea"
import { useCreateWorkspace } from "@/hooks/api/use-workspace"
import { applyApiErrors } from "@/lib/form-errors"
import {
  optionalWorkspaceSlugField,
  WORKSPACE_SLUG_CODES,
  workspaceDescriptionField,
  workspaceNameField,
} from "@/lib/workspace-form"

const schema = z.object({
  name: workspaceNameField,
  slug: optionalWorkspaceSlugField,
  description: workspaceDescriptionField,
})
type WorkspaceForm = z.infer<typeof schema>
const FIELDS = ["name", "slug", "description"] as const
const codeFields = WORKSPACE_SLUG_CODES

/** A new, empty workspace (system admins), mounted while open; `onCreated` goes to it. */
export function CreateWorkspaceDialog({
  onClose,
  onCreated,
}: {
  onClose: () => void
  onCreated: (workspace: Workspace) => void
}) {
  const create = useCreateWorkspace({ meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<WorkspaceForm>({
    resolver: zodResolver(schema),
    defaultValues: { name: "", slug: "", description: "" },
  })
  const { errors } = form.formState
  const slug = useWatch({ control: form.control, name: "slug" })
  const pending = create.isPending || create.isSuccess

  const onSubmit = form.handleSubmit(({ name, slug, description }) => {
    setApiError(null)
    create.mutate(
      { name, slug: slug || null, description: description || null },
      {
        onSuccess: (workspace) => onCreated(workspace),
        onError: (error) =>
          setApiError(applyApiErrors(error, FIELDS, form.setError, { codeFields })),
      }
    )
  })

  return (
    <Dialog open onOpenChange={(next) => !next && !pending && onClose()}>
      <DialogContent className="sm:max-w-md">
        <DialogHeader>
          <DialogTitle>New workspace</DialogTitle>
          <DialogDescription>
            A workspace starts empty: servers, clusters, Docker hosts, credentials, secrets and
            environments are not shared between workspaces.
          </DialogDescription>
        </DialogHeader>
        {apiError && <ErrorBanner code={null} message={apiError} />}
        <form onSubmit={(event) => void onSubmit(event)} noValidate>
          <FieldSet disabled={pending}>
            <Field data-invalid={Boolean(errors.name)}>
              <FieldLabel htmlFor="workspace-name">Name</FieldLabel>
              <Input
                id="workspace-name"
                autoFocus
                autoComplete="off"
                placeholder="Team A"
                aria-invalid={Boolean(errors.name)}
                {...form.register("name")}
              />
              <FieldError errors={[errors.name]} />
            </Field>
            <Field data-invalid={Boolean(errors.slug)}>
              <FieldLabel htmlFor="workspace-slug">Slug</FieldLabel>
              <Input
                id="workspace-slug"
                autoComplete="off"
                placeholder="team-a"
                aria-invalid={Boolean(errors.slug)}
                {...form.register("slug")}
              />
              <FieldError errors={[errors.slug]} />
              <FieldDescription className="text-xs">
                Its address: /w/
                <span className="font-mono">{slug.trim() || "…"}</span>. Leave it empty to make one
                from the name.
              </FieldDescription>
            </Field>
            <Field data-invalid={Boolean(errors.description)}>
              <FieldLabel htmlFor="workspace-description">Description</FieldLabel>
              <Textarea
                id="workspace-description"
                rows={3}
                aria-invalid={Boolean(errors.description)}
                {...form.register("description")}
              />
              <FieldError errors={[errors.description]} />
            </Field>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" disabled={pending} onClick={onClose}>
              Cancel
            </Button>
            <Button type="submit" disabled={pending}>
              {pending && <Spinner data-icon="inline-start" />}
              Create workspace
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
