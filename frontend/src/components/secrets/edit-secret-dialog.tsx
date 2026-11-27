import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Link } from "@tanstack/react-router"
import { useForm, useWatch } from "react-hook-form"
import { Info } from "lucide-react"
import { toast } from "sonner"
import { z } from "zod"

import type { SecretApplyItemStatus, SecretApplyResult, WorkspaceSecret } from "@/@types/models"
import { SECRET_DESCRIPTION_MAX } from "@/components/secrets/create-secret-dialog"
import { SecretValueInput } from "@/components/secrets/secret-value-input"
import { ToneBadge, type Tone } from "@/components/shared/status"
import { EnvironmentBadge } from "@/components/environments/environment-badge"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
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
import { useApplySecret, useUpdateSecret } from "@/hooks/api/use-secret"
import { getErrorMessage } from "@/lib/api-response"
import { applyApiErrors } from "@/lib/form-errors"

const schema = z.object({
  // Empty = keep the current value. Not trimmed (byte-exact).
  value: z.string(),
  description: z.string().max(SECRET_DESCRIPTION_MAX),
})
type EditSecretForm = z.infer<typeof schema>
const FIELDS = ["value", "description"] as const

const STATUS_TONE: Record<SecretApplyItemStatus, Tone> = {
  started: "info",
  pending: "muted",
  skipped: "warning",
}

/**
 * Set a new value (and/or the description). With a new value, the applications using the secret are listed with a
 * checkbox each; "Save and apply" (the default) re-runs their last successful apply with the new value, one application
 * per cluster at a time. Afterwards each application shows its run or why it was skipped.
 */
export function EditSecretDialog({
  secret,
  onOpenChange,
  workspaceId,
}: {
  secret: WorkspaceSecret | null
  onOpenChange: (open: boolean) => void
  workspaceId?: string
}) {
  return (
    <Dialog open={secret !== null} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-xl">
        {/* Mounted per secret: the form starts from its description and an empty value. */}
        {secret && (
          <EditSecretBody
            key={secret.id}
            secret={secret}
            workspaceId={workspaceId}
            close={() => onOpenChange(false)}
          />
        )}
      </DialogContent>
    </Dialog>
  )
}

function EditSecretBody({
  secret,
  workspaceId,
  close,
}: {
  secret: WorkspaceSecret
  workspaceId?: string
  close: () => void
}) {
  const update = useUpdateSecret(workspaceId, { meta: { skipErrorToast: true } })
  const apply = useApplySecret(workspaceId)
  const [apiError, setApiError] = useState<string | null>(null)
  const [selected, setSelected] = useState<Set<string>>(
    // Protected environments are opt-in: choosing one here is the confirmation its apply asks for.
    () => new Set(secret.usedBy.filter((u) => !u.environment?.protected).map((u) => u.appId))
  )
  const [results, setResults] = useState<SecretApplyResult[] | null>(null)
  const form = useForm<EditSecretForm>({
    resolver: zodResolver(schema),
    defaultValues: { value: "", description: secret.description ?? "" },
  })
  const { errors } = form.formState
  const value = useWatch({ control: form.control, name: "value" })
  const newValue = value.length > 0
  const pending = update.isPending || apply.isPending

  const toggle = (appId: string, checked: boolean) =>
    setSelected((prev) => {
      const next = new Set(prev)
      if (checked) next.add(appId)
      else next.delete(appId)
      return next
    })

  const save = (applyAfter: boolean) =>
    form.handleSubmit(async (values) => {
      setApiError(null)
      try {
        await update.mutateAsync({
          secretId: secret.id,
          request: {
            value: values.value === "" ? null : values.value,
            description: values.description.trim() || null,
          },
        })
      } catch (error) {
        setApiError(applyApiErrors(error, FIELDS, form.setError))
        return
      }
      const appIds = secret.usedBy.map((u) => u.appId).filter((id) => selected.has(id))
      if (!applyAfter || !newValue || appIds.length === 0) {
        toast.success(`Secret ${secret.name} saved`)
        close()
        return
      }
      try {
        setResults(await apply.mutateAsync({ secretId: secret.id, request: { appIds } }))
      } catch (error) {
        setApiError(`Saved, but the applications were not applied: ${getErrorMessage(error)}`)
      }
    })

  if (results) {
    return (
      <>
        <DialogHeader>
          <DialogTitle>Applying {secret.name}</DialogTitle>
          <DialogDescription>
            Each application re-runs its last successful apply with the new value. Applications on
            the same cluster apply one after another.
          </DialogDescription>
        </DialogHeader>
        <ul className="divide-y rounded-lg border text-xs">
          {results.map((r) => (
            <li key={r.appId} className="flex items-start justify-between gap-3 p-3">
              <div className="min-w-0 space-y-0.5">
                <div className="font-semibold">{r.appName ?? r.appId}</div>
                {r.reason && <div className="text-subtle-foreground">{r.reason}</div>}
                {r.status === "pending" && (
                  <div className="text-muted-foreground">
                    Starts when the current run on its cluster ends.
                  </div>
                )}
              </div>
              <div className="flex shrink-0 items-center gap-2">
                <ToneBadge tone={STATUS_TONE[r.status]}>{r.status}</ToneBadge>
                {r.runId && (
                  <Link
                    to="/application-runs/$runId"
                    params={{ runId: r.runId }}
                    className="text-info hover:underline"
                    onClick={close}
                  >
                    View run
                  </Link>
                )}
              </div>
            </li>
          ))}
        </ul>
        <DialogFooter>
          <Button onClick={close}>Done</Button>
        </DialogFooter>
      </>
    )
  }

  return (
    <>
      <DialogHeader>
        <DialogTitle>
          Edit <span className="font-mono">{secret.name}</span>
        </DialogTitle>
        <DialogDescription>
          Version {secret.version}. The current value is never shown; enter a new one to replace it.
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
      <form onSubmit={save(true)} noValidate>
        <FieldSet disabled={pending}>
          <FieldGroup className="gap-4">
            <Field data-invalid={Boolean(errors.value)}>
              <FieldLabel htmlFor="secret-new-value">New value</FieldLabel>
              <SecretValueInput
                id="secret-new-value"
                placeholder="Leave empty to keep the current value"
                aria-invalid={Boolean(errors.value)}
                {...form.register("value")}
              />
              <FieldError errors={[errors.value]} />
            </Field>
            <Field data-invalid={Boolean(errors.description)}>
              <FieldLabel htmlFor="secret-edit-description">Description</FieldLabel>
              <Input
                id="secret-edit-description"
                maxLength={SECRET_DESCRIPTION_MAX}
                {...form.register("description")}
              />
              <FieldError errors={[errors.description]} />
            </Field>

            {newValue && secret.usedBy.length > 0 && (
              <Field>
                <FieldLabel>Apply to</FieldLabel>
                <ul className="divide-y rounded-lg border">
                  {secret.usedBy.map((u) => (
                    <li key={u.appId} className="flex items-center gap-3 px-3 py-2 text-xs">
                      <Checkbox
                        id={`apply-${u.appId}`}
                        checked={selected.has(u.appId)}
                        onCheckedChange={(checked) => toggle(u.appId, Boolean(checked))}
                      />
                      <label htmlFor={`apply-${u.appId}`} className="flex-1 cursor-pointer">
                        <span className="font-semibold">{u.appName}</span>
                        {u.clusterName && (
                          <span className="text-muted-foreground"> · {u.clusterName}</span>
                        )}
                      </label>
                      {u.environment && <EnvironmentBadge environment={u.environment} />}
                      <span className="text-muted-foreground">
                        {u.appliedVersion ? `runs v${u.appliedVersion}` : "not applied with it"}
                      </span>
                    </li>
                  ))}
                </ul>
                <FieldDescription className="text-xs">
                  Re-runs each selected application's last successful apply with the new value
                  (edits of the application that were never applied are not shipped). Pods that read
                  the value restart.
                </FieldDescription>
              </Field>
            )}

            {newValue && (
              <div className="flex gap-2 rounded-lg border border-info/30 bg-info/10 p-3 text-xs text-info">
                <Info className="mt-0.5 size-3.5 shrink-0" />
                <p>
                  Database passwords: most database charts set the password only on the first
                  install, so a new value here does not change the password inside the database.
                  Change it in the database first, then save it here and apply its applications.
                </p>
              </div>
            )}
          </FieldGroup>
        </FieldSet>
        <DialogFooter className="mt-5">
          <Button type="button" variant="outline" onClick={close} disabled={pending}>
            Cancel
          </Button>
          {newValue && secret.usedBy.length > 0 && selected.size > 0 ? (
            <>
              <Button type="button" variant="outline" disabled={pending} onClick={save(false)}>
                Only save
              </Button>
              <Button type="submit" disabled={pending}>
                {pending && <Spinner data-icon="inline-start" />}
                Save and apply ({selected.size})
              </Button>
            </>
          ) : (
            <Button type="submit" disabled={pending}>
              {pending && <Spinner data-icon="inline-start" />}
              Save
            </Button>
          )}
        </DialogFooter>
      </form>
    </>
  )
}
