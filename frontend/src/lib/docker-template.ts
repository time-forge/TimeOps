import type { DockerTemplate } from "@/@types/models"

export type TemplateValues = Record<string, string>

/** The input holding a template's image tag (its options are the suggested versions). */
export const VERSION_INPUT = "version"

/** The category select's "every category" value. */
export const ALL_CATEGORIES = "all"

/** `database` → `Database`. */
export const categoryLabel = (category: string) =>
  category.charAt(0).toUpperCase() + category.slice(1)

/** The category select's items: every category, then the templates' own, in order of appearance. */
export function templateCategoryItems(templates: { category?: string | null }[]) {
  return [
    { value: ALL_CATEGORIES, label: "All categories" },
    ...Array.from(new Set(templates.flatMap((t) => (t.category ? [t.category] : [])))).map((c) => ({
      value: c,
      label: categoryLabel(c),
    })),
  ]
}

/** Values of a new form: each input's default (secrets start empty = generated). */
export function templateDefaults(template: DockerTemplate): TemplateValues {
  return Object.fromEntries(
    template.inputs.filter((i) => i.type !== "secret").map((i) => [i.name, i.default ?? ""])
  )
}

/** Api `details` (`inputs.<name>` → messages) as problems by input name. */
export function templateProblems(details: Record<string, string[]> | null | undefined) {
  const problems: Record<string, string> = {}
  for (const [key, messages] of Object.entries(details ?? {}))
    if (key.startsWith("inputs.")) problems[key.slice("inputs.".length)] = messages.join(" ")
  return problems
}

/** True when a secret input's value is a `${{ secrets.NAME }}` reference (the Api's rule: the whole value, any spacing). */
export const isSecretReference = (value: string) =>
  /^\s*\$\{\{\s*secrets\.[A-Z][A-Z0-9_]{0,99}\s*\}\}\s*$/.test(value)
