// Runtime mode of a workspace (docs/superpowers/specs/2026-12-08-settings-table-design.md): which runtime
// sections the menus show. It never hides data: routes and deep links keep working.
import type { RuntimeMode } from "@/@types/models"

export type Runtime = Exclude<RuntimeMode, "all">

/** The Api's default (a workspace that never saved Navigation): Docker; Kubernetes is opt-in. */
export const DEFAULT_RUNTIME_MODE: RuntimeMode = "docker"

export const RUNTIME_MODES: { value: RuntimeMode; label: string; description: string }[] = [
  {
    value: "docker",
    label: "Docker",
    description: "Docker hosts and apps; Kubernetes menus hidden.",
  },
  {
    value: "kubernetes",
    label: "Kubernetes",
    description: "Clusters, apps, environments and charts; Docker menus hidden.",
  },
  { value: "all", label: "All", description: "Docker and Kubernetes menus." },
]

/** True when a section of `runtime` (none = shared) is shown in `mode`. */
export const showsRuntime = (mode: RuntimeMode, runtime?: Runtime) =>
  runtime === undefined || mode === "all" || mode === runtime
