import { z } from "zod"

import { isWorkspaceSlug } from "@/lib/workspace-url"

/** The Api's limits (`Workspace`, Create/UpdateWorkspaceValidator); the Api checks again. */
export const WORKSPACE_NAME_MAX = 200
export const WORKSPACE_DESCRIPTION_MAX = 1000
export const WORKSPACE_SLUG_MESSAGE =
  "Start with a letter; use lowercase letters, digits and hyphens; do not end with a hyphen; at most 63 characters."

export const workspaceNameField = z.string().trim().min(1, "Enter a name.").max(WORKSPACE_NAME_MAX)
export const workspaceDescriptionField = z.string().trim().max(WORKSPACE_DESCRIPTION_MAX)
/** Empty allowed (create: the Api makes one from the name). */
export const optionalWorkspaceSlugField = z
  .string()
  .trim()
  .refine((slug) => slug === "" || isWorkspaceSlug(slug), WORKSPACE_SLUG_MESSAGE)
export const workspaceSlugField = z
  .string()
  .trim()
  .min(1, "Enter a slug.")
  .refine(isWorkspaceSlug, WORKSPACE_SLUG_MESSAGE)

/** Error codes the Api reports on the slug field. */
export const WORKSPACE_SLUG_CODES = {
  WORKSPACE_SLUG_TAKEN: "slug",
  WORKSPACE_DEFAULT_SLUG: "slug",
} as const
