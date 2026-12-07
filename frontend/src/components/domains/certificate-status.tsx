import { ToneBadge, type Tone } from "@/components/shared/status"
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover"
import {
  CERT_WARNING_DAYS,
  certLabel,
  certTone,
  daysLeft,
  type CertificateInfo,
} from "@/lib/domain"
import { formatAgo } from "@/lib/format"

const formatDay = (iso: string) =>
  new Date(iso).toLocaleDateString(undefined, { year: "numeric", month: "short", day: "numeric" })

/** "expires in 12 days" under an issued or staging certificate, and "renewal overdue" when the proxy has not renewed it. */
function ExpiryLine({ cert }: { cert: CertificateInfo }) {
  const days = daysLeft(cert.certNotAfter)
  if (days === null || (cert.certStatus !== "issued" && cert.certStatus !== "staging")) return null
  const warn = days < CERT_WARNING_DAYS || cert.certRenewalOverdue
  return (
    <p className={warn ? "mt-1 text-xs text-warning" : "mt-1 text-xs text-muted-foreground"}>
      {days <= 0 ? "expires today" : `expires in ${days} ${days === 1 ? "day" : "days"}`}
      {cert.certRenewalOverdue && " · renewal overdue"}
    </p>
  )
}

/**
 * The certificate the proxy serves for a domain: a badge (opens the details: issuer, expiry, the CA's error and what to
 * do) and the days left. What the proxy serves is probed over TLS; TimeOps never reads a key.
 */
export function CertificateStatus({ cert }: { cert: CertificateInfo }) {
  if (cert.certStatus === "none") {
    return <span className="text-xs text-muted-foreground">{certLabel.none}</span>
  }
  const days = daysLeft(cert.certNotAfter)
  const tone: Tone =
    cert.certStatus === "issued" &&
    ((days !== null && days < CERT_WARNING_DAYS) || cert.certRenewalOverdue)
      ? "warning"
      : certTone[cert.certStatus]
  return (
    <div>
      <Popover>
        <PopoverTrigger
          render={
            <button type="button" className="cursor-pointer" aria-label="Certificate details" />
          }
        >
          <ToneBadge tone={tone}>{certLabel[cert.certStatus]}</ToneBadge>
        </PopoverTrigger>
        <PopoverContent align="start" className="w-80 space-y-2 text-xs">
          <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1">
            <dt className="text-muted-foreground">Status</dt>
            <dd>{certLabel[cert.certStatus]}</dd>
            {cert.certIssuer && (
              <>
                <dt className="text-muted-foreground">Issuer</dt>
                <dd className="font-mono break-all text-subtle-foreground">{cert.certIssuer}</dd>
              </>
            )}
            {cert.certNotAfter && (
              <>
                <dt className="text-muted-foreground">Expires</dt>
                <dd>{formatDay(cert.certNotAfter)}</dd>
              </>
            )}
            {cert.certRenewBy &&
              (cert.certStatus === "issued" || cert.certStatus === "staging") && (
                <>
                  <dt className="text-muted-foreground">Renewal</dt>
                  <dd className={cert.certRenewalOverdue ? "text-warning" : undefined}>
                    {cert.certRenewalOverdue
                      ? `overdue since ${formatDay(cert.certRenewBy)}`
                      : `by ${formatDay(cert.certRenewBy)} (automatic)`}
                  </dd>
                </>
              )}
            <dt className="text-muted-foreground">Checked</dt>
            <dd>{cert.certCheckedAt ? formatAgo(cert.certCheckedAt) : "not yet"}</dd>
          </dl>
          {cert.certError && (
            <p className="font-mono break-words whitespace-pre-wrap text-destructive">
              {cert.certError}
            </p>
          )}
          {cert.certHint && <p className="text-subtle-foreground">{cert.certHint}</p>}
        </PopoverContent>
      </Popover>
      <ExpiryLine cert={cert} />
    </div>
  )
}
