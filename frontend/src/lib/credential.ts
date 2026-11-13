// Credential rules, mirrored from the Api (TimeOps.Domains Credential, Application CredentialConsumers).
import type { CredentialKind } from "@/@types/models"

export const CREDENTIAL_NAME_MAX = 200
export const CREDENTIAL_DESCRIPTION_MAX = 500
export const CREDENTIAL_USERNAME_MAX = 200
export const CREDENTIAL_PASSWORD_MAX = 1000
export const CREDENTIAL_TOKEN_MAX = 2000
export const CREDENTIAL_PRIVATE_KEY_MAX = 8000
export const CREDENTIAL_PASSPHRASE_MAX = 500

export const CREDENTIAL_KIND_LABEL: Record<CredentialKind, string> = {
  username_password: "Username & password",
  ssh_key: "SSH key",
  token: "Token",
}

/** Every kind, in the order the create dialog offers them. */
export const CREDENTIAL_KINDS: CredentialKind[] = ["username_password", "ssh_key", "token"]

/** Kinds a server can log in with. */
export const SERVER_CREDENTIAL_KINDS: CredentialKind[] = ["ssh_key", "username_password"]

/** Kinds a Git repository (HTTPS) can log in with. */
export const GIT_CREDENTIAL_KINDS: CredentialKind[] = ["token", "username_password"]

/** Usage type → label for "Used by". */
export const CREDENTIAL_USAGE_LABEL = {
  server: "Server",
  source_repository: "Repository",
} as const
