import { zodResolver } from "@hookform/resolvers/zod"
import { useRef, useState } from "react"
import type { EditorView } from "@uiw/react-codemirror"
import { Controller, useForm, useWatch } from "react-hook-form"

import type { Cluster } from "@/@types/models"
import { ManagedSecretSection } from "@/components/apps/managed-secret-section"
import { SecretGroupsField } from "@/components/apps/secret-groups-field"
import { SecretPicker } from "@/components/apps/secret-picker"
import { YamlEditor } from "@/components/runs/yaml-editor"
import { Button } from "@/components/ui/button"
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
  TIMEOUT_MIN,
  appSchema,
  sourceItems,
  type AppFormOutput,
  type AppFormValues,
} from "@/lib/app-form"
import { useGetSecretList } from "@/hooks/api/use-secret"
import { useGetSecretGroupList } from "@/hooks/api/use-secret-group"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { applyApiErrors } from "@/lib/form-errors"
import { resolvedSecrets } from "@/lib/secret-group"

/**
 * Create (cluster, name, namespace editable) or edit an application. `onSave` returns the mutation promise; Api field
 * errors land under their inputs.
 */
export function AppForm({
  initial,
  clusters,
  editing,
  isPending,
  submitLabel,
  onSave,
}: {
  initial: AppFormValues
  clusters: Cluster[]
  editing: boolean
  isPending: boolean
  submitLabel: string
  onSave: (values: AppFormOutput) => Promise<unknown>
}) {
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<AppFormValues, unknown, AppFormOutput>({
    resolver: zodResolver(appSchema),
    defaultValues: initial,
  })
  const { errors } = form.formState
  const sourceType = useWatch({ control: form.control, name: "sourceType" })
  const appName = useWatch({ control: form.control, name: "name" })
  const managedName = useWatch({ control: form.control, name: "managedSecretName" })
  const workspaceId = useWorkspaceId()
  const { data: allSecrets } = useGetSecretList(workspaceId)
  const { data: groups } = useGetSecretGroupList(workspaceId)
  const groupIds = useWatch({ control: form.control, name: "secretGroupIds" })
  /** What the source can reference: one secret per name, from the last attached group holding it. */
  const secrets = resolvedSecrets(allSecrets ?? [], groupIds)
  const editor = useRef<EditorView | null>(null)
  /** Inserts at the cursor of the source editor (values or manifests), replacing a selection. */
  const insert = (text: string) => {
    const view = editor.current
    if (!view) return
    view.dispatch(view.state.replaceSelection(text))
    view.focus()
  }
  const clusterItems = clusters.map((c) => ({ value: c.id, label: c.name }))

  const onSubmit = form.handleSubmit(async (values) => {
    setApiError(null)
    try {
      await onSave(values)
      form.reset(values)
    } catch (error) {
      setApiError(
        applyApiErrors(error, APP_FORM_FIELDS, form.setError, {
          codeFields: {
            APP_NAME_TAKEN: "name",
            CLUSTER_NOT_FOUND: "clusterId",
            APP_SECRET_GROUP_UNKNOWN: "secretGroupIds",
            APP_SECRET_GROUP_NOT_ALLOWED: "secretGroupIds",
          },
        })
      )
    }
  })

  return (
    <form onSubmit={onSubmit} noValidate className="space-y-4">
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
                aria-invalid={Boolean(errors.name)}
                {...form.register("name")}
              />
              <FieldError errors={[errors.name]} />
            </Field>
            <Field data-invalid={Boolean(errors.namespace)}>
              <FieldLabel htmlFor="app-namespace">Namespace</FieldLabel>
              <Input
                id="app-namespace"
                readOnly={editing}
                maxLength={NAMESPACE_MAX}
                aria-invalid={Boolean(errors.namespace)}
                {...form.register("namespace")}
              />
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
            {sourceType !== "yaml" && (
              <Field data-invalid={Boolean(errors.repoUrl)}>
                <FieldLabel htmlFor="app-repo">
                  {sourceType === "oci" ? "OCI reference" : "Repository URL"}
                </FieldLabel>
                <Input
                  id="app-repo"
                  placeholder={
                    sourceType === "oci"
                      ? "oci://registry-1.docker.io/bitnamicharts/redis"
                      : "https://charts.bitnami.com/bitnami"
                  }
                  aria-invalid={Boolean(errors.repoUrl)}
                  {...form.register("repoUrl")}
                />
                <FieldError errors={[errors.repoUrl]} />
              </Field>
            )}
          </div>

          {sourceType !== "yaml" && (
            <div className="grid gap-4 md:grid-cols-2">
              <Field data-invalid={Boolean(errors.chart)}>
                <FieldLabel htmlFor="app-chart">
                  Chart{sourceType === "oci" && " (optional)"}
                </FieldLabel>
                <Input
                  id="app-chart"
                  placeholder="nginx"
                  aria-invalid={Boolean(errors.chart)}
                  {...form.register("chart")}
                />
                <FieldError errors={[errors.chart]} />
              </Field>
              <Field data-invalid={Boolean(errors.version)}>
                <FieldLabel htmlFor="app-version">Version</FieldLabel>
                <Input
                  id="app-version"
                  placeholder="15.0.0"
                  aria-invalid={Boolean(errors.version)}
                  {...form.register("version")}
                />
                <FieldError errors={[errors.version]} />
              </Field>
            </div>
          )}

          <Field data-invalid={Boolean(errors.secretGroupIds)}>
            <FieldLabel>Secret groups</FieldLabel>
            <FieldDescription className="-mt-1 text-xs">
              <code className="font-mono">{"${{ secrets.NAME }}"}</code> resolves from these groups
              in order; when several hold a name, the last one wins. Attach the group of this
              application's environment (e.g. production); the values stay the same everywhere.
            </FieldDescription>
            <Controller
              control={form.control}
              name="secretGroupIds"
              render={({ field }) => (
                <SecretGroupsField
                  groups={groups ?? []}
                  value={field.value}
                  onChange={field.onChange}
                  disabled={isPending}
                />
              )}
            />
            <FieldError errors={[errors.secretGroupIds]} />
          </Field>

          {sourceType === "yaml" ? (
            <Field data-invalid={Boolean(errors.yaml)}>
              <div className="flex items-end justify-between gap-2">
                <FieldLabel>Manifests</FieldLabel>
                <SecretPicker secrets={secrets} onInsert={insert} disabled={isPending} />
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
                <code className="font-mono">envFrom</code>. Values are resolved on every run, never
                stored here.
              </FieldDescription>
              <FieldError errors={[errors.yaml]} />
            </Field>
          ) : (
            <Field data-invalid={Boolean(errors.valuesYaml)}>
              <div className="flex items-end justify-between gap-2">
                <FieldLabel>Values</FieldLabel>
                <SecretPicker secrets={secrets} onInsert={insert} disabled={isPending} />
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
        </FieldGroup>
      </FieldSet>
      <div className="flex justify-end">
        <Button type="submit" disabled={isPending || (editing && !form.formState.isDirty)}>
          {isPending && <Spinner data-icon="inline-start" />}
          {submitLabel}
        </Button>
      </div>
    </form>
  )
}
