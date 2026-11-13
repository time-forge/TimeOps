import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Controller, useForm, useWatch } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import type { SourceAuthType, SourceRepository, SourceTestResult } from "@/@types/models"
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
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Spinner } from "@/components/ui/spinner"
import {
  useCreateSourceRepository,
  useTestSourceConnection,
  useUpdateSourceRepository,
} from "@/hooks/api/use-source-repository"
import { applyApiErrors } from "@/lib/form-errors"
import {
  REPOSITORY_DESCRIPTION_MAX,
  REPOSITORY_NAME,
  REPOSITORY_NAME_MAX,
  REPOSITORY_NAME_MESSAGE,
  REPOSITORY_TOKEN_MAX,
  REPOSITORY_URL_MAX,
  REPOSITORY_USERNAME_MAX,
  defaultUsername,
} from "@/lib/source-repository"

const AUTH_ITEMS: { value: SourceAuthType; label: string }[] = [
  { value: "none", label: "None (public repository)" },
  { value: "token", label: "Token (HTTPS)" },
]

const schema = z.object({
  name: z.string().trim().max(REPOSITORY_NAME_MAX).regex(REPOSITORY_NAME, REPOSITORY_NAME_MESSAGE),
  url: z.string().trim().min(1, "Enter the repository's HTTPS URL.").max(REPOSITORY_URL_MAX),
  description: z.string().max(REPOSITORY_DESCRIPTION_MAX),
  authType: z.enum(["none", "token"]),
  username: z.string().trim().max(REPOSITORY_USERNAME_MAX),
  token: z
    .string()
    .max(REPOSITORY_TOKEN_MAX)
    .regex(/^\S*$/, "The token must not contain spaces or line breaks."),
})
type RepositoryForm = z.infer<typeof schema>
const FIELDS = ["name", "url", "description", "authType", "username", "token"] as const

/**
 * Connect a Git repository, or change an existing one (the name never changes). The token is write-only: on edit an
 * empty token keeps the stored one. "Test connection" resolves HEAD with what the form holds, before saving.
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
      authType: repository?.authType ?? "none",
      username: repository?.username ?? "",
      token: "",
    },
  })
  const { errors } = form.formState
  const authType = useWatch({ control: form.control, name: "authType" })
  const url = useWatch({ control: form.control, name: "url" })
  const pending = create.isPending || update.isPending
  const keepsToken = Boolean(repository?.hasToken)

  const onTest = form.handleSubmit((values) => {
    setApiError(null)
    setTestResult(null)
    test.mutate(
      {
        url: values.url,
        authType: values.authType,
        username: values.username || null,
        token: values.token || null,
        revision: null,
        repositoryId: repository?.id ?? null,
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
      authType: values.authType,
      username: values.authType === "token" ? values.username || null : null,
      token: values.authType === "token" ? values.token || null : null,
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
            repositories need a read-only token; it is stored encrypted and never shown again.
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
              <Field>
                <FieldLabel>Authentication</FieldLabel>
                <Controller
                  control={form.control}
                  name="authType"
                  render={({ field }) => (
                    <Select
                      items={AUTH_ITEMS}
                      value={field.value}
                      onValueChange={(v) => v && field.onChange(v)}
                    >
                      <SelectTrigger className="w-64" aria-label="Authentication">
                        <SelectValue />
                      </SelectTrigger>
                      <SelectContent>
                        {AUTH_ITEMS.map((item) => (
                          <SelectItem key={item.value} value={item.value}>
                            {item.label}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  )}
                />
              </Field>
              {authType === "token" && (
                <>
                  <Field data-invalid={Boolean(errors.username)}>
                    <FieldLabel htmlFor="repository-username">Username (optional)</FieldLabel>
                    <Input
                      id="repository-username"
                      autoComplete="off"
                      spellCheck={false}
                      placeholder={defaultUsername(url)}
                      aria-invalid={Boolean(errors.username)}
                      {...form.register("username")}
                    />
                    <FieldDescription className="text-xs">
                      Empty uses the host's default ({defaultUsername(url)}).
                    </FieldDescription>
                    <FieldError errors={[errors.username]} />
                  </Field>
                  <Field data-invalid={Boolean(errors.token)}>
                    <FieldLabel htmlFor="repository-token">Token</FieldLabel>
                    <Input
                      id="repository-token"
                      type="password"
                      autoComplete="new-password"
                      spellCheck={false}
                      placeholder={keepsToken ? "•••••••• (stored)" : "ghp_…"}
                      aria-invalid={Boolean(errors.token)}
                      {...form.register("token")}
                    />
                    <FieldDescription className="text-xs">
                      {keepsToken
                        ? "Leave empty to keep the stored token."
                        : "Read-only is enough: GitHub fine-grained token with Contents: Read, GitLab read_repository, Azure DevOps Code: Read."}
                    </FieldDescription>
                    <FieldError errors={[errors.token]} />
                  </Field>
                </>
              )}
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
  SOURCE_REPOSITORY_TOKEN_REQUIRED: "token",
}
