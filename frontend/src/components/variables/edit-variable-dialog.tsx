import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Link } from "@tanstack/react-router"
import { useForm, useWatch } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import type { SecretApplyItemStatus, SecretApplyResult, WorkspaceVariable } from "@/@types/models"
import { SECRET_DESCRIPTION_MAX } from "@/components/secrets/create-secret-dialog"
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
import { VariableUsageName } from "@/components/variables/variable-usage-name"
import { VariableValueInput } from "@/components/variables/variable-value-input"
import { useApplyVariable, useUpdateVariable } from "@/hooks/api/use-variable"
import { getErrorMessage } from "@/lib/api-response"
import { applyApiErrors } from "@/lib/form-errors"
import { cn } from "@/lib/utils"
import { variableValueProblem } from "@/lib/variable-name"

const schema = z.object({
  // Not trimmed: stored byte for byte.
  value: z.string().superRefine((v, ctx) => {
    const problem = variableValueProblem(v)
    if (problem) ctx.addIssue({ code: "custom", message: problem })
  }),
  description: z.string().max(SECRET_DESCRIPTION_MAX),
})
type EditVariableForm = z.infer<typeof schema>
const FIELDS = ["value", "description"] as const

const STATUS_TONE: Record<SecretApplyItemStatus, Tone> = {
  started: "info",
  pending: "muted",
  skipped: "warning",
}

/**
 * Change the value and/or the description. With a new value, the applications using the variable are listed: the
 * Kubernetes ones with a checkbox ("Save and apply", the default, re-runs their last successful apply, one application per
 * cluster at a time), the Docker ones with a link to the page they are applied from. Afterwards each application shows its
 * run or why it was skipped.
 */
export function EditVariableDialog({
  variable,
  onOpenChange,
  workspaceId,
}: {
  variable: WorkspaceVariable | null
  onOpenChange: (open: boolean) => void
  workspaceId?: string
}) {
  return (
    <Dialog open={variable !== null} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-xl">
        {/* Mounted per variable: the form starts from its value and description. */}
        {variable && (
          <EditVariableBody
            key={variable.id}
            variable={variable}
            workspaceId={workspaceId}
            close={() => onOpenChange(false)}
          />
        )}
      </DialogContent>
    </Dialog>
  )
}

function EditVariableBody({
  variable,
  workspaceId,
  close,
}: {
  variable: WorkspaceVariable
  workspaceId?: string
  close: () => void
}) {
  const update = useUpdateVariable(workspaceId, { meta: { skipErrorToast: true } })
  const apply = useApplyVariable(workspaceId)
  const [apiError, setApiError] = useState<string | null>(null)
  const applicable = variable.usedBy.filter((u) => u.runtime === "cluster")
  const [selected, setSelected] = useState<Set<string>>(
    // Protected environments are opt-in: choosing one here is the confirmation its apply asks for.
    () => new Set(applicable.filter((u) => !u.environment?.protected).map((u) => u.appId))
  )
  const [results, setResults] = useState<SecretApplyResult[] | null>(null)
  const form = useForm<EditVariableForm>({
    resolver: zodResolver(schema),
    defaultValues: { value: variable.value, description: variable.description ?? "" },
  })
  const { errors } = form.formState
  const value = useWatch({ control: form.control, name: "value" })
  const newValue = value !== variable.value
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
          variableId: variable.id,
          request: {
            value: values.value === variable.value ? null : values.value,
            description: values.description.trim() || null,
          },
        })
      } catch (error) {
        setApiError(applyApiErrors(error, FIELDS, form.setError))
        return
      }
      const appIds = applicable.map((u) => u.appId).filter((id) => selected.has(id))
      if (!applyAfter || !newValue || appIds.length === 0) {
        toast.success(`Variable ${variable.name} saved`)
        close()
        return
      }
      try {
        setResults(await apply.mutateAsync({ variableId: variable.id, request: { appIds } }))
      } catch (error) {
        setApiError(`Saved, but the applications were not applied: ${getErrorMessage(error)}`)
      }
    })

  if (results) {
    return (
      <>
        <DialogHeader>
          <DialogTitle>Applying {variable.name}</DialogTitle>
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
          Edit <span className="font-mono">{variable.name}</span>
        </DialogTitle>
        <DialogDescription>Not secret: everyone in the workspace sees the value.</DialogDescription>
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
              <FieldLabel htmlFor="variable-edit-value">Value</FieldLabel>
              <VariableValueInput
                id="variable-edit-value"
                aria-invalid={Boolean(errors.value)}
                {...form.register("value")}
              />
              <FieldError errors={[errors.value]} />
            </Field>
            <Field data-invalid={Boolean(errors.description)}>
              <FieldLabel htmlFor="variable-edit-description">Description</FieldLabel>
              <Input
                id="variable-edit-description"
                maxLength={SECRET_DESCRIPTION_MAX}
                {...form.register("description")}
              />
              <FieldError errors={[errors.description]} />
            </Field>

            {newValue && variable.usedBy.length > 0 && (
              <Field>
                <FieldLabel>Apply to</FieldLabel>
                <ul className="divide-y rounded-lg border">
                  {variable.usedBy.map((u) => (
                    <li key={u.appId} className="flex items-center gap-3 px-3 py-2 text-xs">
                      {u.runtime === "cluster" && (
                        <Checkbox
                          id={`apply-${u.appId}`}
                          checked={selected.has(u.appId)}
                          onCheckedChange={(checked) => toggle(u.appId, Boolean(checked))}
                        />
                      )}
                      <label
                        htmlFor={u.runtime === "cluster" ? `apply-${u.appId}` : undefined}
                        className={cn(
                          "min-w-0 flex-1",
                          u.runtime === "cluster" && "cursor-pointer"
                        )}
                      >
                        <VariableUsageName usage={u} link={u.runtime === "docker"} />
                        {u.location && (
                          <span className="text-muted-foreground"> · {u.location}</span>
                        )}
                      </label>
                      {u.environment && <EnvironmentBadge environment={u.environment} />}
                      <span className="text-muted-foreground">
                        {u.runtime === "docker"
                          ? "apply it from its page"
                          : u.appliedValue === null
                            ? "not applied with it"
                            : u.appliedValue === value
                              ? "runs this value"
                              : "runs another value"}
                      </span>
                    </li>
                  ))}
                </ul>
                <FieldDescription className="text-xs">
                  Re-runs each selected Kubernetes application's last successful apply with the new
                  value (edits of the application that were never applied are not shipped). Pods
                  that read the value restart.
                </FieldDescription>
              </Field>
            )}
          </FieldGroup>
        </FieldSet>
        <DialogFooter className="mt-5">
          <Button type="button" variant="outline" onClick={close} disabled={pending}>
            Cancel
          </Button>
          {newValue && selected.size > 0 ? (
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
