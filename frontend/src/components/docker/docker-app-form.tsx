import { zodResolver } from "@hookform/resolvers/zod"
import { useRef, useState } from "react"
import type { EditorView } from "@uiw/react-codemirror"
import { Controller, useForm, useWatch } from "react-hook-form"
import { z } from "zod"

import type { DockerHost } from "@/@types/models"
import { SecretPicker } from "@/components/apps/secret-picker"
import { VariablePicker } from "@/components/apps/variable-picker"
import { DockerEnvironmentField } from "@/components/docker/docker-environment-field"
import { DockerVariableGroupField } from "@/components/docker/docker-variable-group-field"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { Button } from "@/components/ui/button"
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
import { useGetSecretList } from "@/hooks/api/use-secret"
import { useGetVariableList } from "@/hooks/api/use-variable"
import { useGetVariableGroupList } from "@/hooks/api/use-variable-group"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { applyApiErrors } from "@/lib/form-errors"
import { defaultGroupId, resolvedSecrets, dockerGroupBinding } from "@/lib/variable-group"

const NAME_MAX = 63
const TIMEOUT_MIN = 30
const TIMEOUT_MAX = 3600
export const DEFAULT_TIMEOUT = 300
const DNS_LABEL = /^[a-z0-9]([a-z0-9-]*[a-z0-9])?$/

export const COMPOSE_EXAMPLE = `services:
  web:
    image: nginx:1.27
    ports:
      - "8080:80"
    restart: unless-stopped
`

const schema = z.object({
  dockerHostId: z.string().min(1, "Choose a Docker host."),
  name: z
    .string()
    .min(1, "Enter a name.")
    .max(NAME_MAX)
    .regex(
      DNS_LABEL,
      "Lowercase letters, digits and '-', starting and ending with a letter or digit."
    ),
  timeoutSeconds: z.coerce.number().int().min(TIMEOUT_MIN).max(TIMEOUT_MAX),
  compose: z.string().trim().min(1, "Paste a compose file."),
  variableGroupIds: z.array(z.string()).min(1),
  /** "" = none. */
  environmentId: z.string(),
})
export type DockerAppFormValues = z.infer<typeof schema>
const FIELDS = [
  "dockerHostId",
  "name",
  "timeoutSeconds",
  "compose",
  "variableGroupIds",
  "environmentId",
] as const

/** Create form of a Docker application: target, compose project name, compose file. */
export function DockerAppForm({
  hosts,
  initialHostId,
  isPending,
  onSave,
}: {
  hosts: DockerHost[]
  initialHostId?: string
  isPending: boolean
  /** `plan`: start a plan right after creating. Throws the Api error to show it on the form. */
  onSave: (values: DockerAppFormValues, plan: boolean) => Promise<void>
}) {
  const [apiError, setApiError] = useState<string | null>(null)
  const workspaceId = useWorkspaceId()
  const { data: allSecrets } = useGetSecretList(workspaceId)
  const { data: allVariables } = useGetVariableList(workspaceId)
  const { data: groups } = useGetVariableGroupList(workspaceId)
  const editor = useRef<EditorView | null>(null)
  /** The user picked an environment: the host's rules stop pre-filling it. */
  const [environmentPicked, setEnvironmentPicked] = useState(false)
  /** Inserts a reference at the cursor of the compose editor, replacing a selection. */
  const insert = (text: string) => {
    const view = editor.current
    if (!view) return
    view.dispatch(view.state.replaceSelection(text))
    view.focus()
  }
  const form = useForm<z.input<typeof schema>, unknown, DockerAppFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      dockerHostId: initialHostId ?? "",
      variableGroupIds: workspaceId ? [defaultGroupId(workspaceId)] : [],
      name: "",
      timeoutSeconds: DEFAULT_TIMEOUT,
      compose: COMPOSE_EXAMPLE,
      environmentId: "",
    },
  })
  const { errors } = form.formState
  const groupIds = useWatch({ control: form.control, name: "variableGroupIds" })
  const hostId = useWatch({ control: form.control, name: "dockerHostId" })
  /** What the compose file can reference: one secret per name, from the last attached group holding it. */
  const secrets = resolvedSecrets(allSecrets ?? [], groupIds)
  const variables = resolvedSecrets(allVariables ?? [], groupIds)
  const items = hosts.map((h) => ({ value: h.id, label: h.name }))

  const submit = (plan: boolean) =>
    form.handleSubmit(async (values) => {
      setApiError(null)
      try {
        await onSave(values, plan)
      } catch (error) {
        setApiError(
          applyApiErrors(error, FIELDS, form.setError, {
            codeFields: {
              DOCKER_APP_NAME_TAKEN: "name",
              DOCKER_HOST_NOT_FOUND: "dockerHostId",
              DOCKER_APP_SECRET_UNKNOWN: "compose",
              DOCKER_APP_VARIABLE_GROUP_UNKNOWN: "variableGroupIds",
              DOCKER_APP_VARIABLE_GROUP_SCOPED: "variableGroupIds",
              ENVIRONMENT_NOT_ALLOWED: "environmentId",
              ENVIRONMENT_NOT_FOUND: "environmentId",
            },
          })
        )
      }
    })

  return (
    <form onSubmit={submit(true)} noValidate className="space-y-4">
      {apiError && (
        <div
          role="alert"
          className="rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {apiError}
        </div>
      )}
      <FieldSet disabled={isPending}>
        <FieldGroup className="gap-4">
          <div className="grid gap-4 sm:grid-cols-3">
            <Field data-invalid={Boolean(errors.dockerHostId)}>
              <FieldLabel>Docker host</FieldLabel>
              <Controller
                control={form.control}
                name="dockerHostId"
                render={({ field }) => (
                  <Select
                    items={items}
                    value={field.value || null}
                    onValueChange={(v) => field.onChange(v ?? "")}
                  >
                    <SelectTrigger className="w-full" aria-invalid={Boolean(errors.dockerHostId)}>
                      <SelectValue placeholder="Choose a Docker host" />
                    </SelectTrigger>
                    <SelectContent>
                      {items.map((item) => (
                        <SelectItem key={item.value} value={item.value}>
                          {item.label}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                )}
              />
              <FieldError errors={[errors.dockerHostId]} />
            </Field>
            <Field data-invalid={Boolean(errors.name)}>
              <FieldLabel htmlFor="docker-app-name">Name</FieldLabel>
              <Input
                id="docker-app-name"
                maxLength={NAME_MAX}
                placeholder="shop"
                aria-invalid={Boolean(errors.name)}
                {...form.register("name")}
              />
              <FieldDescription className="text-xs">
                The compose project name; it never changes.
              </FieldDescription>
              <FieldError errors={[errors.name]} />
            </Field>
            <Field data-invalid={Boolean(errors.timeoutSeconds)}>
              <FieldLabel htmlFor="docker-app-timeout">Start timeout (seconds)</FieldLabel>
              <Input
                id="docker-app-timeout"
                type="number"
                min={TIMEOUT_MIN}
                max={TIMEOUT_MAX}
                aria-invalid={Boolean(errors.timeoutSeconds)}
                {...form.register("timeoutSeconds")}
              />
              <FieldDescription className="text-xs">
                How long an apply waits for the services.
              </FieldDescription>
              <FieldError errors={[errors.timeoutSeconds]} />
            </Field>
          </div>
          {workspaceId && (
            <div className="grid gap-4 sm:grid-cols-2">
              <Field data-invalid={Boolean(errors.variableGroupIds)}>
                <FieldLabel>Variable group</FieldLabel>
                <DockerVariableGroupField
                  groups={groups ?? []}
                  workspaceId={workspaceId}
                  value={groupIds}
                  onChange={(ids) =>
                    form.setValue("variableGroupIds", ids, {
                      shouldDirty: true,
                      shouldValidate: true,
                    })
                  }
                  disabled={isPending}
                />
                <FieldError errors={[errors.variableGroupIds]} />
              </Field>
              <Controller
                control={form.control}
                name="environmentId"
                render={({ field }) => (
                  <DockerEnvironmentField
                    workspaceId={workspaceId}
                    dockerHostId={hostId}
                    value={field.value}
                    onChange={(next) => {
                      field.onChange(next)
                      setEnvironmentPicked(true)
                    }}
                    onPrefill={field.onChange}
                    prefill={!environmentPicked}
                    disabled={isPending}
                    error={errors.environmentId?.message}
                  />
                )}
              />
            </div>
          )}
          <Field data-invalid={Boolean(errors.compose)}>
            <div className="flex items-end justify-between gap-2">
              <FieldLabel>Compose file</FieldLabel>
              <div className="flex gap-2">
                <VariablePicker variables={variables} onInsert={insert} disabled={isPending} />
                <SecretPicker
                  secrets={secrets}
                  onInsert={insert}
                  disabled={isPending}
                  groups={
                    workspaceId
                      ? dockerGroupBinding(groups ?? [], workspaceId, groupIds, (ids) =>
                          form.setValue("variableGroupIds", ids, {
                            shouldDirty: true,
                            shouldValidate: true,
                          })
                        )
                      : undefined
                  }
                />
              </div>
            </div>
            <div className="h-96 overflow-hidden rounded-lg border">
              <Controller
                control={form.control}
                name="compose"
                render={({ field }) => (
                  <YamlEditor
                    value={field.value}
                    onChange={field.onChange}
                    onCreateEditor={(view) => (editor.current = view)}
                  />
                )}
              />
            </div>
            <FieldDescription className="text-xs">
              Stored encrypted. Relative paths and bind mounts resolve in{" "}
              <span className="font-mono">~/.timeops/docker/&lt;name&gt;</span> on the host.
            </FieldDescription>
            <FieldError errors={[errors.compose]} />
          </Field>
        </FieldGroup>
      </FieldSet>
      <div className="flex justify-end gap-2">
        <Button
          type="button"
          variant="outline"
          disabled={isPending}
          onClick={() => void submit(false)()}
        >
          Create
        </Button>
        <Button type="submit" disabled={isPending}>
          {isPending && <Spinner data-icon="inline-start" />}
          Create & plan
        </Button>
      </div>
    </form>
  )
}
