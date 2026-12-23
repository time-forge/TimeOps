import type { VersionInfo } from "@/@types/models"

/** The version of a build outside a release (`backend/Directory.Build.props`). */
export const DEV_VERSION = "0.0.0-dev"

const RELEASES_URL = "https://github.com/time-forge/TimeOps/releases/tag/v"
const SHORT_COMMIT_LENGTH = 7
// A release version as the release workflow tags it (X.Y.Z, optionally -pre.release), and nothing else in a URL.
const RELEASE_VERSION = /^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$/

export const shortCommit = (commit: string) => commit.slice(0, SHORT_COMMIT_LENGTH)

/** `v1.2.3` for a release; `dev · abc1234` (or `dev`) for a build outside one. */
export function versionLabel({ number, commit }: VersionInfo): string {
  if (number !== DEV_VERSION) return `v${number}`
  return commit ? `dev · ${shortCommit(commit)}` : "dev"
}

/** The GitHub release page of a version; null for a dev build or anything that is not a release version. */
export function releaseUrl(number: string): string | null {
  if (number === DEV_VERSION || !RELEASE_VERSION.test(number)) return null
  return RELEASES_URL + number
}
