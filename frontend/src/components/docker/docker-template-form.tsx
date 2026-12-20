import { useState } from "react"

import type { DockerHost, DockerResourceLimits, DockerTemplate } from "@/@types/models"
import { DockerEnvironmentField } from "@/components/docker/docker-environment-field"
import { DockerVariableGroupField } from "@/components/docker/docker-variable-group-field"
import { ResourceLimitsFields } from "@/components/docker/resource-limits-fields"
import { TemplateInputsForm } from "@/components/docker/template-inputs-form"
import { TemplatePicker } from "@/components/docker/template-picker"
import { Button } from "@/components/ui/button"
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
import { useGetSecretList } from "@/hooks/api/use-secret"
import { useGetVariableGroupList } from "@/hooks/api/use-variable-group"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { limitsForm, limitsProblems, parseLimits, type LimitsForm } from "@/lib/docker-limits"
import {
  keepResolvedReferences,
  templateDefaults,
  templateProblems,
  type TemplateValues,
} from "@/lib/docker-template"
import { getErrorCode, getErrorDetails, getErrorMessage } from "@/lib/api-response"
import { defaultGroupId, resolvedSecrets, dockerGroupBinding } from "@/lib/variable-group"

const NAME_MAX = 63
const DNS_LABEL = /^[a-z0-9]([a-z0-9-]*[a-z0-9])?$/
const NAME_TAKEN = "DOCKER_APP_NAME_TAKEN"
const ENVIRONMENT_ERRORS = ["ENVIRONMENT_NOT_ALLOWED", "ENVIRONMENT_NOT_FOUND"]

export type DockerTemplateFormValues = {
  dockerHostId: string
  name: string
  template: string
  inputs: TemplateValues
  secretInputs: TemplateValues
  variableGroupIds: string[]
  limits: DockerResourceLimits
  /** null = none. */
  environmentId: string | null
}

/** A new Docker application from a template: target, name, then the template's own form. */
export function DockerTemplateForm({
  hosts,
  templates,
  initialHostId,
  initialTemplate,
  isPending,
  onSave,
}: {
  hosts: DockerHost[]
  templates: DockerTemplate[]
  initialHostId?: string
  /** The template picked first (its `name`); the first one when unset or unknown. */
  initialTemplate?: string
  isPending: boolean
  /** `plan`: start a plan right after creating. Throws the Api error to show it on the form. */
  onSave: (values: DockerTemplateFormValues, plan: boolean) => Promise<void>
}) {
  const workspaceId = useWorkspaceId()
  const { data: groups } = useGetVariableGroupList(workspaceId)
  const { data: allSecrets } = useGetSecretList(workspaceId)
  const first = templates.find((t) => t.name === initialTemplate) ?? templates[0]
  const [template, setTemplate] = useState<DockerTemplate | undefined>(first)
  const [hostId, setHostId] = useState(initialHostId ?? "")
  const [name, setName] = useState(first?.name ?? "")
  const [values, setValues] = useState<TemplateValues>(() => (first ? templateDefaults(first) : {}))
  const [secrets, setSecrets] = useState<TemplateValues>({})
  const [groupIds, setGroupIds] = useState<string[]>(
    workspaceId ? [defaultGroupId(workspaceId)] : []
  )
  const [problems, setProblems] = useState<Record<string, string>>({})
  const [environmentId, setEnvironmentId] = useState("")
  /** The user picked an environment: the host's rules stop pre-filling it. */
  const [environmentPicked, setEnvironmentPicked] = useState(false)
  const [environmentError, setEnvironmentError] = useState<string | null>(null)
  const [limits, setLimits] = useState<LimitsForm>(() => limitsForm(null))
  const [limitProblems, setLimitProblems] = useState<Record<string, string>>({})
  const [nameError, setNameError] = useState<string | null>(null)
  const [hostError, setHostError] = useState<string | null>(null)
  const [apiError, setApiError] = useState<string | null>(null)

  const pick = (next: DockerTemplate) => {
    setTemplate(next)
    setValues(templateDefaults(next))
    setSecrets({})
    setProblems({})
    if (!name || templates.some((t) => t.name === name)) setName(next.name)
  }

  const submit = async (plan: boolean) => {
    if (!template) return
    setApiError(null)
    setProblems({})
    setEnvironmentError(null)
    const badName = !DNS_LABEL.test(name)
      ? "Lowercase letters, digits and '-', starting and ending with a letter or digit."
      : null
    setNameError(badName)
    setHostError(hostId ? null : "Choose a Docker host.")
    const parsed = parseLimits(limits)
    setLimitProblems(parsed.problems ?? {})
    if (badName || !hostId || !parsed.limits) return
    try {
      await onSave(
        {
          dockerHostId: hostId,
          name,
          template: template.name,
          inputs: values,
          secretInputs: secrets,
          variableGroupIds: groupIds,
          limits: parsed.limits,
          environmentId: environmentId || null,
        },
        plan
      )
    } catch (error) {
      const code = getErrorCode(error)
      if (code === NAME_TAKEN) setNameError(getErrorMessage(error))
      else if (code && ENVIRONMENT_ERRORS.includes(code))
        setEnvironmentError(getErrorMessage(error))
      else if (code === "DOCKER_APP_TEMPLATE_INPUT_INVALID")
        setProblems(templateProblems(getErrorDetails(error)))
      else if (Object.keys(limitsProblems(getErrorDetails(error))).length > 0)
        setLimitProblems(limitsProblems(getErrorDetails(error)))
      else setApiError(getErrorMessage(error))
    }
  }

  const hostItems = hosts.map((h) => ({ value: h.id, label: h.name }))

  return (
    <div className="space-y-5">
      {apiError && (
        <div
          role="alert"
          className="rounded-lg border border-destructive/20 bg-destructive/10 p-3 text-xs text-destructive"
        >
          {apiError}
        </div>
      )}

      {template && (
        <fieldset disabled={isPending} className="space-y-4">
          <div className="grid gap-4 sm:grid-cols-2">
            <Field data-invalid={Boolean(hostError)}>
              <FieldLabel>Target Docker host</FieldLabel>
              <Select
                items={hostItems}
                value={hostId || null}
                onValueChange={(v) => setHostId(v ?? "")}
              >
                <SelectTrigger className="w-full" aria-invalid={Boolean(hostError)}>
                  <SelectValue placeholder="Choose a Docker host" />
                </SelectTrigger>
                <SelectContent>
                  {hostItems.map((item) => (
                    <SelectItem key={item.value} value={item.value}>
                      {item.label}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
              {hostError && <FieldError>{hostError}</FieldError>}
            </Field>
            <Field data-invalid={Boolean(nameError)}>
              <FieldLabel htmlFor="docker-template-name">Name</FieldLabel>
              <Input
                id="docker-template-name"
                maxLength={NAME_MAX}
                value={name}
                aria-invalid={Boolean(nameError)}
                onChange={(e) => {
                  setName(e.target.value)
                  setNameError(null)
                }}
              />
              <FieldDescription className="text-xs">
                The compose project name on the host; it never changes.
              </FieldDescription>
              {nameError && <FieldError>{nameError}</FieldError>}
            </Field>
          </div>

          <Field>
            <FieldLabel htmlFor="docker-template-picker">Template</FieldLabel>
            <TemplatePicker
              id="docker-template-picker"
              value={template}
              onChange={pick}
              disabled={isPending}
            />
            <FieldDescription className="text-xs">{template.description}</FieldDescription>
          </Field>

          <TemplateInputsForm
            template={template}
            values={values}
            secrets={secrets}
            onValuesChange={setValues}
            onSecretsChange={setSecrets}
            problems={problems}
            editing={false}
            disabled={isPending}
            workspaceSecrets={resolvedSecrets(allSecrets ?? [], groupIds)}
            variableGroups={
              workspaceId
                ? dockerGroupBinding(groups ?? [], workspaceId, groupIds, (ids) => {
                    setGroupIds(ids)
                    // A reference the new group does not resolve is dropped: empty = generated on create.
                    setSecrets((prev) =>
                      keepResolvedReferences(prev, resolvedSecrets(allSecrets ?? [], ids))
                    )
                  })
                : undefined
            }
          />

          <ResourceLimitsFields
            value={limits}
            onChange={(next) => {
              setLimits(next)
              setLimitProblems({})
            }}
            problems={limitProblems}
            disabled={isPending}
          />

          {workspaceId && (
            <div className="grid gap-4 sm:grid-cols-2">
              <Field>
                <FieldLabel>Variable group</FieldLabel>
                <DockerVariableGroupField
                  groups={groups ?? []}
                  workspaceId={workspaceId}
                  value={groupIds}
                />
              </Field>
              <DockerEnvironmentField
                workspaceId={workspaceId}
                dockerHostId={hostId}
                value={environmentId}
                onChange={(next) => {
                  setEnvironmentId(next)
                  setEnvironmentPicked(true)
                  setEnvironmentError(null)
                }}
                onPrefill={setEnvironmentId}
                prefill={!environmentPicked}
                disabled={isPending}
                error={environmentError}
              />
            </div>
          )}
        </fieldset>
      )}

      <div className="flex justify-end gap-2">
        <Button
          type="button"
          variant="outline"
          disabled={isPending || !template}
          onClick={() => void submit(false)}
        >
          Create
        </Button>
        <Button type="button" disabled={isPending || !template} onClick={() => void submit(true)}>
          {isPending && <Spinner data-icon="inline-start" />}
          Create & plan
        </Button>
      </div>
    </div>
  )
}
