import { useRef, useState } from "react"
import { zodResolver } from "@hookform/resolvers/zod"
import { isAxiosError } from "axios"
import { AlertTriangle, CheckCircle2, Key, Library, Lock, Server, Upload } from "lucide-react"
import { Controller, useForm, useWatch } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import type { ApiErrorResponse } from "@/@types/common"
import type { ServerAuth, ServerDetail, TestConnectionResponse } from "@/@types/models"
import { PasswordInput } from "@/components/auth/password-input"
import { CredentialSelect } from "@/components/credentials/credential-select"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Dialog, DialogContent, DialogDescription, DialogTitle } from "@/components/ui/dialog"
import { Field, FieldError, FieldLabel, FieldSet } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Spinner } from "@/components/ui/spinner"
import { Tabs, TabsList, TabsTrigger } from "@/components/ui/tabs"
import { authMethodLabel } from "@/components/servers/auth-method"
import { WorkspaceKeyPanel } from "@/components/servers/workspace-key-panel"
import { Textarea } from "@/components/ui/textarea"
import { useCreateServer, useTestConnection, useUpdateServer } from "@/hooks/api/use-server"
import { SERVER_CREDENTIAL_KINDS } from "@/lib/credential"
import { applyApiErrors } from "@/lib/form-errors"

/** docs/api/servers.md: codes the dialog maps onto fields or reacts to. */
const ERROR_CODES = {
  nameTaken: "SERVER_NAME_TAKEN",
  credentialNameTaken: "SERVER_CREDENTIAL_NAME_TAKEN",
  hostKeyMismatch: "SERVER_HOST_KEY_MISMATCH",
} as const

const DEFAULT_PORT = 22
const DEFAULT_USERNAME = "root"

const serverFormSchema = z
  .object({
    name: z
      .string()
      .trim()
      .min(1, "Name is required")
      .max(200, "Name must be 200 characters or less"),
    host: z
      .string()
      .trim()
      .min(1, "Host is required")
      .max(255, "Host must be 255 characters or less"),
    port: z
      .number({ error: "Port must be between 1 and 65535" })
      .int()
      .min(1, "Port must be between 1 and 65535")
      .max(65535, "Port must be between 1 and 65535"),
    username: z
      .string()
      .trim()
      .min(1, "Username is required")
      .max(100, "Username must be 100 characters or less"),
    keepCurrentCredential: z.boolean(),
    authMethod: z.enum(["workspace_key", "password", "ssh_key", "credential"]),
    credentialId: z.string().nullable(),
    password: z.string(),
    privateKey: z.string(),
    passphrase: z.string(),
    saveReusableCredential: z.boolean(),
    credentialName: z.string().max(200, "Credential name must be 200 characters or less"),
    trustedHostKey: z.boolean(),
  })
  .superRefine((data, ctx) => {
    if (data.keepCurrentCredential) return
    if (data.authMethod === "password" && !data.password)
      ctx.addIssue({
        code: "custom",
        path: ["password"],
        message: "Password is required when using password authentication",
      })
    if (data.authMethod === "credential" && !data.credentialId)
      ctx.addIssue({
        code: "custom",
        path: ["credentialId"],
        message: "Choose a saved credential",
      })
    if (data.authMethod === "ssh_key" && !data.privateKey.trim())
      ctx.addIssue({
        code: "custom",
        path: ["privateKey"],
        message: "SSH private key is required when using key authentication",
      })
  })

type ServerFormValues = z.infer<typeof serverFormSchema>

const FIELDS = [
  "name",
  "host",
  "port",
  "username",
  "password",
  "privateKey",
  "passphrase",
  "credentialName",
  "credentialId",
] as const

/** Api field paths → form fields. */
const FIELD_MAP = {
  "auth.password": "password",
  "auth.privateKey": "privateKey",
  "auth.passphrase": "passphrase",
  "auth.credentialId": "credentialId",
} as const

const emptyValues = (server?: ServerDetail | null): ServerFormValues => ({
  name: server?.name ?? "",
  host: server?.host ?? "",
  port: server?.port ?? DEFAULT_PORT,
  username: server?.username ?? DEFAULT_USERNAME,
  keepCurrentCredential: Boolean(server),
  // New servers default to the workspace key: nothing to type, no secret handed to TimeOps. A server using a
  // library credential (named) opens on "Saved" with it selected.
  authMethod:
    server?.credential.name && server.authMethod !== "workspace_key"
      ? "credential"
      : (server?.authMethod ?? "workspace_key"),
  credentialId: server?.credential.name ? server.credential.id : null,
  password: "",
  privateKey: "",
  passphrase: "",
  saveReusableCredential: false,
  credentialName: "",
  trustedHostKey: false,
})

/** Add (no `server`) or edit a server. Save needs a successful "Test connection" of the current values. */
export function ServerDialog({
  open,
  onOpenChange,
  workspaceId,
  server,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
  server?: ServerDetail | null
}) {
  const testConnection = useTestConnection(workspaceId, { meta: { skipErrorToast: true } })
  const createServer = useCreateServer(workspaceId, { meta: { skipErrorToast: true } })
  const updateServer = useUpdateServer(workspaceId, { meta: { skipErrorToast: true } })
  const isSaving = createServer.isPending || updateServer.isPending

  return (
    <Dialog open={open} onOpenChange={(next) => !isSaving && onOpenChange(next)}>
      <DialogContent className="flex max-h-[92vh] flex-col gap-0 overflow-hidden p-0 sm:max-w-xl">
        {/* Mounted only while open: every opening starts from fresh form state. */}
        <ServerDialogBody
          server={server}
          workspaceId={workspaceId}
          onClose={() => onOpenChange(false)}
          testConnection={testConnection}
          createServer={createServer}
          updateServer={updateServer}
        />
      </DialogContent>
    </Dialog>
  )
}

function ServerDialogBody({
  server,
  onClose,
  testConnection,
  createServer,
  updateServer,
  workspaceId,
}: {
  server?: ServerDetail | null
  onClose: () => void
  testConnection: ReturnType<typeof useTestConnection>
  createServer: ReturnType<typeof useCreateServer>
  updateServer: ReturnType<typeof useUpdateServer>
  workspaceId?: string
}) {
  const isEdit = Boolean(server)
  const isSaving = createServer.isPending || updateServer.isPending

  const [testResult, setTestResult] = useState<TestConnectionResponse | null>(null)
  const [testedSnapshot, setTestedSnapshot] = useState<string | null>(null)
  const [globalError, setGlobalError] = useState<string | null>(null)
  const fileInputRef = useRef<HTMLInputElement>(null)

  const form = useForm<ServerFormValues>({
    resolver: zodResolver(serverFormSchema),
    defaultValues: emptyValues(server),
  })
  const { errors } = form.formState
  const values = useWatch({ control: form.control })

  // What "Test connection" proved; editing any of it invalidates the test.
  const snapshot = JSON.stringify({
    host: values.host?.trim(),
    port: values.port,
    username: values.username?.trim(),
    keep: values.keepCurrentCredential,
    method: values.authMethod,
    credentialId: values.credentialId,
    password: values.password,
    privateKey: values.privateKey,
    passphrase: values.passphrase,
  })
  // A result only counts for the values it tested; editing any of them asks for a new test.
  const testIsCurrent = testedSnapshot === snapshot

  const buildAuth = (v: ServerFormValues): ServerAuth | null => {
    if (isEdit && v.keepCurrentCredential) return null
    if (v.authMethod === "workspace_key") return { method: "workspace_key" }
    if (v.authMethod === "credential")
      return { method: "credential", credentialId: v.credentialId! }
    return v.authMethod === "password"
      ? { method: "password", password: v.password }
      : { method: "ssh_key", privateKey: v.privateKey, passphrase: v.passphrase || null }
  }

  const apiErrorToForm = (error: unknown) =>
    applyApiErrors(error, FIELDS, form.setError, {
      fieldMap: FIELD_MAP,
      codeFields: {
        [ERROR_CODES.nameTaken]: "name",
        [ERROR_CODES.credentialNameTaken]: "credentialName",
        CREDENTIAL_NOT_FOUND: "credentialId",
        CREDENTIAL_KIND_NOT_SUPPORTED: "credentialId",
      },
    })

  const runTest = async () => {
    setGlobalError(null)
    const valid = await form.trigger([
      "host",
      "port",
      "username",
      "password",
      "privateKey",
      "credentialId",
    ])
    if (!valid) return
    const v = form.getValues()
    const tested = snapshot
    testConnection.mutate(
      {
        serverId: server?.id ?? null,
        host: v.host.trim(),
        port: v.port,
        username: v.username.trim(),
        auth: buildAuth(v),
      },
      {
        onSuccess: (result) => {
          setTestResult(result)
          setTestedSnapshot(tested)
          form.setValue("trustedHostKey", false)
        },
        onError: (error) => setGlobalError(apiErrorToForm(error)),
      }
    )
  }

  const loadKeyFile = (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0]
    if (!file) return
    void file.text().then((text) => form.setValue("privateKey", text, { shouldValidate: true }))
    event.target.value = ""
  }

  const onSubmit = form.handleSubmit((v) => {
    setGlobalError(null)
    // Rename (or other non-connection edits) of a kept connection: no SSH needed, the pinned key stays.
    if (server && renameOnly) {
      updateServer.mutate(
        {
          serverId: server.id,
          request: {
            name: v.name.trim(),
            host: server.host,
            port: server.port,
            username: server.username,
            auth: null,
            trustedHostKeyFingerprint: server.hostKey.fingerprint,
          },
        },
        {
          onSuccess: () => {
            toast.success("Server updated")
            onClose()
          },
          onError: (error) => setGlobalError(apiErrorToForm(error)),
        }
      )
      return
    }
    if (!testResult?.ok || !testIsCurrent || !testResult.hostKey) {
      setGlobalError('Run "Test connection" successfully before saving.')
      return
    }
    if (!v.trustedHostKey) {
      form.setError("trustedHostKey", {
        type: "manual",
        message: "Confirm that you trust this host key.",
      })
      return
    }

    const common = {
      name: v.name.trim(),
      host: v.host.trim(),
      port: v.port,
      username: v.username.trim(),
      trustedHostKeyFingerprint: testResult.hostKey.fingerprint,
    }
    const onError = (error: unknown) => {
      if (
        isAxiosError<ApiErrorResponse>(error) &&
        error.response?.data?.error?.code === ERROR_CODES.hostKeyMismatch
      ) {
        setTestResult(null)
        setTestedSnapshot(null)
      }
      setGlobalError(apiErrorToForm(error))
    }
    const done = (message: string) => {
      toast.success(message)
      onClose()
    }

    if (server) {
      updateServer.mutate(
        { serverId: server.id, request: { ...common, auth: buildAuth(v) } },
        { onSuccess: () => done("Server updated"), onError }
      )
    } else {
      createServer.mutate(
        {
          ...common,
          auth: buildAuth(v)!,
          credentialName:
            (v.authMethod === "password" || v.authMethod === "ssh_key") && v.saveReusableCredential
              ? v.credentialName.trim() || common.name
              : null,
        },
        { onSuccess: () => done("Server added"), onError }
      )
    }
  })

  // Edit where nothing about the connection changed (same host/port/user, kept credential).
  const renameOnly =
    Boolean(server) &&
    Boolean(values.keepCurrentCredential) &&
    values.host?.trim() === server?.host &&
    values.port === server?.port &&
    values.username?.trim() === server?.username
  const canSave =
    !isSaving &&
    (renameOnly || (testResult?.ok === true && testIsCurrent && Boolean(values.trustedHostKey)))
  const showAuthInputs = !(isEdit && values.keepCurrentCredential)

  return (
    <>
      <div className="flex h-14 shrink-0 items-center gap-2.5 border-b px-6">
        <div className="flex size-8 items-center justify-center rounded-lg border border-primary/20 bg-primary/10 text-primary">
          <Server className="size-4" />
        </div>
        <div>
          <DialogTitle className="text-sm font-semibold tracking-tight">
            {isEdit ? "Edit server" : "Add server"}
          </DialogTitle>
          <DialogDescription className="text-[11px]">
            {isEdit
              ? "Update remote host connection parameters"
              : "Connect and configure a new machine over SSH"}
          </DialogDescription>
        </div>
      </div>

      <form onSubmit={onSubmit} noValidate className="flex min-h-0 flex-1 flex-col">
        <div className="flex-1 space-y-5 overflow-y-auto p-6">
          <FieldSet disabled={isSaving} className="gap-4">
            {globalError && (
              <div
                role="alert"
                className="flex items-start gap-2 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
              >
                <AlertTriangle className="mt-0.5 size-4 shrink-0" />
                <span>{globalError}</span>
              </div>
            )}

            <Field data-invalid={Boolean(errors.name)}>
              <FieldLabel htmlFor="server-name">Name</FieldLabel>
              <Input
                id="server-name"
                placeholder="e.g. oracle-arm-1, hetzner-fsn-prod"
                aria-invalid={Boolean(errors.name)}
                {...form.register("name")}
              />
              <FieldError errors={[errors.name]} />
            </Field>

            <div className="grid grid-cols-3 gap-3">
              <Field data-invalid={Boolean(errors.host)} className="col-span-2">
                <FieldLabel htmlFor="server-host">Host / IP address</FieldLabel>
                <Input
                  id="server-host"
                  className="font-mono"
                  placeholder="e.g. 159.69.112.44 or server.domain.com"
                  aria-invalid={Boolean(errors.host)}
                  {...form.register("host")}
                />
                <FieldError errors={[errors.host]} />
              </Field>
              <Field data-invalid={Boolean(errors.port)}>
                <FieldLabel htmlFor="server-port">Port</FieldLabel>
                <Input
                  id="server-port"
                  type="number"
                  className="font-mono"
                  aria-invalid={Boolean(errors.port)}
                  {...form.register("port", { valueAsNumber: true })}
                />
                <FieldError errors={[errors.port]} />
              </Field>
            </div>

            <Field data-invalid={Boolean(errors.username)}>
              <FieldLabel htmlFor="server-username">SSH Username</FieldLabel>
              <Input
                id="server-username"
                className="font-mono"
                placeholder="root"
                aria-invalid={Boolean(errors.username)}
                {...form.register("username")}
              />
              <FieldError errors={[errors.username]} />
            </Field>

            {/* Authentication */}
            <div className="space-y-3 border-t pt-4">
              <div className="flex items-center justify-between">
                <span className="text-sm font-medium">SSH Authentication</span>
                {isEdit && (
                  <Controller
                    control={form.control}
                    name="keepCurrentCredential"
                    render={({ field }) => (
                      <label className="flex cursor-pointer items-center gap-2 text-xs text-muted-foreground hover:text-foreground">
                        <Checkbox checked={field.value} onCheckedChange={field.onChange} />
                        Keep current credential
                      </label>
                    )}
                  />
                )}
              </div>

              {!showAuthInputs ? (
                <div className="space-y-1 rounded-lg border bg-muted p-3 font-mono text-xs text-muted-foreground">
                  <div className="flex items-center gap-2 font-semibold text-foreground">
                    <Lock className="size-3.5 text-primary" />
                    <span>Current credential retained</span>
                  </div>
                  <p className="text-[11px]">
                    Method: {server ? authMethodLabel[server.credential.authMethod] : ""}
                    {server?.credential.name && (
                      <span className="block truncate">Credential: {server.credential.name}</span>
                    )}
                    {server?.credential.keyFingerprint && (
                      <span className="block truncate">
                        Fingerprint: {server.credential.keyFingerprint}
                      </span>
                    )}
                  </p>
                </div>
              ) : (
                <div className="space-y-3">
                  <Controller
                    control={form.control}
                    name="authMethod"
                    render={({ field }) => (
                      <Tabs value={field.value} onValueChange={field.onChange}>
                        <TabsList className="w-full">
                          <TabsTrigger value="workspace_key">
                            <Server />
                            TimeOps key
                          </TabsTrigger>
                          <TabsTrigger value="password">
                            <Lock />
                            Password
                          </TabsTrigger>
                          <TabsTrigger value="ssh_key">
                            <Key />
                            SSH key
                          </TabsTrigger>
                          <TabsTrigger value="credential">
                            <Library />
                            Saved
                          </TabsTrigger>
                        </TabsList>
                      </Tabs>
                    )}
                  />

                  {values.authMethod === "workspace_key" ? (
                    <WorkspaceKeyPanel workspaceId={workspaceId} />
                  ) : values.authMethod === "credential" ? (
                    <Field data-invalid={Boolean(errors.credentialId)}>
                      <FieldLabel htmlFor="server-credential">Saved credential</FieldLabel>
                      <Controller
                        control={form.control}
                        name="credentialId"
                        render={({ field }) => (
                          <CredentialSelect
                            id="server-credential"
                            workspaceId={workspaceId}
                            kinds={SERVER_CREDENTIAL_KINDS}
                            value={field.value}
                            onChange={field.onChange}
                            invalid={Boolean(errors.credentialId)}
                          />
                        )}
                      />
                      <p className="text-[11px] text-muted-foreground">
                        An SSH key or password from the Credentials page. The server logs in as the
                        SSH username above.
                      </p>
                      <FieldError errors={[errors.credentialId]} />
                    </Field>
                  ) : values.authMethod === "password" ? (
                    <Field data-invalid={Boolean(errors.password)}>
                      <FieldLabel htmlFor="server-password">Password</FieldLabel>
                      <PasswordInput
                        id="server-password"
                        autoComplete="off"
                        placeholder="••••••••••••"
                        aria-invalid={Boolean(errors.password)}
                        {...form.register("password")}
                      />
                      <FieldError errors={[errors.password]} />
                    </Field>
                  ) : (
                    <>
                      <Field data-invalid={Boolean(errors.privateKey)}>
                        <div className="flex items-center justify-between">
                          <FieldLabel htmlFor="server-key">Private key</FieldLabel>
                          <Button
                            type="button"
                            variant="link"
                            size="xs"
                            className="h-auto px-0 text-[11px]"
                            onClick={() => fileInputRef.current?.click()}
                          >
                            <Upload data-icon="inline-start" />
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
                          id="server-key"
                          rows={5}
                          spellCheck={false}
                          placeholder={
                            "-----BEGIN OPENSSH PRIVATE KEY-----\n...\n-----END OPENSSH PRIVATE KEY-----"
                          }
                          className="max-h-48 resize-none font-mono text-xs"
                          aria-invalid={Boolean(errors.privateKey)}
                          {...form.register("privateKey")}
                        />
                        <FieldError errors={[errors.privateKey]} />
                      </Field>
                      <Field data-invalid={Boolean(errors.passphrase)}>
                        <FieldLabel htmlFor="server-passphrase">Passphrase (optional)</FieldLabel>
                        <Input
                          id="server-passphrase"
                          type="password"
                          autoComplete="off"
                          className="font-mono"
                          placeholder="Optional private key passphrase"
                          {...form.register("passphrase")}
                        />
                        <FieldError errors={[errors.passphrase]} />
                      </Field>
                    </>
                  )}

                  {!isEdit &&
                    (values.authMethod === "password" || values.authMethod === "ssh_key") && (
                      <div className="space-y-2 pt-1">
                        <Controller
                          control={form.control}
                          name="saveReusableCredential"
                          render={({ field }) => (
                            <label className="flex cursor-pointer items-center gap-2 text-xs text-muted-foreground hover:text-foreground">
                              <Checkbox checked={field.value} onCheckedChange={field.onChange} />
                              Save as reusable credential
                            </label>
                          )}
                        />
                        {values.saveReusableCredential && (
                          <Field data-invalid={Boolean(errors.credentialName)}>
                            <Input
                              aria-label="Credential name"
                              placeholder="Credential name (e.g. dev-cluster-key)"
                              aria-invalid={Boolean(errors.credentialName)}
                              {...form.register("credentialName")}
                            />
                            <FieldError errors={[errors.credentialName]} />
                          </Field>
                        )}
                      </div>
                    )}
                </div>
              )}
            </div>

            {/* Connection verification */}
            <div className="space-y-3 border-t pt-4">
              <div className="flex items-center justify-between gap-3">
                <div>
                  <h4 className="text-xs font-semibold">Connection Verification</h4>
                  <p className="text-[11px] text-muted-foreground">
                    Test SSH handshake and verify remote server facts before saving.
                  </p>
                </div>
                <Button
                  type="button"
                  variant="outline"
                  disabled={testConnection.isPending}
                  onClick={() => void runTest()}
                >
                  {testConnection.isPending && <Spinner data-icon="inline-start" />}
                  {testConnection.isPending ? "Testing…" : "Test connection"}
                </Button>
              </div>

              {testResult && testIsCurrent && (
                <TestResultPanel
                  result={testResult}
                  pinnedFingerprint={server?.hostKey.fingerprint}
                  onEnterCredential={() => form.setValue("keepCurrentCredential", false)}
                  trustControl={
                    <Controller
                      control={form.control}
                      name="trustedHostKey"
                      render={({ field }) => (
                        <label className="flex cursor-pointer items-start gap-2.5 pt-1 text-xs font-medium">
                          <Checkbox
                            className="mt-0.5 border-muted-foreground"
                            checked={field.value}
                            onCheckedChange={field.onChange}
                          />
                          I trust this host key and authorize TimeOps to manage this machine
                        </label>
                      )}
                    />
                  }
                  trustError={errors.trustedHostKey}
                />
              )}
            </div>
          </FieldSet>
        </div>

        <div className="flex shrink-0 items-center justify-end gap-2.5 border-t bg-muted/50 px-6 py-4">
          <Button type="button" variant="outline" size="lg" disabled={isSaving} onClick={onClose}>
            Cancel
          </Button>
          <Button type="submit" size="lg" disabled={!canSave}>
            {isSaving && <Spinner data-icon="inline-start" />}
            {isSaving ? "Saving…" : isEdit ? "Save changes" : "Save server"}
          </Button>
        </div>
      </form>
    </>
  )
}

const failureLabel: Record<string, string> = {
  unreachable: "unreachable",
  timeout: "timeout",
  auth_failed: "authentication failed",
  host_key_changed: "host key changed",
  unsupported_os: "unsupported OS",
}

function TestResultPanel({
  result,
  pinnedFingerprint,
  trustControl,
  onEnterCredential,
  trustError,
}: {
  result: TestConnectionResponse
  pinnedFingerprint?: string
  trustControl: React.ReactNode
  trustError?: { message?: string }
  onEnterCredential: () => void
}) {
  if (result.ok && result.hostKey && result.facts) {
    return (
      <div className="space-y-2 rounded-xl border border-success/30 bg-success/10 p-3.5 text-xs">
        <div className="flex items-center gap-2 font-semibold text-success">
          <CheckCircle2 className="size-4 shrink-0" />
          <span>
            Connected in {result.latencyMs} ms · {result.facts.os} {result.facts.osVersion} ·{" "}
            {result.facts.arch}
          </span>
        </div>
        <div className="space-y-1 rounded-lg border bg-background p-2.5 font-mono text-[11px] text-muted-foreground">
          <p className="text-[10px] font-semibold tracking-wider text-foreground uppercase">
            Host key fingerprint ({result.hostKey.algorithm})
          </p>
          <p className="break-all text-foreground">{result.hostKey.fingerprint}</p>
        </div>
        {result.hostKeyChanged && (
          <div className="space-y-1 rounded-lg border border-warning/30 bg-warning/10 p-2.5 text-[11px] text-warning">
            <p className="flex items-center gap-1.5 font-semibold">
              <AlertTriangle className="size-3.5 shrink-0" />
              Host key changed
            </p>
            <p className="font-mono break-all">Pinned: {pinnedFingerprint}</p>
            <p className="leading-relaxed">{result.message} Trusting it replaces the pinned key.</p>
          </div>
        )}
        {trustControl}
        <FieldError errors={[trustError]} />
      </div>
    )
  }

  return (
    <div
      role="alert"
      className="space-y-1 rounded-xl border border-destructive/30 bg-destructive/10 p-3.5 text-xs text-destructive"
    >
      <div className="flex items-center gap-2 font-semibold">
        <AlertTriangle className="size-4 shrink-0" />
        <span>Connection failed: {failureLabel[result.failure ?? ""] ?? result.failure}</span>
      </div>
      <p className="text-[11px] leading-relaxed opacity-90">{result.message}</p>
      {result.failure === "host_key_changed" && (
        <div className="mt-2 space-y-1 rounded-md bg-background p-2 font-mono text-[10px]">
          <p>Pinned: {pinnedFingerprint}</p>
          <p>Presented: {result.hostKey?.fingerprint}</p>
          <p className="pt-1 font-sans">
            The remote host key differs from the pinned key. This may indicate a man-in-the-middle
            attack or a re-installed server. The saved credential was not sent.
          </p>
          <Button
            type="button"
            variant="outline"
            size="xs"
            className="mt-1 font-sans"
            onClick={onEnterCredential}
          >
            Enter the credential to review the new key
          </Button>
        </div>
      )}
    </div>
  )
}
