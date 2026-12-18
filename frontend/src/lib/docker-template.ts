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

/** Values of a new form: each input's default (secrets start empty = generated, or required: typed by the user). */
export function templateDefaults(template: DockerTemplate): TemplateValues {
  return Object.fromEntries(
    template.inputs.filter((i) => i.type !== "secret").map((i) => [i.name, i.default ?? ""])
  )
}

/**
 * The placeholder of a secret field: on edit, empty keeps the current value; on create, empty is generated, except for a
 * required secret (a value only the user has, such as a tunnel token), which the Api refuses empty.
 */
export function secretPlaceholder(
  input: { required: boolean; generate?: number | null },
  editing: boolean,
  stored: boolean
) {
  if (editing) return stored ? "Unchanged (stored encrypted on this app)" : "Unchanged"
  return input.required
    ? "Required: a value or ${{ secrets.NAME }}"
    : `Generated (${input.generate ?? ""} characters)`
}

/** Api `details` (`inputs.<name>` → messages) as problems by input name. */
export function templateProblems(details: Record<string, string[]> | null | undefined) {
  const problems: Record<string, string> = {}
  for (const [key, messages] of Object.entries(details ?? {}))
    if (key.startsWith("inputs.")) problems[key.slice("inputs.".length)] = messages.join(" ")
  return problems
}

/** True when a secret input's value is a `${{ secrets.NAME }}` reference (the Api's rule: the whole value, any spacing). */
export const isSecretReference = (value: string) => referencedSecret(value) !== null

/** The secret a `${{ secrets.NAME }}` value names; null for any other value. */
export const referencedSecret = (value: string) =>
  /^\s*\$\{\{\s*secrets\.([A-Z][A-Z0-9_]{0,99})\s*\}\}\s*$/.exec(value)?.[1] ?? null

/**
 * The secret inputs whose reference still resolves with `available` (the secrets the new groups resolve): an input
 * naming a secret no longer there is dropped (create: empty = generated). Values that are not references stay.
 */
export function keepResolvedReferences(
  secrets: TemplateValues,
  available: { name: string }[]
): TemplateValues {
  const names = new Set(available.map((s) => s.name))
  return Object.fromEntries(
    Object.entries(secrets).filter(([, value]) => {
      const name = referencedSecret(value)
      return name === null || names.has(name)
    })
  )
}
