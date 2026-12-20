// Audit log labels and ranges (docs/api/audit.md). Category values are the Api's snake-case categories.
import type { Tone } from "@/components/shared/status"

export const AUDIT_CATEGORIES: { value: string; label: string }[] = [
  { value: "cluster_resource", label: "Cluster resources" },
  { value: "workspace_secret", label: "Secrets" },
  { value: "credential", label: "Credentials" },
  { value: "environment", label: "Environments" },
  { value: "docker", label: "Docker" },
  { value: "server", label: "Servers" },
  { value: "cluster", label: "Clusters" },
  { value: "application", label: "Applications" },
  { value: "source_repository", label: "Repositories" },
  { value: "pipeline", label: "Pipelines" },
  { value: "auth", label: "Sign-in" },
  { value: "settings", label: "Settings" },
  { value: "workspace", label: "Workspace" },
]

export const categoryLabel = (category: string) =>
  AUDIT_CATEGORIES.find((c) => c.value === category)?.label ?? category

/** Ranges offered (the Api allows up to 90 days; default 7). */
export const AUDIT_RANGES: { value: string; label: string; days: number }[] = [
  { value: "1", label: "Last 24 hours", days: 1 },
  { value: "7", label: "Last 7 days", days: 7 },
  { value: "30", label: "Last 30 days", days: 30 },
  { value: "90", label: "Last 90 days", days: 90 },
]
export const DEFAULT_AUDIT_RANGE = "7"
export const AUDIT_PAGE_SIZE = 50

export const outcomeTone: Record<string, Tone> = {
  succeeded: "success",
  failed: "danger",
  denied: "warning",
}

/** Actions that read or send a secret value: highlighted in the list. */
export const SENSITIVE_ACTIONS = new Set(["secret.reveal", "credential.use", "pod.exec"])

/** The details JSON as readable text (it only ever names things). */
export const formatDetails = (details: string | null | undefined) => {
  if (!details) return null
  try {
    return JSON.stringify(JSON.parse(details), null, 2)
  } catch {
    return details
  }
}

/** One-line summary of the details for the table: `key: value · key: value`. */
export const summarizeDetails = (details: string | null | undefined) => {
  if (!details) return ""
  try {
    const parsed = JSON.parse(details) as Record<string, unknown>
    return Object.entries(parsed)
      .filter(([, v]) => v !== null && v !== undefined && v !== "")
      .map(
        ([k, v]) =>
          `${k}: ${Array.isArray(v) ? v.join(", ") : typeof v === "object" ? "…" : String(v)}`
      )
      .join(" · ")
  } catch {
    return details
  }
}
