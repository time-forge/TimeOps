// Source repository rules, mirrored from the Api (TimeOps.Domains SourceRepository).

export const REPOSITORY_NAME_MAX = 63
export const REPOSITORY_URL_MAX = 500
export const REPOSITORY_DESCRIPTION_MAX = 500
export const REPOSITORY_NAME = /^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$/
export const REPOSITORY_NAME_MESSAGE =
  "Lowercase letters, digits and '-', starting and ending with a letter or digit (e.g. platform-charts)."

/** Short commit SHA for display. */
export const shortSha = (sha: string) => sha.slice(0, 7)

/** "authentication_failed" → "Authentication failed". */
export const errorKindLabel = (kind: string) =>
  kind.charAt(0).toUpperCase() + kind.slice(1).replaceAll("_", " ")

/** What to do about a failed test, by error kind (docs/user-guide/repositories.md "Test results"). */
const ERROR_HINTS: Record<string, string> = {
  authentication_failed:
    "Private repositories need a credential with read access (GitHub answers like this when none is set). Check that its token or password is right, not expired, and allowed on this repository.",
  repository_not_found:
    "Check the URL. A private repository also answers 'not found' when the credential cannot see it.",
  revision_not_found: "The branch or tag does not exist in this repository.",
  unreachable: "TimeOps cannot reach the server: DNS, firewall, proxy or TLS certificate.",
  timed_out: "The server did not answer in time. Try again, or check the network.",
  git_missing: "git is not installed where the TimeOps Api runs (Sources:GitPath).",
}

export const errorHint = (kind: string): string | undefined => ERROR_HINTS[kind]
