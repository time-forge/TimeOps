import { zodResolver } from "@hookform/resolvers/zod"
import { useRef, useState } from "react"
import { Controller, useForm, useWatch } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import type { Credential, CredentialKind } from "@/@types/models"
import { PasswordInput } from "@/components/auth/password-input"
import { Icon } from "@/components/shared/icons"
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
import { Textarea } from "@/components/ui/textarea"
import { useCreateCredential, useUpdateCredential } from "@/hooks/api/use-credential"
import {
  CREDENTIAL_DESCRIPTION_MAX,
  CREDENTIAL_KINDS,
  CREDENTIAL_KIND_LABEL,
  CREDENTIAL_NAME_MAX,
  CREDENTIAL_PASSPHRASE_MAX,
  CREDENTIAL_PASSWORD_MAX,
  CREDENTIAL_PRIVATE_KEY_MAX,
  CREDENTIAL_TOKEN_MAX,
  CREDENTIAL_USERNAME_MAX,
} from "@/lib/credential"
import { applyApiErrors } from "@/lib/form-errors"

const schema = z.object({
  name: z.string().trim().min(1, "Enter a name.").max(CREDENTIAL_NAME_MAX),
  kind: z.enum(["username_password", "ssh_key", "token"]),
  description: z.string().max(CREDENTIAL_DESCRIPTION_MAX),
  username: z.string().trim().max(CREDENTIAL_USERNAME_MAX),
  password: z.string().max(CREDENTIAL_PASSWORD_MAX),
  token: z
    .string()
    .max(CREDENTIAL_TOKEN_MAX)
    .regex(/^\S*$/, "The token must not contain spaces or line breaks."),
  privateKey: z.string().max(CREDENTIAL_PRIVATE_KEY_MAX),
  passphrase: z.string().max(CREDENTIAL_PASSPHRASE_MAX),
})
type CredentialForm = z.infer<typeof schema>
const FIELDS = [
  "name",
  "kind",
  "description",
  "username",
  "password",
  "token",
  "privateKey",
  "passphrase",
] as const

const codeFields: Record<string, (typeof FIELDS)[number]> = {
  CREDENTIAL_NAME_TAKEN: "name",
  CREDENTIAL_INVALID_KEY: "privateKey",
  CREDENTIAL_USERNAME_REQUIRED: "username",
}

/** The secret field of each kind (create requires it; edit keeps the stored one when it stays empty). */
const SECRET_FIELD: Record<CredentialKind, "password" | "token" | "privateKey"> = {
  username_password: "password",
  token: "token",
  ssh_key: "privateKey",
}

const SECRET_MESSAGE: Record<CredentialKind, string> = {
  username_password: "Enter the password.",
  token: "Enter the token.",
  ssh_key: "Paste the private key.",
}

/**
 * Create a library credential, or edit one (the name and kind never change). Secrets are write-only: on edit an
 * empty secret keeps the stored one. `kinds` limits the kinds offered (a picker that only accepts some).
 */
export function CredentialDialog({
  open,
  credential,
  onOpenChange,
  workspaceId,
  kinds = CREDENTIAL_KINDS,
  onSaved,
}: {
  open: boolean
  /** Null = create. */
  credential: Credential | null
  onOpenChange: (open: boolean) => void
  workspaceId?: string
  kinds?: CredentialKind[]
  onSaved?: (credential: Credential) => void
}) {
  const create = useCreateCredential(workspaceId, { meta: { skipErrorToast: true } })
  const update = useUpdateCredential(workspaceId, { meta: { skipErrorToast: true } })
  const [apiError, setApiError] = useState<string | null>(null)
  const fileInputRef = useRef<HTMLInputElement>(null)
  const form = useForm<CredentialForm>({
    resolver: zodResolver(schema),
    // The caller remounts the dialog (key) per credential, so the defaults are the credential's.
    defaultValues: {
      name: credential?.name ?? "",
      kind: credential?.kind ?? kinds[0],
      description: credential?.description ?? "",
      username: credential?.username ?? "",
      password: "",
      token: "",
      privateKey: "",
      passphrase: "",
    },
  })
  const { errors } = form.formState
  const kind = useWatch({ control: form.control, name: "kind" })
  const pending = create.isPending || update.isPending
  const isEdit = Boolean(credential)
  const kindItems = kinds.map((value) => ({ value, label: CREDENTIAL_KIND_LABEL[value] }))

  const loadKeyFile = (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0]
    if (!file) return
    void file.text().then((text) => form.setValue("privateKey", text, { shouldValidate: true }))
    event.target.value = ""
  }

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    const secretField = SECRET_FIELD[values.kind]
    if (!isEdit && !values[secretField].trim()) {
      form.setError(secretField, { type: "manual", message: SECRET_MESSAGE[values.kind] })
      return
    }
    // Credentials saved from the server form have no username (servers use their own SSH user); once set it stays.
    const usernameRequired = !credential || Boolean(credential.username)
    if (values.kind === "username_password" && usernameRequired && !values.username) {
      form.setError("username", { type: "manual", message: "Enter the username." })
      return
    }
    const secrets = {
      description: values.description.trim() || null,
      username: values.kind === "ssh_key" ? null : values.username || null,
      password: values.kind === "username_password" ? values.password || null : null,
      token: values.kind === "token" ? values.token || null : null,
      privateKey: values.kind === "ssh_key" ? values.privateKey || null : null,
      passphrase: values.kind === "ssh_key" ? values.passphrase || null : null,
    }
    const onError = (error: unknown) =>
      setApiError(applyApiErrors(error, FIELDS, form.setError, { codeFields }))
    const onSuccess = (saved: Credential) => {
      toast.success(`Credential ${saved.name} saved`)
      onSaved?.(saved)
      onOpenChange(false)
    }
    if (credential) {
      update.mutate({ credentialId: credential.id, request: secrets }, { onSuccess, onError })
    } else {
      create.mutate({ name: values.name, kind: values.kind, ...secrets }, { onSuccess, onError })
    }
  })

  return (
    <Dialog open={open} onOpenChange={(next) => !pending && onOpenChange(next)}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>{credential ? `Edit ${credential.name}` : "New credential"}</DialogTitle>
          <DialogDescription>
            Stored encrypted in this workspace and never shown again. Servers and repositories pick
            it by name.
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
        <form
          // Opened from a picker inside another form: React bubbles submit through the portal, so stop it here.
          onSubmit={(event) => {
            event.stopPropagation()
            void onSubmit(event)
          }}
          noValidate
        >
          <FieldSet disabled={pending}>
            <FieldGroup className="gap-4">
              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                <Field data-invalid={Boolean(errors.name)}>
                  <FieldLabel htmlFor="credential-name">Name</FieldLabel>
                  <Input
                    id="credential-name"
                    placeholder="github-bot"
                    autoComplete="off"
                    spellCheck={false}
                    readOnly={isEdit}
                    aria-invalid={Boolean(errors.name)}
                    {...form.register("name")}
                  />
                  <FieldError errors={[errors.name]} />
                </Field>
                <Field>
                  <FieldLabel>Kind</FieldLabel>
                  <Controller
                    control={form.control}
                    name="kind"
                    render={({ field }) => (
                      <Select
                        items={kindItems}
                        value={field.value}
                        disabled={isEdit}
                        onValueChange={(v) => v && field.onChange(v)}
                      >
                        <SelectTrigger className="w-full" aria-label="Kind">
                          <SelectValue />
                        </SelectTrigger>
                        <SelectContent>
                          {kindItems.map((item) => (
                            <SelectItem key={item.value} value={item.value}>
                              {item.label}
                            </SelectItem>
                          ))}
                        </SelectContent>
                      </Select>
                    )}
                  />
                </Field>
              </div>
              <Field data-invalid={Boolean(errors.description)}>
                <FieldLabel htmlFor="credential-description">Description (optional)</FieldLabel>
                <Input
                  id="credential-description"
                  maxLength={CREDENTIAL_DESCRIPTION_MAX}
                  placeholder="Read-only access to the platform repositories"
                  {...form.register("description")}
                />
                <FieldError errors={[errors.description]} />
              </Field>

              {kind !== "ssh_key" && (
                <Field data-invalid={Boolean(errors.username)}>
                  <FieldLabel htmlFor="credential-username">
                    {kind === "token" ? "Username (optional)" : "Username"}
                  </FieldLabel>
                  <Input
                    id="credential-username"
                    autoComplete="off"
                    spellCheck={false}
                    className="font-mono"
                    placeholder={kind === "token" ? "x-access-token" : "deploy"}
                    aria-invalid={Boolean(errors.username)}
                    {...form.register("username")}
                  />
                  {kind === "token" && (
                    <FieldDescription className="text-xs">
                      Empty uses the Git host's default (GitHub x-access-token, GitLab oauth2).
                    </FieldDescription>
                  )}
                  <FieldError errors={[errors.username]} />
                </Field>
              )}

              {kind === "username_password" && (
                <Field data-invalid={Boolean(errors.password)}>
                  <FieldLabel htmlFor="credential-password">Password</FieldLabel>
                  <PasswordInput
                    id="credential-password"
                    autoComplete="new-password"
                    placeholder={isEdit ? "•••••••• (stored)" : "••••••••••••"}
                    aria-invalid={Boolean(errors.password)}
                    {...form.register("password")}
                  />
                  {isEdit && (
                    <FieldDescription className="text-xs">
                      Leave empty to keep the stored password.
                    </FieldDescription>
                  )}
                  <FieldError errors={[errors.password]} />
                </Field>
              )}

              {kind === "token" && (
                <Field data-invalid={Boolean(errors.token)}>
                  <FieldLabel htmlFor="credential-token">Token</FieldLabel>
                  <PasswordInput
                    id="credential-token"
                    autoComplete="new-password"
                    spellCheck={false}
                    placeholder={isEdit ? "•••••••• (stored)" : "ghp_…"}
                    aria-invalid={Boolean(errors.token)}
                    {...form.register("token")}
                  />
                  <FieldDescription className="text-xs">
                    {isEdit
                      ? "Leave empty to keep the stored token."
                      : "For Git, read-only is enough: GitHub fine-grained token with Contents: Read, GitLab read_repository, Azure DevOps Code: Read."}
                  </FieldDescription>
                  <FieldError errors={[errors.token]} />
                </Field>
              )}

              {kind === "ssh_key" && (
                <>
                  <Field data-invalid={Boolean(errors.privateKey)}>
                    <div className="flex items-center justify-between">
                      <FieldLabel htmlFor="credential-key">Private key</FieldLabel>
                      <Button
                        type="button"
                        variant="link"
                        size="xs"
                        className="h-auto px-0 text-[11px]"
                        onClick={() => fileInputRef.current?.click()}
                      >
                        <Icon name="upload" data-icon="inline-start" />
                        Load from file
                      </Button>
                      <input
                        ref={fileInputRef}
                        type="file"
                        className="hidden"
                        onChange={loadKeyFile}
                      />
                    </div>
                    <Textarea
                      id="credential-key"
                      rows={5}
                      spellCheck={false}
                      placeholder={
                        isEdit
                          ? `Stored key ${credential?.keyFingerprint ?? ""}: paste a new one to replace it`
                          : "-----BEGIN OPENSSH PRIVATE KEY-----\n...\n-----END OPENSSH PRIVATE KEY-----"
                      }
                      className="max-h-48 resize-none font-mono text-xs"
                      aria-invalid={Boolean(errors.privateKey)}
                      {...form.register("privateKey")}
                    />
                    <FieldError errors={[errors.privateKey]} />
                  </Field>
                  <Field data-invalid={Boolean(errors.passphrase)}>
                    <FieldLabel htmlFor="credential-passphrase">Passphrase (optional)</FieldLabel>
                    <Input
                      id="credential-passphrase"
                      type="password"
                      autoComplete="off"
                      className="font-mono"
                      {...form.register("passphrase")}
                    />
                    <FieldError errors={[errors.passphrase]} />
                  </Field>
                </>
              )}
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
              Cancel
            </Button>
            <Button type="submit" disabled={pending}>
              {pending && <Spinner data-icon="inline-start" />}
              {credential ? "Save" : "Create"}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
