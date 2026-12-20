/**
 * What a new application's form does after creating it: `draft` only saves it, `plan` starts a plan run, `apply` an
 * apply run (its dry run still lists the changes on the run page). Same for Kubernetes and Docker applications.
 */
export type CreateAction = "draft" | "plan" | "apply"

export const CREATE_ACTION_LABELS: Record<CreateAction, string> = {
  draft: "Create draft",
  plan: "Create & plan",
  apply: "Create & apply",
}
