import type { DomainCertStatus, DomainDnsStatus, DomainRouteStatus } from "@/@types/models"
import type { Tone } from "@/components/shared/status"

// Labels and tones of a domain's route and DNS state (Docker Domains tab, Domains page).
export const routeTone: Record<DomainRouteStatus, Tone> = {
  pending: "info",
  active: "success",
  failed: "danger",
  waiting_proxy: "warning",
  inactive: "muted",
}
export const routeLabel: Record<DomainRouteStatus, string> = {
  pending: "syncing",
  active: "active",
  failed: "failed",
  waiting_proxy: "waiting for proxy",
  inactive: "inactive",
}
export const dnsTone: Record<DomainDnsStatus, Tone> = {
  not_checked: "muted",
  ok: "success",
  mismatch: "danger",
  missing: "warning",
  proxied: "info",
  skipped: "muted",
}
export const dnsLabel: Record<DomainDnsStatus, string> = {
  not_checked: "not checked",
  ok: "DNS ok",
  mismatch: "DNS elsewhere",
  missing: "no DNS record",
  proxied: "behind a CDN",
  skipped: "no check (sslip.io)",
}

/** Same as the Api's default `Domains:CertificateWarningDays`: an issued certificate ending sooner is shown as a warning. */
export const CERT_WARNING_DAYS = 14
const DAY_MS = 86_400_000

/** The certificate fields every domain response carries (Docker tab, Domains page). */
export type CertificateInfo = {
  certStatus: DomainCertStatus
  certIssuer?: string | null
  certNotAfter?: string | null
  certCheckedAt?: string | null
  certError?: string | null
  certHint?: string | null
  /** The proxy should have renewed the certificate before this. */
  certRenewBy?: string | null
  /** Past `certRenewBy` with the same certificate: the proxy's renewal fails. */
  certRenewalOverdue?: boolean
}

export const certTone: Record<DomainCertStatus, Tone> = {
  none: "muted",
  pending: "info",
  issued: "success",
  staging: "warning",
  failed: "danger",
  not_checked: "muted",
}

export const certLabel: Record<DomainCertStatus, string> = {
  none: "HTTP only",
  pending: "pending",
  issued: "issued",
  staging: "staging",
  failed: "failed",
  not_checked: "not checked",
}

/** Whole days until the certificate ends (negative once expired); null without an expiry. */
export const daysLeft = (notAfter?: string | null, now = Date.now()) =>
  notAfter ? Math.floor((new Date(notAfter).getTime() - now) / DAY_MS) : null
