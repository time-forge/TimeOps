/** The one reference spelling the Api accepts. Names follow `normalizeSecretName` (lib/secret-name.ts). */
export const variableReference = (name: string) => `\${{ vars.${name} }}`

export const VARIABLE_VALUE_MAX_BYTES = 4000

// eslint-disable-next-line no-control-regex -- control characters are what this rejects
const CONTROL = /[\u0000-\u0008\u000b-\u001f\u007f-\u009f]/

/**
 * Why the Api refuses a value, or null. Mirrors `VariableValidation.VariableValue`
 * (backend/Src/TimeOps.Application/Features/Variables/Validators/VariableValidators.cs, the source of truth).
 */
export function variableValueProblem(value: string): string | null {
  if (value === "") return "Enter a value."
  if (new TextEncoder().encode(value).length > VARIABLE_VALUE_MAX_BYTES)
    return `At most ${VARIABLE_VALUE_MAX_BYTES} bytes.`
  if (CONTROL.test(value)) return "No control characters other than tab and line feed."
  if (value.includes("${{"))
    return "A variable cannot contain ${{. To combine it with a secret, write both references in a Secret's stringData."
  return null
}
