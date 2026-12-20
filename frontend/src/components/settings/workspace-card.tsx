import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { useForm, useWatch } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import type { Workspace } from "@/@types/models"
import { ErrorBanner } from "@/components/shared/error-banner"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Field, FieldDescription, FieldError, FieldLabel, FieldSet } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Spinner } from "@/components/ui/spinner"
import { Textarea } from "@/components/ui/textarea"
import { useUpdateWorkspace } from "@/hooks/api/use-workspace"
import { DEFAULT_WORKSPACE_SLUG } from "@/hooks/use-workspace-id"
import { applyApiErrors } from "@/lib/form-errors"
import {
  WORKSPACE_SLUG_CODES,
  workspaceDescriptionField,
  workspaceNameField,
  workspaceSlugField,
} from "@/lib/workspace-form"
import { loadPage, WORKSPACE_SLUG, workspaceHomeHref } from "@/lib/workspace-url"

const schema = z.object({
  name: workspaceNameField,
  slug: workspaceSlugField,
  description: workspaceDescriptionField,
})
type WorkspaceForm = z.infer<typeof schema>
const FIELDS = ["name", "slug", "description"] as const

/**
 * Settings → General: the workspace's name, slug and description (spec 2026-12-20-workspace-url-design, step 3). The
 * Api refuses people without `workspace.edit`. A new slug changes the address, so a page under `/w/{old}` loads the new
 * one; the default workspace keeps its slug.
 */
export function WorkspaceCard({
  workspace,
  addressSlug = WORKSPACE_SLUG,
  onNavigate = loadPage,
}: {
  workspace: Workspace
  /** The slug in this page's address, if any. */
  addressSlug?: string
  onNavigate?: (href: string) => void
}) {
  const update = useUpdateWorkspace(workspace.id, { meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const isDefault = workspace.slug === DEFAULT_WORKSPACE_SLUG
  const form = useForm<WorkspaceForm>({
    resolver: zodResolver(schema),
    defaultValues: {
      name: workspace.name,
      slug: workspace.slug,
      description: workspace.description ?? "",
    },
  })
  const { errors, isDirty } = form.formState
  const slug = useWatch({ control: form.control, name: "slug" }).trim()
  const slugChanged = slug !== workspace.slug && slug !== ""
  const pending = update.isPending

  const onSubmit = form.handleSubmit(({ name, slug: newSlug, description }) => {
    setApiError(null)
    update.mutate(
      { name, slug: newSlug, description: description || null },
      {
        onSuccess: (saved) => {
          toast.success(`Workspace ${saved.name} saved`)
          if (saved.slug !== workspace.slug && addressSlug) {
            onNavigate(`${workspaceHomeHref(saved.slug)}settings`)
            return
          }
          form.reset({ name: saved.name, slug: saved.slug, description: saved.description ?? "" })
        },
        onError: (error) =>
          setApiError(
            applyApiErrors(error, FIELDS, form.setError, { codeFields: WORKSPACE_SLUG_CODES })
          ),
      }
    )
  })

  return (
    <Card>
      <CardHeader>
        <CardTitle>Workspace</CardTitle>
        <CardDescription>
          The name everyone sees, and the workspace's part of the address.
        </CardDescription>
      </CardHeader>
      <CardContent>
        {apiError && <ErrorBanner code={null} message={apiError} className="mb-4" />}
        <form onSubmit={(event) => void onSubmit(event)} noValidate className="max-w-xl">
          <FieldSet disabled={pending}>
            <Field data-invalid={Boolean(errors.name)}>
              <FieldLabel htmlFor="workspace-settings-name">Name</FieldLabel>
              <Input
                id="workspace-settings-name"
                autoComplete="off"
                aria-invalid={Boolean(errors.name)}
                {...form.register("name")}
              />
              <FieldError errors={[errors.name]} />
            </Field>
            <Field data-invalid={Boolean(errors.slug)}>
              <FieldLabel htmlFor="workspace-settings-slug">Slug</FieldLabel>
              <Input
                id="workspace-settings-slug"
                autoComplete="off"
                readOnly={isDefault}
                aria-invalid={Boolean(errors.slug)}
                {...form.register("slug")}
              />
              <FieldError errors={[errors.slug]} />
              {isDefault ? (
                <FieldDescription className="text-xs">
                  The default workspace keeps its slug: addresses without /w/… open it.
                </FieldDescription>
              ) : slugChanged ? (
                <FieldDescription className="text-xs text-warning">
                  Links and bookmarks with /w/{workspace.slug} stop working. The new address is /w/
                  {slug}.
                </FieldDescription>
              ) : (
                <FieldDescription className="text-xs">
                  Its address: /w/{workspace.slug}.
                </FieldDescription>
              )}
            </Field>
            <Field data-invalid={Boolean(errors.description)}>
              <FieldLabel htmlFor="workspace-settings-description">Description</FieldLabel>
              <Textarea
                id="workspace-settings-description"
                rows={3}
                aria-invalid={Boolean(errors.description)}
                {...form.register("description")}
              />
              <FieldError errors={[errors.description]} />
            </Field>
          </FieldSet>
          <div className="mt-5">
            <Button type="submit" disabled={pending || !isDirty}>
              {pending && <Spinner data-icon="inline-start" />}
              Save
            </Button>
          </div>
        </form>
      </CardContent>
    </Card>
  )
}
