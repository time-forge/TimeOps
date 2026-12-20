import { zodResolver } from "@hookform/resolvers/zod"
import { useRef, useState } from "react"
import type { EditorView } from "@uiw/react-codemirror"
import { Controller, useForm, useWatch } from "react-hook-form"

import type { Cluster } from "@/@types/models"
import { GitSourceFields } from "@/components/apps/git-source-fields"
import { ManagedSecretSection } from "@/components/apps/managed-secret-section"
import { EnvironmentField } from "@/components/apps/environment-field"
import { NamespaceField } from "@/components/apps/namespace-field"
import { VariableGroupSelect } from "@/components/apps/variable-group-select"
import { VariableGroupsField } from "@/components/apps/variable-groups-field"
import { SecretPicker } from "@/components/apps/secret-picker"
import { VariablePicker } from "@/components/apps/variable-picker"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { Icon } from "@/components/shared/icons"
import { CreateActions } from "@/components/shared/create-actions"
import { Button } from "@/components/ui/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible"
import { Checkbox } from "@/components/ui/checkbox"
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
  APP_FORM_FIELDS,
  NAMESPACE_MAX,
  NAME_MAX,
  TIMEOUT_MAX,
  DEFAULT_TIMEOUT_SECONDS,
  TIMEOUT_MIN,
  appSchema,
  sourceItems,
  suggestName,
  type AppFormOutput,
  type AppFormValues,
} from "@/lib/app-form"
import { useGetSecretList } from "@/hooks/api/use-secret"
import { useGetVariableList } from "@/hooks/api/use-variable"
import { useGetVariableGroupList } from "@/hooks/api/use-variable-group"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { applyApiErrors } from "@/lib/form-errors"
import { cn } from "@/lib/utils"
import {
  isSimpleGroupLayout,
  resolvedSecrets,
  type VariableGroupBinding,
} from "@/lib/variable-group"
import type { CreateAction } from "@/lib/create-action"

/**
 * Create (cluster, name, namespace editable) or edit an application. `onSave` returns the mutation promise; Api field
 * errors land under their inputs. Editing shows one submit button (`submitLabel`); creating shows Create draft · Create &
 * plan · Create & apply (`CreateActions`) and `onSave` learns which one was used.
 */
export function AppForm({
  initial,
  clusters,
  editing,
  isPending,
  submitLabel = "Save",
  onSave,
}: {
  initial: AppFormValues
  clusters: Cluster[]
  editing: boolean
  isPending: boolean
  submitLabel?: string
  /** `action`: set when creating (lib/create-action.ts), undefined when editing. */
  onSave: (values: AppFormOutput, action: CreateAction | undefined) => Promise<unknown>
}) {
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<AppFormValues, unknown, AppFormOutput>({
    resolver: zodResolver(appSchema),
    defaultValues: initial,
    // Errors show once a field was left (or on submit), then follow the typing.
    mode: "onTouched",
  })
  const { errors } = form.formState
  const sourceType = useWatch({ control: form.control, name: "sourceType" })
  const appName = useWatch({ control: form.control, name: "name" })
  const managedName = useWatch({ control: form.control, name: "managedSecretName" })
  const workspaceId = useWorkspaceId()
  const { data: allSecrets } = useGetSecretList(workspaceId)
  const { data: allVariables } = useGetVariableList(workspaceId)
  const { data: groups } = useGetVariableGroupList(workspaceId)
  const groupIds = useWatch({ control: form.control, name: "variableGroupIds" })
  const managedKeys = useWatch({ control: form.control, name: "managedSecretKeys" })
  const adopt = useWatch({ control: form.control, name: "adoptExisting" })
  const overwrite = useWatch({ control: form.control, name: "overwriteSecrets" })
  const timeout = useWatch({ control: form.control, name: "timeoutSeconds" })
  const [advancedOpen, setAdvancedOpen] = useState(false)
  const advancedErrors = Boolean(
    errors.managedSecretKeys || errors.managedSecretName || errors.timeoutSeconds
  )
  /** Kept open while a field inside has an error, so the error is never hidden. */
  const advancedShown = advancedOpen || advancedErrors
  /** What the closed section holds, so nothing set there is hidden. */
  const advancedSummary = [
    managedKeys?.length ? `Managed Secret: ${managedKeys.join(", ")}` : "No managed Secret",
    adopt && "adopts existing objects",
    overwrite && "overwrites secrets",
    `timeout ${String(timeout ?? DEFAULT_TIMEOUT_SECONDS)}s`,
  ]
    .filter(Boolean)
    .join(" · ")
  /**
   * One group on top of `default` (the usual case) shows a single picker. An application saved with another layout
   * (several groups, or without `default` first) keeps the ordered list so nothing changes behind its back.
   */
  const [simpleGroups] = useState(
    () => !workspaceId || isSimpleGroupLayout(initial.variableGroupIds ?? [], workspaceId)
  )
  const pickedGroup = (groups ?? []).find((g) => g.id === groupIds?.at(-1))
  /** What the source can reference: one secret per name, from the last attached group holding it. */
  const secrets = resolvedSecrets(allSecrets ?? [], groupIds)
  const variables = resolvedSecrets(allVariables ?? [], groupIds)
  /** The group is picked in "Insert secret"; an application with several groups keeps the ordered list below. */
  const variableGroups: VariableGroupBinding | undefined = workspaceId
    ? {
        groups: groups ?? [],
        workspaceId,
        value: groupIds ?? [],
        onChange: simpleGroups
          ? (ids) =>
              form.setValue("variableGroupIds", ids, { shouldDirty: true, shouldValidate: true })
          : undefined,
      }
    : undefined
  const editor = useRef<EditorView | null>(null)
  /** Inserts at the cursor of the source editor (values or manifests), replacing a selection. */
  const insert = (text: string) => {
    const view = editor.current
    if (!view) return
    view.dispatch(view.state.replaceSelection(text))
    view.focus()
  }
  const clusterItems = clusters.map((c) => ({
    value: c.id,
    label: c.kubeVersion ? `${c.name} · ${c.kubeVersion}` : c.name,
  }))
  const clusterId = useWatch({ control: form.control, name: "clusterId" })
  const namespace = useWatch({ control: form.control, name: "namespace" })
  /** Once the user picks an environment (even "none"), the rules stop pre-filling it. */
  const [environmentPicked, setEnvironmentPicked] = useState(false)
  /** Fills an empty name from the chart (the user can still change it). */
  const suggestNameFromChart = () => {
    if (editing || form.getValues("name")) return
    const name = suggestName(
      form.getValues("chart"),
      form.getValues("repoUrl"),
      sourceType === "git" ? form.getValues("gitPath") : ""
    )
    if (name) form.setValue("name", name, { shouldValidate: true })
  }

  const submit = (action: CreateAction | undefined) =>
    form.handleSubmit(async (values) => {
      setApiError(null)
      try {
        await onSave(values, action)
        form.reset(values)
      } catch (error) {
        setApiError(
          applyApiErrors(error, APP_FORM_FIELDS, form.setError, {
            codeFields: {
              APP_NAME_TAKEN: "name",
              CLUSTER_NOT_FOUND: "clusterId",
              APP_VARIABLE_GROUP_UNKNOWN: "variableGroupIds",
              APP_VARIABLE_GROUP_NOT_ALLOWED: "variableGroupIds",
              ENVIRONMENT_NOT_FOUND: "environmentId",
              ENVIRONMENT_NOT_ALLOWED: "environmentId",
            },
          })
        )
      }
    })

  return (
    // Enter saves when editing and plans when creating: it never deploys by itself.
    <form onSubmit={submit(editing ? undefined : "plan")} noValidate className="space-y-4">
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
          <div className="grid gap-4 md:grid-cols-3">
            <Field data-invalid={Boolean(errors.clusterId)}>
              <FieldLabel>Cluster</FieldLabel>
              <Controller
                control={form.control}
                name="clusterId"
                render={({ field }) => (
                  <Select
                    items={clusterItems}
                    value={field.value || null}
                    onValueChange={(v) => field.onChange(v ?? "")}
                    disabled={editing}
                  >
                    <SelectTrigger className="w-full" aria-invalid={Boolean(errors.clusterId)}>
                      <SelectValue placeholder="Choose a cluster" />
                    </SelectTrigger>
                    <SelectContent>
                      {clusterItems.map((item) => (
                        <SelectItem key={item.value} value={item.value}>
                          {item.label}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                )}
              />
              <FieldError errors={[errors.clusterId]} />
            </Field>
            <Field data-invalid={Boolean(errors.name)}>
              <FieldLabel htmlFor="app-name">Name</FieldLabel>
              <Input
                id="app-name"
                readOnly={editing}
                maxLength={NAME_MAX}
                placeholder={editing ? undefined : "e.g. the chart name"}
                autoComplete="off"
                spellCheck={false}
                aria-invalid={Boolean(errors.name)}
                {...form.register("name")}
              />
              <FieldError errors={[errors.name]} />
            </Field>
            <Field data-invalid={Boolean(errors.namespace)}>
              <FieldLabel htmlFor="app-namespace">Namespace</FieldLabel>
              {editing ? (
                <Input
                  id="app-namespace"
                  readOnly
                  maxLength={NAMESPACE_MAX}
                  {...form.register("namespace")}
                />
              ) : (
                <Controller
                  control={form.control}
                  name="namespace"
                  render={({ field }) => (
                    <NamespaceField
                      id="app-namespace"
                      workspaceId={workspaceId}
                      clusterId={clusterId}
                      value={field.value}
                      onChange={(v) => field.onChange(v)}
                      invalid={Boolean(errors.namespace)}
                      readOnly={false}
                    />
                  )}
                />
              )}
              <FieldError errors={[errors.namespace]} />
            </Field>
          </div>
          {editing && (
            <FieldDescription className="-mt-2 text-xs">
              Cluster, name and namespace identify the application's objects and cannot change.
            </FieldDescription>
          )}

          <div className="grid gap-4 md:grid-cols-[14rem_1fr]">
            <Field>
              <FieldLabel>Source</FieldLabel>
              <Controller
                control={form.control}
                name="sourceType"
                render={({ field }) => (
                  <Select
                    items={sourceItems}
                    value={field.value}
                    onValueChange={(v) => v && field.onChange(v)}
                  >
                    <SelectTrigger className="w-full">
                      <SelectValue />
                    </SelectTrigger>
                    <SelectContent>
                      {sourceItems.map((item) => (
                        <SelectItem key={item.value} value={item.value}>
                          {item.label}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                )}
              />
            </Field>
            {sourceType !== "yaml" && sourceType !== "git" && (
              <Field data-invalid={Boolean(errors.repoUrl)}>
                <FieldLabel htmlFor="app-repo">
                  {sourceType === "oci" ? "OCI reference" : "Repository URL"}
                </FieldLabel>
                <Input
                  id="app-repo"
                  placeholder={sourceType === "oci" ? "oci://registry/path/chart" : "https://…"}
                  autoComplete="off"
                  spellCheck={false}
                  aria-invalid={Boolean(errors.repoUrl)}
                  {...form.register("repoUrl", { onBlur: suggestNameFromChart })}
                />
                <FieldDescription className="text-xs">
                  {sourceType === "oci" ? (
                    <>
                      The chart's OCI reference, e.g.{" "}
                      <code className="font-mono">oci://ghcr.io/org/charts/app</code>
                    </>
                  ) : (
                    <>
                      The URL that serves <code className="font-mono">index.yaml</code>, e.g.{" "}
                      <code className="font-mono">https://cloudnative-pg.github.io/charts</code>
                    </>
                  )}
                </FieldDescription>
                <FieldError errors={[errors.repoUrl]} />
              </Field>
            )}
          </div>

          {sourceType === "git" && (
            <GitSourceFields
              workspaceId={workspaceId}
              control={form.control}
              register={form.register}
              errors={errors}
              onPathBlur={suggestNameFromChart}
            />
          )}

          {sourceType !== "yaml" && sourceType !== "git" && (
            <div className="grid gap-4 md:grid-cols-2">
              <Field data-invalid={Boolean(errors.chart)}>
                <FieldLabel htmlFor="app-chart">
                  Chart{sourceType === "oci" && " (optional)"}
                </FieldLabel>
                <Input
                  id="app-chart"
                  placeholder="chart-name"
                  autoComplete="off"
                  spellCheck={false}
                  aria-invalid={Boolean(errors.chart)}
                  {...form.register("chart", { onBlur: suggestNameFromChart })}
                />
                <FieldDescription className="text-xs">
                  {sourceType === "oci"
                    ? "Leave empty when the reference already ends with the chart."
                    : "As listed in the repository, e.g. cloudnative-pg."}
                </FieldDescription>
                <FieldError errors={[errors.chart]} />
              </Field>
              <Field data-invalid={Boolean(errors.version)}>
                <FieldLabel htmlFor="app-version">Version</FieldLabel>
                <Input
                  id="app-version"
                  placeholder="x.y.z"
                  autoComplete="off"
                  spellCheck={false}
                  aria-invalid={Boolean(errors.version)}
                  {...form.register("version")}
                />
                <FieldDescription className="text-xs">
                  An exact version (no <code className="font-mono">latest</code>): every apply
                  installs the same chart.
                </FieldDescription>
                <FieldError errors={[errors.version]} />
              </Field>
            </div>
          )}

          <Field data-invalid={Boolean(errors.environmentId)}>
            <FieldLabel>Environment</FieldLabel>
            <FieldDescription className="-mt-1 text-xs">
              The stage this application belongs to. Rules of the Environments page pre-fill it and
              may limit the choice for this cluster and namespace.
            </FieldDescription>
            <Controller
              control={form.control}
              name="environmentId"
              render={({ field }) => (
                <EnvironmentField
                  workspaceId={workspaceId}
                  clusterId={clusterId || undefined}
                  namespace={namespace}
                  value={field.value}
                  onChange={(id) => {
                    setEnvironmentPicked(true)
                    form.setValue("environmentId", id, { shouldDirty: true })
                  }}
                  onPrefill={(id) => form.setValue("environmentId", id)}
                  prefill={!editing && !environmentPicked}
                  disabled={isPending}
                  invalid={Boolean(errors.environmentId)}
                />
              )}
            />
            <FieldError errors={[errors.environmentId]} />
          </Field>

          <Field data-invalid={Boolean(errors.variableGroupIds)}>
            <FieldLabel>{simpleGroups ? "Variable group" : "Variable groups"}</FieldLabel>
            <FieldDescription className="-mt-1 text-xs">
              {simpleGroups ? (
                <>
                  <code className="font-mono">{"${{ vars.NAME }}"}</code> and{" "}
                  <code className="font-mono">{"${{ secrets.NAME }}"}</code> resolve from{" "}
                  {pickedGroup && !pickedGroup.isDefault ? (
                    <>
                      <span className="font-mono">{pickedGroup.name}</span>, then from{" "}
                      <span className="font-mono">default</span> (shared by every application)
                    </>
                  ) : (
                    <>
                      <span className="font-mono">default</span>, shared by every application. Pick
                      this application&apos;s environment group (e.g. production) to give it its own
                      values
                    </>
                  )}
                  .
                </>
              ) : (
                <>
                  <code className="font-mono">{"${{ vars.NAME }}"}</code> and{" "}
                  <code className="font-mono">{"${{ secrets.NAME }}"}</code> resolve from these
                  groups in order; when several hold a name, the last one wins.
                </>
              )}
            </FieldDescription>
            <Controller
              control={form.control}
              name="variableGroupIds"
              render={({ field }) =>
                simpleGroups && workspaceId ? (
                  <VariableGroupSelect
                    groups={groups ?? []}
                    workspaceId={workspaceId}
                    value={field.value}
                    onChange={field.onChange}
                    disabled={isPending}
                    invalid={Boolean(errors.variableGroupIds)}
                  />
                ) : (
                  <VariableGroupsField
                    groups={groups ?? []}
                    value={field.value}
                    onChange={field.onChange}
                    disabled={isPending}
                  />
                )
              }
            />
            <FieldError errors={[errors.variableGroupIds]} />
          </Field>

          {sourceType === "yaml" ? (
            <Field data-invalid={Boolean(errors.yaml)}>
              <div className="flex items-end justify-between gap-2">
                <FieldLabel>Manifests</FieldLabel>
                <div className="flex gap-2">
                  <VariablePicker variables={variables} onInsert={insert} disabled={isPending} />
                  <SecretPicker
                    secrets={secrets}
                    onInsert={insert}
                    disabled={isPending}
                    groups={variableGroups}
                  />
                </div>
              </div>
              <div className="h-80 overflow-hidden rounded-md border">
                <Controller
                  control={form.control}
                  name="yaml"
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
                Secret references (<code className="font-mono">{"${{ secrets.NAME }}"}</code>) go in
                the <code className="font-mono">stringData</code> of a <code>kind: Secret</code>;
                workloads read it with <code className="font-mono">secretKeyRef</code> or{" "}
                <code className="font-mono">envFrom</code>. Variables (
                <code className="font-mono">{"${{ vars.NAME }}"}</code>) go in any string value.
                Both are resolved on every run.
              </FieldDescription>
              <FieldError errors={[errors.yaml]} />
            </Field>
          ) : (
            <Field data-invalid={Boolean(errors.valuesYaml)}>
              <div className="flex items-end justify-between gap-2">
                <FieldLabel>Values</FieldLabel>
                <div className="flex gap-2">
                  <VariablePicker variables={variables} onInsert={insert} disabled={isPending} />
                  <SecretPicker
                    secrets={secrets}
                    onInsert={insert}
                    disabled={isPending}
                    groups={variableGroups}
                  />
                </div>
              </div>
              <div className="h-64 overflow-hidden rounded-md border">
                <Controller
                  control={form.control}
                  name="valuesYaml"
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
                Values are stored encrypted and shown to this workspace: reference passwords as{" "}
                <code className="font-mono">{"${{ secrets.NAME }}"}</code> (Insert secret) instead
                of pasting them. A run warns when a chart puts a secret outside a Secret.
              </FieldDescription>
              <FieldError errors={[errors.valuesYaml]} />
            </Field>
          )}

          {/* Rarely changed settings: closed by default, opened when one of them has an error. */}
          <Collapsible
            open={advancedShown}
            onOpenChange={setAdvancedOpen}
            className="space-y-4 border-t pt-3"
          >
            <CollapsibleTrigger
              render={
                <Button
                  type="button"
                  variant="ghost"
                  className="h-auto w-full justify-start gap-2 px-2 py-1.5 text-left"
                />
              }
            >
              <Icon
                name="next"
                className={cn("size-4 transition-transform", advancedShown && "rotate-90")}
              />
              <span className="text-sm font-medium">Advanced</span>
              <span className="min-w-0 truncate text-xs font-normal text-muted-foreground">
                {advancedSummary}
              </span>
            </CollapsibleTrigger>
            <CollapsibleContent className="space-y-4">
              <Controller
                control={form.control}
                name="managedSecretKeys"
                render={({ field }) => (
                  <ManagedSecretSection
                    secrets={secrets}
                    appName={appName}
                    managedName={managedName}
                    keys={field.value}
                    onKeysChange={field.onChange}
                    nameInput={form.register("managedSecretName")}
                    nameError={errors.managedSecretName}
                    keysError={errors.managedSecretKeys}
                  />
                )}
              />

              <div className="grid gap-4 md:grid-cols-3">
                <Field orientation="horizontal">
                  <Controller
                    control={form.control}
                    name="adoptExisting"
                    render={({ field }) => (
                      <Checkbox
                        id="app-adopt"
                        checked={field.value}
                        onCheckedChange={(checked) => field.onChange(Boolean(checked))}
                      />
                    )}
                  />
                  <div>
                    <FieldLabel htmlFor="app-adopt">Adopt existing objects</FieldLabel>
                    <FieldDescription className="text-xs">
                      Take over objects no application manages.
                    </FieldDescription>
                  </div>
                </Field>
                <Field orientation="horizontal">
                  <Controller
                    control={form.control}
                    name="overwriteSecrets"
                    render={({ field }) => (
                      <Checkbox
                        id="app-secrets"
                        checked={field.value}
                        onCheckedChange={(checked) => field.onChange(Boolean(checked))}
                      />
                    )}
                  />
                  <div>
                    <FieldLabel htmlFor="app-secrets">Overwrite secrets</FieldLabel>
                    <FieldDescription className="text-xs">
                      Apply rendered Secret data; otherwise existing keys keep their value.
                    </FieldDescription>
                  </div>
                </Field>
                <Field data-invalid={Boolean(errors.timeoutSeconds)}>
                  <FieldLabel htmlFor="app-timeout">Health timeout (seconds)</FieldLabel>
                  <Input
                    id="app-timeout"
                    type="number"
                    min={TIMEOUT_MIN}
                    max={TIMEOUT_MAX}
                    aria-invalid={Boolean(errors.timeoutSeconds)}
                    {...form.register("timeoutSeconds")}
                  />
                  <FieldError errors={[errors.timeoutSeconds]} />
                </Field>
              </div>
            </CollapsibleContent>
          </Collapsible>
        </FieldGroup>
      </FieldSet>
      {editing ? (
        <div className="flex justify-end gap-2">
          <Button type="submit" disabled={isPending || !form.formState.isDirty}>
            {isPending && <Spinner data-icon="inline-start" />}
            {submitLabel}
          </Button>
        </div>
      ) : (
        <CreateActions isPending={isPending} onAction={(action) => void submit(action)()} />
      )}
    </form>
  )
}
