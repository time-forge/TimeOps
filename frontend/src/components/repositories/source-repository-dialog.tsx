import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Controller, useForm } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import type { SourceRepository, SourceTestResult } from "@/@types/models"
import { CredentialSelect } from "@/components/credentials/credential-select"
import { SourceTestResultBox } from "@/components/repositories/source-test-result"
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
import {
  useCreateSourceRepository,
  useTestSourceConnection,
  useUpdateSourceRepository,
} from "@/hooks/api/use-source-repository"
import { GIT_CREDENTIAL_KINDS } from "@/lib/credential"
import { applyApiErrors } from "@/lib/form-errors"
import {
  REPOSITORY_DESCRIPTION_MAX,
  REPOSITORY_NAME,
  REPOSITORY_NAME_MAX,
  REPOSITORY_NAME_MESSAGE,
  REPOSITORY_URL_MAX,
} from "@/lib/source-repository"

const schema = z.object({
  name: z.string().trim().max(REPOSITORY_NAME_MAX).regex(REPOSITORY_NAME, REPOSITORY_NAME_MESSAGE),
  url: z.string().trim().min(1, "Enter the repository's HTTPS URL.").max(REPOSITORY_URL_MAX),
  description: z.string().max(REPOSITORY_DESCRIPTION_MAX),
  credentialId: z.string().nullable(),
})
type RepositoryForm = z.infer<typeof schema>
const FIELDS = ["name", "url", "description", "credentialId"] as const

/**
 * Connect a Git repository, or change an existing one (the name never changes). Private repositories pick a
 * credential of the library (token or username and password). "Test connection" resolves HEAD with what the form
 * holds, before saving.
 */
export function SourceRepositoryDialog({
  open,
  repository,
  onOpenChange,
  workspaceId,
}: {
  open: boolean
  /** Null = create. */
  repository: SourceRepository | null
  onOpenChange: (open: boolean) => void
  workspaceId?: string
}) {
  const create = useCreateSourceRepository(workspaceId, { meta: { skipErrorToast: true } })
  const update = useUpdateSourceRepository(workspaceId, { meta: { skipErrorToast: true } })
  const test = useTestSourceConnection(workspaceId, { meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const [testResult, setTestResult] = useState<SourceTestResult | null>(null)
  const form = useForm<RepositoryForm>({
    resolver: zodResolver(schema),
    // The page remounts the dialog (key) for each repository, so the defaults are the repository's.
    defaultValues: {
      name: repository?.name ?? "",
      url: repository?.url ?? "",
      description: repository?.description ?? "",
      credentialId: repository?.credentialId ?? null,
    },
  })
  const { errors } = form.formState
  const pending = create.isPending || update.isPending

  const onTest = form.handleSubmit((values) => {
    setApiError(null)
    setTestResult(null)
    test.mutate(
      {
        url: values.url,
        credentialId: values.credentialId,
        revision: null,
      },
      {
        onSuccess: setTestResult,
        onError: (error) =>
          setApiError(applyApiErrors(error, FIELDS, form.setError, { codeFields })),
      }
    )
  })

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    const connection = {
      url: values.url,
      description: values.description.trim() || null,
      credentialId: values.credentialId,
    }
    const onError = (error: unknown) =>
      setApiError(applyApiErrors(error, FIELDS, form.setError, { codeFields }))
    if (repository) {
      update.mutate(
        { repositoryId: repository.id, request: connection },
        {
          onSuccess: (saved) => {
            toast.success(`Repository ${saved.name} saved`)
            onOpenChange(false)
          },
          onError,
        }
      )
    } else {
      create.mutate(
        { name: values.name, ...connection },
        {
          onSuccess: (saved) => {
            toast.success(`Repository ${saved.name} connected`)
            onOpenChange(false)
          },
          onError,
        }
      )
    }
  })

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>
            {repository ? `Edit repository ${repository.name}` : "Connect a Git repository"}
          </DialogTitle>
          <DialogDescription>
            GitHub, GitLab, Bitbucket, Azure DevOps or any Git server over HTTPS. Private
            repositories log in with a credential: a read-only token, or a username and password.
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
          <FieldSet disabled={pending}>
            <FieldGroup className="gap-4">
              <Field data-invalid={Boolean(errors.name)}>
                <FieldLabel htmlFor="repository-name">Name</FieldLabel>
                <Input
                  id="repository-name"
                  placeholder="platform-charts"
                  autoComplete="off"
                  spellCheck={false}
                  readOnly={Boolean(repository)}
                  aria-invalid={Boolean(errors.name)}
                  {...form.register("name")}
                />
                <FieldDescription className="text-xs">
                  {repository
                    ? "The name never changes."
                    : "Lowercase letters, digits and '-'. Cannot be changed later."}
                </FieldDescription>
                <FieldError errors={[errors.name]} />
              </Field>
              <Field data-invalid={Boolean(errors.url)}>
                <FieldLabel htmlFor="repository-url">URL</FieldLabel>
                <Input
                  id="repository-url"
                  placeholder="https://github.com/org/repo.git"
                  autoComplete="off"
                  spellCheck={false}
                  className="font-mono"
                  aria-invalid={Boolean(errors.url)}
                  {...form.register("url")}
                />
                <FieldError errors={[errors.url]} />
              </Field>
              <Field data-invalid={Boolean(errors.description)}>
                <FieldLabel htmlFor="repository-description">Description (optional)</FieldLabel>
                <Input
                  id="repository-description"
                  maxLength={REPOSITORY_DESCRIPTION_MAX}
                  placeholder="Helm charts of the platform team"
                  {...form.register("description")}
                />
                <FieldError errors={[errors.description]} />
              </Field>
              <Field data-invalid={Boolean(errors.credentialId)}>
                <FieldLabel htmlFor="repository-credential">Credential</FieldLabel>
                <Controller
                  control={form.control}
                  name="credentialId"
                  render={({ field }) => (
                    <CredentialSelect
                      id="repository-credential"
                      workspaceId={workspaceId}
                      kinds={GIT_CREDENTIAL_KINDS}
                      noneLabel="None (public repository)"
                      value={field.value}
                      onChange={field.onChange}
                      invalid={Boolean(errors.credentialId)}
                    />
                  )}
                />
                <FieldDescription className="text-xs">
                  Token or username and password, managed on the Credentials page.
                </FieldDescription>
                <FieldError errors={[errors.credentialId]} />
              </Field>
              {testResult && <SourceTestResultBox result={testResult} />}
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5 sm:justify-between">
            <Button
              type="button"
              variant="outline"
              disabled={pending || test.isPending}
              onClick={() => void onTest()}
            >
              {test.isPending && <Spinner data-icon="inline-start" />}
              Test connection
            </Button>
            <div className="flex gap-2">
              <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
                Cancel
              </Button>
              <Button type="submit" disabled={pending}>
                {pending && <Spinner data-icon="inline-start" />}
                {repository ? "Save" : "Connect"}
              </Button>
            </div>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

const codeFields: Record<string, (typeof FIELDS)[number]> = {
  SOURCE_REPOSITORY_NAME_TAKEN: "name",
  SOURCE_REPOSITORY_URL_TAKEN: "url",
  SOURCE_REPOSITORY_URL_INVALID: "url",
  CREDENTIAL_NOT_FOUND: "credentialId",
  CREDENTIAL_KIND_NOT_SUPPORTED: "credentialId",
}
