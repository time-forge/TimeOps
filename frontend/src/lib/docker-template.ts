import type { DockerTemplate } from "@/@types/models"

export type TemplateValues = Record<string, string>

/** The input holding a template's image tag (its options are the suggested versions). */
export const VERSION_INPUT = "version"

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
