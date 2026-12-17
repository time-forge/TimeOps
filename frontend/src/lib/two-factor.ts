import { z } from "zod"

/** Which second factor the user types: the app's code, or a recovery code when the phone is not at hand. */
export type SecondFactorMode = "app" | "recovery"

/** Sign-in answers it for the right password of a user with two-factor on. */
export const TWO_FACTOR_REQUIRED = "AUTH_TWO_FACTOR_REQUIRED"

/** Every request but those of the account answers it (403) while a required two-factor setup is missing. */
export const TWO_FACTOR_SETUP_REQUIRED = "AUTH_TWO_FACTOR_SETUP_REQUIRED"

/** Below this the page asks for new recovery codes. */
export const FEW_RECOVERY_CODES = 3

const APP_CODE = /^\d{6}$/
const withoutSpaces = (code: string) => code.replace(/\s/g, "")

/** The app's code; apps show it as "123 456", the parsed value has no spaces. */
export const appCodeSchema = z
  .string()
  .transform(withoutSpaces)
  .refine((code) => APP_CODE.test(code), "Enter the 6 digits shown in the app.")

/** What is wrong with a typed second factor, or null. The Api decides whether it is the right one. */
export function secondFactorProblem(mode: SecondFactorMode, code: string): string | null {
  if (mode === "app") return appCodeSchema.safeParse(code).error?.issues[0]?.message ?? null
  return code.trim() ? null : "Enter a recovery code."
}

/** The field of the request the typed code belongs to. */
export const secondFactorRequest = (mode: SecondFactorMode, code: string) =>
  mode === "app" ? { code: withoutSpaces(code) } : { recoveryCode: code.trim() }
