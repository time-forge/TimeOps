import { useState } from "react"
import { useNavigate } from "@tanstack/react-router"
import { isAxiosError } from "axios"
import { AlertTriangle, ListChecks, Play, ScanSearch } from "lucide-react"

import type { ApiErrorResponse } from "@/@types/common"
import type { Profile, ProfileInput, ServerDetail } from "@/@types/models"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Checkbox } from "@/components/ui/checkbox"
import { Dialog, DialogContent, DialogDescription, DialogTitle } from "@/components/ui/dialog"
import { Field, FieldDescription, FieldError, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Spinner } from "@/components/ui/spinner"
import { useGetProfiles, useStartRun } from "@/hooks/api/use-run"
import { getErrorMessage } from "@/lib/api-response"

const INPUT_PREFIX = "inputs."

/** Runs a profile on the server: Plan (dry-run, checks only) or Apply. Opens the run page on success. */
export function ProvisionDialog({
  open,
  onOpenChange,
  workspaceId,
  server,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  workspaceId?: string
  server: ServerDetail
}) {
  const start = useStartRun(workspaceId)
  return (
    <Dialog open={open} onOpenChange={(next) => !start.isPending && onOpenChange(next)}>
      <DialogContent className="flex max-h-[92vh] flex-col gap-0 overflow-hidden p-0 sm:max-w-lg">
        <ProvisionBody server={server} start={start} onClose={() => onOpenChange(false)} />
      </DialogContent>
    </Dialog>
  )
}

const supported = (profile: Profile, server: ServerDetail) =>
  (profile.supportedOs.length === 0 ||
    profile.supportedOs.some((os) => server.os?.toLowerCase().startsWith(os))) &&
  (profile.supportedArch.length === 0 ||
    (server.arch !== null && profile.supportedArch.includes(server.arch)))

function ProvisionBody({
  server,
  start,
  onClose,
}: {
  server: ServerDetail
  start: ReturnType<typeof useStartRun>
  onClose: () => void
}) {
  const navigate = useNavigate()
  const { data: profiles } = useGetProfiles()
  const [profileName, setProfileName] = useState<string | null>(null)
  const [values, setValues] = useState<Record<string, string>>({})
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const [error, setError] = useState<string | null>(null)

  const profile = profiles?.find((p) => p.name === profileName)
  const items = (profiles ?? []).map((p) => ({ value: p.name, label: p.name }))

  const choose = (name: string | null) => {
    setProfileName(name)
    setValues({})
    setFieldErrors({})
    setError(null)
  }

  const submit = (checkMode: boolean) => {
    if (!profile) return
    setError(null)
    setFieldErrors({})
    start.mutate(
      { serverId: server.id, request: { profile: profile.name, inputs: values, checkMode } },
      {
        onSuccess: (run) => {
          onClose()
          void navigate({ to: "/runs/$runId", params: { runId: run.id } })
        },
        onError: (err) => {
          const details = isAxiosError<ApiErrorResponse>(err)
            ? err.response?.data?.error?.details
            : null
          if (details) {
            setFieldErrors(
              Object.fromEntries(
                Object.entries(details).map(([k, v]) => [k.replace(INPUT_PREFIX, ""), v.join(" ")])
              )
            )
          } else {
            setError(getErrorMessage(err))
          }
        },
      }
    )
  }

  return (
    <>
      <div className="flex h-14 shrink-0 items-center gap-2.5 border-b px-6">
        <div className="flex size-8 items-center justify-center rounded-lg border border-primary/20 bg-primary/10 text-primary">
          <ListChecks className="size-4" />
        </div>
        <div>
          <DialogTitle className="text-sm font-semibold">Run a profile</DialogTitle>
          <DialogDescription className="text-[11px]">
            On <span className="font-mono">{server.name}</span> ({server.os ?? "unknown OS"},{" "}
            {server.arch ?? "?"})
          </DialogDescription>
        </div>
      </div>

      <div className="flex-1 space-y-4 overflow-y-auto p-6 text-xs">
        {error && (
          <div
            role="alert"
            className="flex items-start gap-2 rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-destructive"
          >
            <AlertTriangle className="mt-0.5 size-4 shrink-0" />
            <span>{error}</span>
          </div>
        )}

        <Field>
          <FieldLabel>Profile</FieldLabel>
          <Select
            items={items}
            value={profileName}
            onValueChange={(v) => choose(v as string | null)}
          >
            <SelectTrigger className="w-full">
              <SelectValue placeholder="Choose a profile" />
            </SelectTrigger>
            <SelectContent>
              {(profiles ?? []).map((p) => (
                <SelectItem key={p.name} value={p.name} disabled={!supported(p, server)}>
                  {p.name}
                  {!supported(p, server) && (
                    <span className="text-muted-foreground"> · not for this OS</span>
                  )}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </Field>

        {profile && (
          <>
            <div className="space-y-2 rounded-lg border bg-muted/40 p-3">
              <p className="text-muted-foreground">{profile.description}</p>
              <ol className="list-decimal space-y-0.5 pl-4">
                {profile.steps.map((step) => (
                  <li key={step}>{step}</li>
                ))}
              </ol>
              {(profile.supportedOs.length > 0 || profile.supportedArch.length > 0) && (
                <div className="flex flex-wrap gap-1 pt-1">
                  {[...profile.supportedOs, ...profile.supportedArch].map((s) => (
                    <Badge key={s} variant="secondary" className="text-[10px]">
                      {s}
                    </Badge>
                  ))}
                </div>
              )}
            </div>

            {profile.inputs.map((input) => (
              <InputField
                key={input.name}
                input={input}
                value={values[input.name] ?? ""}
                error={fieldErrors[input.name]}
                onChange={(value) => setValues((v) => ({ ...v, [input.name]: value }))}
              />
            ))}
          </>
        )}
      </div>

      <div className="flex shrink-0 items-center justify-between gap-2.5 border-t bg-muted/50 px-6 py-4">
        <span className="text-[11px] text-muted-foreground">
          Plan runs checks only; nothing changes.
        </span>
        <div className="flex gap-2.5">
          <Button
            variant="outline"
            size="lg"
            disabled={!profile || start.isPending}
            onClick={() => submit(true)}
          >
            {start.isPending && start.variables?.request.checkMode ? (
              <Spinner data-icon="inline-start" />
            ) : (
              <ScanSearch data-icon="inline-start" />
            )}
            Plan
          </Button>
          <Button size="lg" disabled={!profile || start.isPending} onClick={() => submit(false)}>
            {start.isPending && !start.variables?.request.checkMode ? (
              <Spinner data-icon="inline-start" />
            ) : (
              <Play data-icon="inline-start" />
            )}
            Apply
          </Button>
        </div>
      </div>
    </>
  )
}

function InputField({
  input,
  value,
  error,
  onChange,
}: {
  input: ProfileInput
  value: string
  error?: string
  onChange: (value: string) => void
}) {
  const id = `input-${input.name}`
  if (input.type === "bool") {
    return (
      <Field orientation="horizontal">
        <Checkbox
          id={id}
          checked={(value || input.default) === "true"}
          onCheckedChange={(c) => onChange(c ? "true" : "false")}
        />
        <FieldLabel htmlFor={id} className="font-mono font-normal">
          {input.name}
        </FieldLabel>
      </Field>
    )
  }
  return (
    <Field data-invalid={Boolean(error)}>
      <FieldLabel htmlFor={id} className="font-mono">
        {input.name}
        {input.required && <span className="text-destructive">*</span>}
        {input.sensitive && (
          <Badge variant="outline" className="text-[10px]">
            sensitive
          </Badge>
        )}
      </FieldLabel>
      <Input
        id={id}
        type={input.sensitive ? "password" : input.type === "int" ? "number" : "text"}
        autoComplete="off"
        className="font-mono"
        placeholder={input.default ?? ""}
        value={value}
        aria-invalid={Boolean(error)}
        onChange={(e) => onChange(e.target.value)}
      />
      {input.description && (
        <FieldDescription className="text-xs">{input.description}</FieldDescription>
      )}
      {error && <FieldError>{error}</FieldError>}
    </Field>
  )
}
