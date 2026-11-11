/**
 * Workspace secret names: one convention for the platform, UPPER_SNAKE_CASE. Mirrors the backend's
 * `SecretNames.Normalize` (backend/Src/TimeOps.Kubernetes/Secrets/SecretNames.cs, the source of truth):
 * trim → `-`, spaces and `.` become `_` → repeated `_` collapse → upper case → must match `^[A-Z][A-Z0-9_]{0,99}$`.
 *
 * | input          | saved as      |
 * |----------------|---------------|
 * | ` db-password ` | `DB_PASSWORD` |
 * | `db  pass`     | `DB_PASS`     |
 * | `a.b-c`        | `A_B_C`       |
 * | `DB__X`        | `DB_X`        |
 * | `Already_OK`   | `ALREADY_OK`  |
 * | `1KEY`, `mật`, `-x`, `""`, `"   "` | refused (null) |
 */
export const SECRET_NAME_MAX = 100
const SECRET_NAME = /^[A-Z][A-Z0-9_]{0,99}$/

export function normalizeSecretName(input: string): string | null {
  const name = input.trim().replace(/[-. ]/g, "_").replace(/_+/g, "_").toUpperCase()
  return SECRET_NAME.test(name) ? name : null
}

/** The one reference spelling the Api accepts. */
export const secretReference = (name: string) => `\${{ secrets.${name} }}`
