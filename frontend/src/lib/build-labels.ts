// The labels TimeOps writes on every image it builds (backend `BuildLabels`, docs/api/builds.md): keep in step.
export const BUILD_LABEL = "io.timeops.build"
export const WORKSPACE_LABEL = "io.timeops.workspace"
export const REVISION_LABEL = "org.opencontainers.image.revision"

const SHORT_SHA = 12

/** The build that made an image, when TimeOps built it: its id, whether it is in this workspace, its short commit. */
export function builtBy(labels: Record<string, string>, workspaceId: string | undefined) {
  const buildId = labels[BUILD_LABEL]
  if (!buildId) return null
  return {
    buildId,
    sameWorkspace: Boolean(workspaceId) && labels[WORKSPACE_LABEL] === workspaceId,
    commit: labels[REVISION_LABEL]?.slice(0, SHORT_SHA),
  }
}
