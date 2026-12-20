import { z } from "zod"

import type { App, AppSourceType } from "@/@types/models"
import { APP_MAX_VARIABLE_GROUPS, defaultGroupId } from "@/lib/variable-group"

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
// Git source rules, mirrored from the Api (TimeOps.Domains App, TimeOps.Sources SourceRules).
export const GIT_PATH_MAX = 500
export const GIT_REVISION_MAX = 255
export const GIT_MAX_VALUE_FILES = 20
/**
 * Relative, '/'-separated, no empty / '.' / '..' segment, no leading '/' or '-', no '\\' or control character (the
 * Api's SourceRules.IsValidPath; spaces are allowed).
 */
// eslint-disable-next-line no-control-regex -- control characters are what this rejects
const CONTROL = /[\u0000-\u001f\u007f]/
export const isGitPath = (path: string) =>
  path.length > 0 &&
  !path.startsWith("-") &&
  !path.startsWith("/") &&
  !path.includes("\\") &&
  !CONTROL.test(path) &&
  path.split("/").every((segment) => segment !== "" && segment !== "." && segment !== "..")
const GIT_PATH_MESSAGE = "A relative path in the repository (e.g. apps/n8n), without '.' or '..'."
/** Branch, tag, refs/… or full SHA: no leading '-', whitespace, '..' or ~ ^ : \ ? * [. */
const GIT_REVISION = /^(?!-)(?!.*\.\.)[^\s~^:\\?*[]+$/
const GIT_REVISION_MESSAGE = "A branch, a tag, refs/… or a full commit SHA."
/** A chart's name in a Helm repository (the Api's ChartRules.IsValidName): never an option, a path outside or a URL. */
const CHART_NAME = /^[A-Za-z0-9][A-Za-z0-9._-]*(\/[A-Za-z0-9][A-Za-z0-9._-]*)*$/
const CHART_NAME_MESSAGE =
  "The chart's name in the repository (e.g. redis): letters, digits, '.', '_' and '-'."
/** The value files typed one per line. */
export const valueFileList = (text: string) =>
  text
    .split("\n")
    .map((l) => l.trim())
    .filter(Boolean)
/** Default name of the managed Secret (the Api applies the same default). */
export const managedSecretDefault = (appName: string) => `${appName || "<app>"}-secrets`

export const SOURCE_LABELS: Record<AppSourceType, string> = {
  helm_repo: "Helm repository",
  oci: "OCI registry",
  yaml: "Plain YAML",
  git: "Git repository",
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
    sourceType: z.enum(["helm_repo", "oci", "yaml", "git"]),
    /** Git source: a connected repository, a path in it, a revision, value files (one per line). */
    gitRepositoryId: z.string(),
    gitPath: z.string().trim().max(GIT_PATH_MAX),
    gitRevision: z.string().trim().max(GIT_REVISION_MAX),
    gitValueFiles: z.string(),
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
    /** "" = no environment. */
    environmentId: z.string(),
    /** Resolution order: the last group holding a name wins. */
    variableGroupIds: z
      .array(z.string())
      .min(1, "Attach at least one variable group.")
      .max(APP_MAX_VARIABLE_GROUPS),
  })
  .superRefine((v, ctx) => {
    if (v.sourceType === "git") {
      if (!v.gitRepositoryId)
        ctx.addIssue({ code: "custom", path: ["gitRepositoryId"], message: "Choose a repository." })
      if (v.gitPath && !isGitPath(v.gitPath.replace(/\/+$/, "")))
        ctx.addIssue({ code: "custom", path: ["gitPath"], message: GIT_PATH_MESSAGE })
      if (v.gitRevision && !GIT_REVISION.test(v.gitRevision))
        ctx.addIssue({ code: "custom", path: ["gitRevision"], message: GIT_REVISION_MESSAGE })
      const files = valueFileList(v.gitValueFiles)
      if (files.length > GIT_MAX_VALUE_FILES)
        ctx.addIssue({
          code: "custom",
          path: ["gitValueFiles"],
          message: `At most ${GIT_MAX_VALUE_FILES} value files.`,
        })
      if (files.some((f) => !isGitPath(f)))
        ctx.addIssue({ code: "custom", path: ["gitValueFiles"], message: GIT_PATH_MESSAGE })
      return
    }
    if (v.sourceType === "yaml") {
      if (!v.yaml.trim())
        ctx.addIssue({ code: "custom", path: ["yaml"], message: "Enter the manifests." })
      return
    }
    if (!v.repoUrl)
      ctx.addIssue({ code: "custom", path: ["repoUrl"], message: "Enter the repository URL." })
    if (v.sourceType === "helm_repo" && !v.chart)
      ctx.addIssue({ code: "custom", path: ["chart"], message: "Enter the chart name." })
    if (v.sourceType === "helm_repo" && v.chart && !CHART_NAME.test(v.chart))
      ctx.addIssue({ code: "custom", path: ["chart"], message: CHART_NAME_MESSAGE })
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
  "variableGroupIds",
  "environmentId",
  "gitRepositoryId",
  "gitPath",
  "gitRevision",
  "gitValueFiles",
] as const

/** A chart name as an application name, when it is a valid one (oci://…/charts/redis → redis). */
export function suggestName(chart: string, repoUrl: string, gitPath = ""): string | null {
  const base = (
    chart ||
    gitPath.replace(/\/+$/, "").split("/").pop() ||
    repoUrl.split("/").pop() ||
    ""
  )
    .trim()
    .toLowerCase()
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
  gitRepositoryId: app?.git?.repositoryId ?? "",
  gitPath: app?.git?.path ?? "",
  gitRevision: app?.git && app.git.revision !== "HEAD" ? app.git.revision : "",
  gitValueFiles: (app?.git?.valueFiles ?? []).join("\n"),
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
  environmentId: app?.environment?.id ?? "",
  variableGroupIds: app
    ? app.variableGroups.map((g) => g.id)
    : workspaceId
      ? [defaultGroupId(workspaceId)]
      : [],
})

/** The request body fields shared by create and update (empty strings become null). */
export const toSourceRequest = (v: AppFormOutput) => ({
  sourceType: v.sourceType,
  repoUrl: v.sourceType === "yaml" || v.sourceType === "git" ? null : v.repoUrl || null,
  chart: v.sourceType === "yaml" || v.sourceType === "git" ? null : v.chart || null,
  version: v.sourceType === "yaml" || v.sourceType === "git" ? null : v.version || null,
  git:
    v.sourceType === "git"
      ? {
          repositoryId: v.gitRepositoryId,
          path: v.gitPath.replace(/\/+$/, "") || null,
          revision: v.gitRevision || null,
          valueFiles: valueFileList(v.gitValueFiles),
        }
      : null,
  yaml: v.sourceType === "yaml" ? v.yaml : null,
  // Values belong to charts: a YAML source never sends them (the hidden editor may still hold text typed before switching).
  valuesYaml: v.sourceType !== "yaml" && v.valuesYaml.trim() ? v.valuesYaml : null,
  adoptExisting: v.adoptExisting,
  overwriteSecrets: v.overwriteSecrets,
  timeoutSeconds: v.timeoutSeconds,
  // No keys = no managed Secret; an empty name takes the default (<app>-secrets).
  managedSecretName: v.managedSecretKeys.length > 0 ? v.managedSecretName || null : null,
  managedSecretKeys: v.managedSecretKeys,
  variableGroupIds: v.variableGroupIds,
  environmentId: v.environmentId || null,
})
