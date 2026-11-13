import { zodResolver } from "@hookform/resolvers/zod"
import { useState } from "react"
import { Controller, useFieldArray, useForm } from "react-hook-form"
import { toast } from "sonner"
import { z } from "zod"

import type { Environment, EnvironmentRuleMode } from "@/@types/models"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { ColorPicker } from "@/components/shared/color-picker"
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
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { Spinner } from "@/components/ui/spinner"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useCreateEnvironment, useUpdateEnvironment } from "@/hooks/api/use-environment"
import { HEX, isTone } from "@/lib/color"
import {
  ENVIRONMENT_DESCRIPTION_MAX,
  ENVIRONMENT_NAME_MAX,
  ENVIRONMENT_RULES_MAX,
  RULE_MODES,
} from "@/lib/environment"
import { applyApiErrors } from "@/lib/form-errors"
import { ANY_CLUSTER, NAMESPACE_PATTERN, NAMESPACE_PATTERN_MESSAGE } from "@/lib/secret-group"

const schema = z.object({
  name: z.string().trim().min(1, "Enter a name.").max(ENVIRONMENT_NAME_MAX),
  description: z.string().max(ENVIRONMENT_DESCRIPTION_MAX),
  color: z.string().refine((c) => isTone(c) || HEX.test(c), "Pick a theme colour or #rrggbb."),
  protected: z.boolean(),
  rules: z
    .array(
      z.object({
        clusterId: z.string(),
        namespacePattern: z.string().trim().regex(NAMESPACE_PATTERN, NAMESPACE_PATTERN_MESSAGE),
        mode: z.enum(["default", "only"]),
      })
    )
    .max(ENVIRONMENT_RULES_MAX),
})
type EnvironmentForm = z.infer<typeof schema>
const FIELDS = ["name", "description", "color", "protected", "rules"] as const

/**
 * Create an environment or change one (renaming is allowed). Rules say where it applies: "Default" pre-fills the
 * application form for a matching cluster + namespace, "Only" refuses other environments there.
 */
export function EnvironmentDialog({
  open,
  environment,
  onOpenChange,
  workspaceId,
}: {
  open: boolean
  /** Null = create. */
  environment: Environment | null
  onOpenChange: (open: boolean) => void
  workspaceId?: string
}) {
  const create = useCreateEnvironment(workspaceId, { meta: { skipErrorToast: true } })
  const update = useUpdateEnvironment(workspaceId, { meta: { skipErrorToast: true } })
  const { data: clusters } = useGetClusterList(workspaceId)
  const [apiError, setApiError] = useState<string | null>(null)
  const form = useForm<EnvironmentForm>({
    resolver: zodResolver(schema),
    // The page remounts the dialog (key) per environment, so the defaults are its own.
    defaultValues: {
      name: environment?.name ?? "",
      description: environment?.description ?? "",
      color: environment?.color ?? "muted",
      protected: environment?.protected ?? false,
      rules: (environment?.rules ?? []).map((r) => ({
        clusterId: r.clusterId ?? ANY_CLUSTER,
        namespacePattern: r.namespacePattern,
        mode: r.mode,
      })),
    },
  })
  const rules = useFieldArray({ control: form.control, name: "rules" })
  const { errors } = form.formState
  const pending = create.isPending || update.isPending
  const clusterItems = [
    { value: ANY_CLUSTER, label: "Any cluster" },
    ...(clusters ?? []).map((c) => ({ value: c.id, label: c.name })),
  ]
  const modeItems = RULE_MODES.map((m) => ({ value: m.value, label: m.label }))

  const onSubmit = form.handleSubmit((values) => {
    setApiError(null)
    const body = {
      name: values.name,
      description: values.description.trim() || null,
      color: values.color,
      protected: values.protected,
      rules: values.rules.map((r) => ({
        clusterId: r.clusterId === ANY_CLUSTER ? null : r.clusterId,
        namespacePattern: r.namespacePattern,
        mode: r.mode,
      })),
    }
    const onError = (error: unknown) =>
      setApiError(
        applyApiErrors(error, FIELDS, form.setError, {
          codeFields: { ENVIRONMENT_NAME_TAKEN: "name", CLUSTER_NOT_FOUND: "rules" },
        })
      )
    const onSuccess = (saved: Environment) => {
      toast.success(`Environment ${saved.name} saved`)
      onOpenChange(false)
    }
    if (environment) {
      update.mutate({ environmentId: environment.id, request: body }, { onSuccess, onError })
    } else {
      create.mutate(body, { onSuccess, onError })
    }
  })

  return (
    <Dialog open={open} onOpenChange={(next) => !pending && onOpenChange(next)}>
      <DialogContent className="sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>
            {environment ? `Edit environment ${environment.name}` : "New environment"}
          </DialogTitle>
          <DialogDescription>
            A stage applications belong to: dev, staging, production, or any name. Each application
            picks one; rules say where it applies.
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
              <div className="grid grid-cols-1 gap-3 sm:grid-cols-[1fr_auto]">
                <Field data-invalid={Boolean(errors.name)}>
                  <FieldLabel htmlFor="environment-name">Name</FieldLabel>
                  <Input
                    id="environment-name"
                    placeholder="production"
                    autoComplete="off"
                    maxLength={ENVIRONMENT_NAME_MAX}
                    aria-invalid={Boolean(errors.name)}
                    {...form.register("name")}
                  />
                  <FieldError errors={[errors.name]} />
                </Field>
                <Field>
                  <FieldLabel>Colour</FieldLabel>
                  <Controller
                    control={form.control}
                    name="color"
                    render={({ field }) => (
                      <ColorPicker value={field.value} onChange={field.onChange} />
                    )}
                  />
                </Field>
              </div>
              <Field data-invalid={Boolean(errors.description)}>
                <FieldLabel htmlFor="environment-description">Description (optional)</FieldLabel>
                <Input
                  id="environment-description"
                  maxLength={ENVIRONMENT_DESCRIPTION_MAX}
                  placeholder="Customer-facing workloads"
                  {...form.register("description")}
                />
                <FieldError errors={[errors.description]} />
              </Field>
              <Controller
                control={form.control}
                name="protected"
                render={({ field }) => (
                  <label className="flex cursor-pointer items-start gap-2 text-sm">
                    <Checkbox
                      checked={field.value}
                      onCheckedChange={(checked) => field.onChange(checked === true)}
                      className="mt-0.5"
                    />
                    <span>
                      <span className="font-medium">Protected</span>
                      <span className="block text-xs text-muted-foreground">
                        Apply and uninstall of its applications ask for the environment&apos;s name.
                        Plan never does.
                      </span>
                    </span>
                  </label>
                )}
              />
              <Field>
                <div className="flex items-end justify-between gap-2">
                  <FieldLabel>Where it applies</FieldLabel>
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    disabled={rules.fields.length >= ENVIRONMENT_RULES_MAX}
                    onClick={() =>
                      rules.append({
                        clusterId: ANY_CLUSTER,
                        namespacePattern: "*",
                        mode: "default",
                      })
                    }
                  >
                    <Icon name="add" data-icon="inline-start" />
                    Add rule
                  </Button>
                </div>
                <FieldDescription className="text-xs">
                  {rules.fields.length === 0
                    ? "No rule: pick this environment by hand on each application."
                    : "Default: new applications in a matching cluster and namespace start with this environment. Only: applications there must use it. '*' matches anything (prd-*, *)."}
                </FieldDescription>
                <div className="space-y-2">
                  {rules.fields.map((field, index) => (
                    <div key={field.id} className="flex flex-wrap items-start gap-2 sm:flex-nowrap">
                      <Controller
                        control={form.control}
                        name={`rules.${index}.clusterId`}
                        render={({ field: cluster }) => (
                          <Select
                            items={clusterItems}
                            value={cluster.value}
                            onValueChange={(v) => v && cluster.onChange(v)}
                          >
                            <SelectTrigger className="w-40" aria-label="Cluster">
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
                      <div className="min-w-24 flex-1">
                        <Input
                          aria-label="Namespace pattern"
                          placeholder="prd-*"
                          className="font-mono"
                          spellCheck={false}
                          aria-invalid={Boolean(errors.rules?.[index]?.namespacePattern)}
                          {...form.register(`rules.${index}.namespacePattern`)}
                        />
                        <FieldError errors={[errors.rules?.[index]?.namespacePattern]} />
                      </div>
                      <Controller
                        control={form.control}
                        name={`rules.${index}.mode`}
                        render={({ field: mode }) => (
                          <Select
                            items={modeItems}
                            value={mode.value}
                            onValueChange={(v) => v && mode.onChange(v as EnvironmentRuleMode)}
                          >
                            <SelectTrigger className="w-28" aria-label="Mode">
                              <SelectValue />
                            </SelectTrigger>
                            <SelectContent>
                              {RULE_MODES.map((m) => (
                                <SelectItem key={m.value} value={m.value}>
                                  {m.label}
                                </SelectItem>
                              ))}
                            </SelectContent>
                          </Select>
                        )}
                      />
                      <IconButton
                        icon="close"
                        label="Remove rule"
                        onClick={() => rules.remove(index)}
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
              {environment ? "Save" : "Create"}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
