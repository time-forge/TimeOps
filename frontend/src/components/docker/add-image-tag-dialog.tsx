import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { useForm } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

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
import { useAddDockerImageTag } from "@/hooks/api/use-docker"
import { applyApiErrors } from "@/lib/form-errors"

/** The Api's limit for an image reference (ImageTagRef.MaxLength). */
const REFERENCE_MAX = 255

const schema = z.object({
  reference: z
    .string()
    .trim()
    .min(1, "Enter name:tag, e.g. shop/web:prod.")
    .max(REFERENCE_MAX)
    .refine(
      (v) => v.lastIndexOf(":") > v.lastIndexOf("/"),
      "Add a tag after ':' (e.g. shop/web:prod)."
    ),
})
type TagForm = z.infer<typeof schema>
const FIELDS = ["reference"] as const

/**
 * Gives an image one more tag (`name:tag`). A tag another image has moves to this one (Docker's rule), so an app using
 * `name:tag` gets this image on its next apply.
 */
export function AddImageTagDialog({
  open,
  onOpenChange,
  workspaceId,
  hostId,
  imageId,
  suggestion,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
  hostId: string
  imageId: string
  /** The image's first tag: its name is offered with an empty tag. */
  suggestion?: string
}) {
  const add = useAddDockerImageTag(workspaceId, { meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<TagForm>({
    resolver: zodResolver(schema),
    defaultValues: {
      reference: suggestion ? `${suggestion.slice(0, suggestion.lastIndexOf(":"))}:` : "",
    },
  })
  const { errors } = form.formState

  const onSubmit = form.handleSubmit(({ reference }) => {
    setApiError(null)
    add.mutate(
      { hostId, id: imageId, reference },
      {
        onSuccess: () => {
          toast.success(`Tagged ${reference}`)
          onOpenChange(false)
        },
        onError: (error) => setApiError(applyApiErrors(error, FIELDS, form.setError)),
      }
    )
  })

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>Add a tag</DialogTitle>
          <DialogDescription>
            Another name for this image, e.g. shop/web:prod. If another image has this tag, the tag
            moves to this one.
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
          <FieldSet disabled={add.isPending}>
            <FieldGroup>
              <Field data-invalid={Boolean(errors.reference)}>
                <FieldLabel htmlFor="image-tag">Tag</FieldLabel>
                <Input
                  id="image-tag"
                  autoComplete="off"
                  spellCheck={false}
                  className="font-mono"
                  placeholder="shop/web:prod"
                  aria-invalid={Boolean(errors.reference)}
                  {...form.register("reference")}
                />
                <FieldDescription className="text-xs">
                  Lower-case name (a registry host and port in front are allowed), then : and the
                  tag.
                </FieldDescription>
                <FieldError errors={[errors.reference]} />
              </Field>
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
              Cancel
            </Button>
            <Button type="submit" disabled={add.isPending}>
              {add.isPending && <Spinner data-icon="inline-start" />}
              Add tag
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
