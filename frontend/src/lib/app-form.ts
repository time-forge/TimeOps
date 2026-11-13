import { z } from "zod"

import type { App, AppSourceType } from "@/@types/models"
import { APP_MAX_SECRET_GROUPS, defaultGroupId } from "@/lib/secret-group"

export const DNS_LABEL = /^[a-z0-9]([-a-z0-9]*[a-z0-9])?$/
const DNS_MESSAGE = "Lowercase letters, digits and '-', starting and ending with a letter or digit."
/** Namespaces Kubernetes and k3s use themselves: an application there gets a warning. */
export const SYSTEM_NAMESPACES = ["kube-system", "kube-public", "kube-node-lease"]
export const NAME_MAX = 53
export const NAMESPACE_MAX = 63
export const TIMEOUT_MIN = 30
export const TIMEOUT_MAX = 3600
export const DEFAULT_TIMEOUT_SECONDS = 300
export const MANAGED_SECRET_NAME_MAX = 253
/** Default name of the managed Secret (the Api applies the same default). */
export const managedSecretDefault = (appName: string) => `${appName || "<app>"}-secrets`

export const SOURCE_LABELS: Record<AppSourceType, string> = {
  helm_repo: "Helm repository",
  oci: "OCI registry",
  yaml: "Plain YAML",
}
const SOURCES = Object.keys(SOURCE_LABELS) as AppSourceType[]
export const sourceItems = SOURCES.map((value) => ({ value, label: SOURCE_LABELS[value] }))

export const appSchema = z
  .object({
    clusterId: z.string().min(1, "Choose a cluster."),
    name: z.string().trim().min(1, "Enter a name.").max(NAME_MAX).regex(DNS_LABEL, DNS_MESSAGE),
    namespace: z
      .string()
      .trim()
      .min(1, "Enter a namespace.")
      .max(NAMESPACE_MAX)
      .regex(DNS_LABEL, DNS_MESSAGE),
    sourceType: z.enum(["helm_repo", "oci", "yaml"]),
    repoUrl: z.string().trim(),
    chart: z.string().trim(),
    version: z.string().trim(),
    yaml: z.string(),
    valuesYaml: z.string(),
    adoptExisting: z.boolean(),
    overwriteSecrets: z.boolean(),
    timeoutSeconds: z.coerce.number().int().min(TIMEOUT_MIN).max(TIMEOUT_MAX),
    managedSecretName: z.string().trim().max(MANAGED_SECRET_NAME_MAX),
    managedSecretKeys: z.array(z.string()),
    /** Resolution order: the last group holding a name wins. */
    secretGroupIds: z
      .array(z.string())
      .min(1, "Attach at least one secret group.")
      .max(APP_MAX_SECRET_GROUPS),
  })
  .superRefine((v, ctx) => {
    if (v.sourceType === "yaml") {
      if (!v.yaml.trim())
        ctx.addIssue({ code: "custom", path: ["yaml"], message: "Enter the manifests." })
      return
    }
    if (!v.repoUrl)
      ctx.addIssue({ code: "custom", path: ["repoUrl"], message: "Enter the repository URL." })
    if (v.sourceType === "helm_repo" && !v.chart)
      ctx.addIssue({ code: "custom", path: ["chart"], message: "Enter the chart name." })
    if (!v.version || v.version.toLowerCase() === "latest")
      ctx.addIssue({ code: "custom", path: ["version"], message: "Pin a chart version." })
  })

export type AppFormValues = z.input<typeof appSchema>
export type AppFormOutput = z.output<typeof appSchema>
export const APP_FORM_FIELDS = [
  "clusterId",
  "name",
  "namespace",
  "sourceType",
  "repoUrl",
  "chart",
  "version",
  "yaml",
  "valuesYaml",
  "timeoutSeconds",
  "managedSecretName",
  "managedSecretKeys",
  "secretGroupIds",
] as const

/** A chart name as an application name, when it is a valid one (oci://…/charts/redis → redis). */
export function suggestName(chart: string, repoUrl: string): string | null {
  const base = (chart || repoUrl.split("/").pop() || "").trim().toLowerCase()
  return base && base.length <= NAME_MAX && DNS_LABEL.test(base) ? base : null
}

/** A new application attaches the default group (its id is the workspace id) until the user picks others. */
export const appFormDefaults = (
  app?: App,
  clusterId?: string,
  workspaceId?: string
): AppFormValues => ({
  clusterId: app?.clusterId ?? clusterId ?? "",
  name: app?.name ?? "",
  namespace: app?.namespace ?? "",
  sourceType: app?.sourceType ?? "helm_repo",
  repoUrl: app?.repoUrl ?? "",
  chart: app?.chart ?? "",
  version: app?.version ?? "",
  yaml: app?.yaml ?? "",
  valuesYaml: app?.valuesYaml ?? "",
  adoptExisting: app?.adoptExisting ?? false,
  overwriteSecrets: app?.overwriteSecrets ?? false,
  timeoutSeconds: app?.timeoutSeconds ?? DEFAULT_TIMEOUT_SECONDS,
  managedSecretName: app?.managedSecretName ?? "",
  managedSecretKeys: [...(app?.managedSecretKeys ?? [])],
  secretGroupIds: app
    ? app.secretGroups.map((g) => g.id)
    : workspaceId
      ? [defaultGroupId(workspaceId)]
      : [],
})

/** The request body fields shared by create and update (empty strings become null). */
export const toSourceRequest = (v: AppFormOutput) => ({
  sourceType: v.sourceType,
  repoUrl: v.sourceType === "yaml" ? null : v.repoUrl || null,
  chart: v.sourceType === "yaml" ? null : v.chart || null,
  version: v.sourceType === "yaml" ? null : v.version || null,
  yaml: v.sourceType === "yaml" ? v.yaml : null,
  // Values belong to charts: a YAML source never sends them (the hidden editor may still hold text typed before switching).
  valuesYaml: v.sourceType !== "yaml" && v.valuesYaml.trim() ? v.valuesYaml : null,
  adoptExisting: v.adoptExisting,
  overwriteSecrets: v.overwriteSecrets,
  timeoutSeconds: v.timeoutSeconds,
  // No keys = no managed Secret; an empty name takes the default (<app>-secrets).
  managedSecretName: v.managedSecretKeys.length > 0 ? v.managedSecretName || null : null,
  managedSecretKeys: v.managedSecretKeys,
  secretGroupIds: v.secretGroupIds,
})
