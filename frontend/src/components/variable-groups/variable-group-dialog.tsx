import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Controller, useFieldArray, useForm } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import type { VariableGroup } from "@/@types/models"
import { IconButton } from "@/components/shared/icon-button"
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
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useGetEnvironmentList } from "@/hooks/api/use-environment"
import { NO_ENVIRONMENT } from "@/lib/environment"
import { useCreateVariableGroup, useUpdateVariableGroup } from "@/hooks/api/use-variable-group"
import { applyApiErrors } from "@/lib/form-errors"
import {
  ANY_CLUSTER,
  VARIABLE_GROUP_DESCRIPTION_MAX,
  VARIABLE_GROUP_NAME,
  VARIABLE_GROUP_NAME_MAX,
  VARIABLE_GROUP_NAME_MESSAGE,
  VARIABLE_GROUP_MAX_SCOPES,
  NAMESPACE_PATTERN,
  NAMESPACE_PATTERN_MESSAGE,
} from "@/lib/variable-group"

const schema = z.object({
  name: z
    .string()
    .trim()
    .max(VARIABLE_GROUP_NAME_MAX)
    .regex(VARIABLE_GROUP_NAME, VARIABLE_GROUP_NAME_MESSAGE),
  description: z.string().max(VARIABLE_GROUP_DESCRIPTION_MAX),
  scopes: z
    .array(
      z.object({
        clusterId: z.string(),
        namespacePattern: z.string().trim().regex(NAMESPACE_PATTERN, NAMESPACE_PATTERN_MESSAGE),
        environmentId: z.string(),
      })
    )
    .max(VARIABLE_GROUP_MAX_SCOPES),
})
type GroupForm = z.infer<typeof schema>
const FIELDS = ["name", "description", "scopes"] as const

/**
 * Create a variable group, or change an existing one's description and scopes (the name never changes: manifests will
 * reference it). No scope = usable anywhere.
 */
export function VariableGroupDialog({
  open,
  group,
  onOpenChange,
  workspaceId,
}: {
  open: boolean
  /** Null = create. */
  group: VariableGroup | null
  onOpenChange: (open: boolean) => void
  workspaceId?: string
}) {
  const create = useCreateVariableGroup(workspaceId, { meta: { skipErrorToast: true } })
  const update = useUpdateVariableGroup(workspaceId, { meta: { skipErrorToast: true } })
  const { data: clusters } = useGetClusterList(workspaceId)
  const { data: environments } = useGetEnvironmentList(workspaceId)
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<GroupForm>({
    resolver: zodResolver(schema),
    // The sheet remounts the dialog (key) for each group, so the defaults are the group's.
    defaultValues: {
      name: group?.name ?? "",
      description: group?.description ?? "",
      scopes: (group?.scopes ?? []).map((s) => ({
        clusterId: s.clusterId ?? ANY_CLUSTER,
        namespacePattern: s.namespacePattern,
        environmentId: s.environmentId ?? NO_ENVIRONMENT,
      })),
    },
  })
  const scopes = useFieldArray({ control: form.control, name: "scopes" })
  const { errors } = form.formState
  const pending = create.isPending || update.isPending
  const clusterItems = [
    { value: ANY_CLUSTER, label: "Any cluster" },
    ...(clusters ?? []).map((c) => ({ value: c.id, label: c.name })),
  ]
  const environmentItems = [
    { value: NO_ENVIRONMENT, label: "Any environment" },
    ...(environments ?? []).map((e) => ({ value: e.id, label: e.name })),
  ]

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    const body = {
      description: values.description.trim() || null,
      scopes: values.scopes.map((s) => ({
        clusterId: s.clusterId === ANY_CLUSTER ? null : s.clusterId,
        namespacePattern: s.namespacePattern,
        environmentId: s.environmentId === NO_ENVIRONMENT ? null : s.environmentId,
      })),
    }
    const onError = (error: unknown) =>
      setApiError(
        applyApiErrors(error, FIELDS, form.setError, {
          codeFields: { VARIABLE_GROUP_NAME_TAKEN: "name", ENVIRONMENT_NOT_FOUND: "scopes" },
        })
      )
    if (group) {
      update.mutate(
        { groupId: group.id, request: body },
        {
          onSuccess: (saved) => {
            toast.success(`Group ${saved.name} saved`)
            onOpenChange(false)
          },
          onError,
        }
      )
    } else {
      create.mutate(
        { name: values.name, ...body },
        {
          onSuccess: (saved) => {
            toast.success(`Group ${saved.name} created`)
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
          <DialogTitle>{group ? `Edit group ${group.name}` : "New variable group"}</DialogTitle>
          <DialogDescription>
            Variables and secrets that belong together, usually one group per environment (dev,
            staging, production). A name can hold a different value in each group, so applications
            keep the same references and only attach another group.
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
                <FieldLabel htmlFor="group-name">Name</FieldLabel>
                <Input
                  id="group-name"
                  placeholder="production"
                  autoComplete="off"
                  spellCheck={false}
                  readOnly={Boolean(group)}
                  aria-invalid={Boolean(errors.name)}
                  {...form.register("name")}
                />
                <FieldDescription className="text-xs">
                  {group
                    ? "The name never changes."
                    : "Lowercase letters, digits and '-'. Cannot be changed later."}
                </FieldDescription>
                <FieldError errors={[errors.name]} />
              </Field>
              <Field data-invalid={Boolean(errors.description)}>
                <FieldLabel htmlFor="group-description">Description (optional)</FieldLabel>
                <Input
                  id="group-description"
                  maxLength={VARIABLE_GROUP_DESCRIPTION_MAX}
                  placeholder="Values for the production environment"
                  {...form.register("description")}
                />
                <FieldError errors={[errors.description]} />
              </Field>
              <Field>
                <div className="flex items-end justify-between gap-2">
                  <FieldLabel>Where it can be used</FieldLabel>
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    disabled={scopes.fields.length >= VARIABLE_GROUP_MAX_SCOPES}
                    onClick={() =>
                      scopes.append({
                        clusterId: ANY_CLUSTER,
                        namespacePattern: "*",
                        environmentId: NO_ENVIRONMENT,
                      })
                    }
                  >
                    <Icon name="add" data-icon="inline-start" />
                    Add scope
                  </Button>
                </div>
                <FieldDescription className="text-xs">
                  {scopes.fields.length === 0
                    ? "No scope: any application may attach this group."
                    : "An application may attach this group when its cluster, namespace and environment match one scope. '*' matches anything (*-prd, team-*)."}
                </FieldDescription>
                <div className="space-y-2">
                  {scopes.fields.map((field, index) => (
                    <div key={field.id} className="flex flex-wrap items-start gap-2 sm:flex-nowrap">
                      <Controller
                        control={form.control}
                        name={`scopes.${index}.clusterId`}
                        render={({ field: cluster }) => (
                          <Select
                            items={clusterItems}
                            value={cluster.value}
                            onValueChange={(v) => v && cluster.onChange(v)}
                          >
                            <SelectTrigger className="w-36" aria-label="Cluster">
                              <SelectValue />
                            </SelectTrigger>
                            <SelectContent>
                              {clusterItems.map((c) => (
                                <SelectItem key={c.value} value={c.value}>
                                  {c.label}
                                </SelectItem>
                              ))}
                            </SelectContent>
                          </Select>
                        )}
                      />
                      <Controller
                        control={form.control}
                        name={`scopes.${index}.environmentId`}
                        render={({ field: environment }) => (
                          <Select
                            items={environmentItems}
                            value={environment.value}
                            onValueChange={(v) => v && environment.onChange(v)}
                          >
                            <SelectTrigger className="w-36" aria-label="Environment">
                              <SelectValue />
                            </SelectTrigger>
                            <SelectContent>
                              {environmentItems.map((e) => (
                                <SelectItem key={e.value} value={e.value}>
                                  {e.label}
                                </SelectItem>
                              ))}
                            </SelectContent>
                          </Select>
                        )}
                      />
                      <div className="min-w-24 flex-1">
                        <Input
                          aria-label="Namespace pattern"
                          placeholder="*-prd"
                          className="font-mono"
                          spellCheck={false}
                          aria-invalid={Boolean(errors.scopes?.[index]?.namespacePattern)}
                          {...form.register(`scopes.${index}.namespacePattern`)}
                        />
                        <FieldError errors={[errors.scopes?.[index]?.namespacePattern]} />
                      </div>
                      <IconButton
                        icon="close"
                        label="Remove scope"
                        onClick={() => scopes.remove(index)}
                      />
                    </div>
                  ))}
                </div>
              </Field>
            </FieldGroup>
          </FieldSet>
          <DialogFooter className="mt-5">
            <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
              Cancel
            </Button>
            <Button type="submit" disabled={pending}>
              {pending && <Spinner data-icon="inline-start" />}
              {group ? "Save" : "Create group"}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
