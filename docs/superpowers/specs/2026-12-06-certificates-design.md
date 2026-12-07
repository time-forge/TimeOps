# Certificates for domains

Status: design 2026-12-06. Phases C1 (certificate status for automatic certificates) and C1b (switch the proxy's CA) are planned in
`docs/superpowers/plans/2026-12-06-certificate-status.md`; C2 (certificates people upload) and C3 (other ACME
issuers) are designed here and built later. Domains and the proxy: `2026-12-05-docker-domains-design.md`,
`docs/proxy.md`.

## Intent

A domain with HTTPS is only useful when the proxy serves a valid certificate for it. Today TimeOps writes the route
and checks DNS, but cannot tell whether the automatic certificate was issued: a failed issuance (port 80 blocked,
a CDN proxy in front, a CAA record, a rate limit) shows as a browser error while the Domains tab stays green.

Goals:

- **C1 (now):** for every HTTPS domain, show the certificate the proxy actually serves: issued, still pending, failed
  with the reason and a hint, staging, expiring. Recheck on demand; recheck pending ones until they settle; recheck
  issued ones daily.
- **C2 (later):** people use certificates they bought (or an origin certificate from a CDN, or one from a company CA):
  a workspace library, upload, replace, expiry warnings, pick one on a domain.
- **C3 (later):** other ACME issuers (custom directory URL, external account binding), next to DNS-01 / wildcard
  (domains spec D3 / D4).

Non-goals: TimeOps running its own ACME client; reading the proxy's key store (`acme.json`); managing certificates
of databases or other services.

Anti-goals: a private key in a log, a response, a command line or an audit entry; a certificate check that changes
the proxy, restarts it or blocks a run; a change in how existing domains route.

## Lessons from other platforms (summary)

- Per-domain certificate status with stages (waiting → DNS verified → issued; failing for a while, then failed) and a
  manual "check now" is what users rely on; a status without the reason is not enough.
- The common causes are known and can be detected or hinted: DNS not pointing at the host, a CDN proxy in front,
  port 80 closed, a CAA record that does not allow the CA, CA rate limits, the staging CA still selected.
- An uploaded certificate takes precedence over the automatic one, is never renewed by the platform (so expiry
  warnings are required), and its private key is write-only.
- Self-hosted tools that let people upload a certificate usually ask them to switch the domain's resolver to "none"
  and rely on the proxy matching the certificate by name; this is easy to get wrong. TimeOps makes the choice
  explicit per domain and checks that the certificate covers the hostname on save.

## Shared vs per runtime

Certificates are not an engine project: TimeOps does not issue them (the Docker proxy and, later, the cluster's
certificate controller do). What TimeOps does is small and lives in Application / Infra:

| Concern | Shared (`Features/DomainNames`, later `Features/Certificates`) | Docker | Clusters (later) |
|---|---|---|---|
| Probe | `ITlsInspector` (TLS handshake with SNI over a given stream, X.509 read in .NET) + `CertificateClassifier` | `DockerCertificateProbe` (`ICertificateProbe`, unchanged signature): SSH local forward to the host's `127.0.0.1:443` | A connection to the ingress address |
| Status values | `DomainCertStatus`, `CertificateObservation`, `CertificateHints` | Columns on `docker_application_domains` | Columns on `application_domains` |
| Uploaded certificate (C2) | `Certificate` entity (workspace level), `ICertificateService` | Route sync writes the files and `tls.certificates` | A `kubernetes.io/tls` Secret + `secretName` |
| ACME issuer (C3) | Issuer description (directory URL, email, challenge, credential) | Proxy command-line flags | Certificate controller issuer |

## C1: certificate status

### Probe

- `ITlsInspector.InspectAsync(TlsDial dial, string hostname, ct)` (shared): dial, run a TLS client handshake with
  SNI = hostname, accept any certificate (the callback records it and the chain errors), then close. Never sends
  HTTP. Timeout per hostname (5 s).
- Docker: `DockerCertificateProbe` implements the existing `ICertificateProbe` (same parameters: workspace, host,
  hostnames; it replaces the `PendingCertificateProbe` registration). It opens the host's SSH session and dials
  `IRemoteShell.ForwardLocalAsync("127.0.0.1", 443)` (the existing loopback-only forward). Nothing is installed on the host and no tool is needed there (this
  replaces the `openssl s_client` idea of the domains spec).
- Mapping (`CertificateClassifier`, pure):
  - handshake failed / no certificate → `failed` with the error;
  - the proxy's default certificate (subject `TRAEFIK DEFAULT CERT`) or a certificate that does not cover the hostname
    → `pending` (the proxy has none for it yet);
  - issuer contains `(STAGING)` → `staging`;
  - `not_after` in the past → `failed` ("expired");
  - otherwise `issued`.
  "Expiring" is not a status: the response carries `certNotAfter`, the UI and the list filter compare it with the
  warning window.
- `pending` longer than the issue timeout (setting, default 10 minutes since `cert_pending_since`) becomes `failed`.
  The reason is then read from the proxy: a fixed script returns the last proxy log line about that hostname's ACME
  order (hostname as a base64 variable, `docker logs --since`, at most 1000 characters). Proxy log lines hold no keys.
- Hints (`CertificateHints`, the one catalog): DNS not `ok`; CAA records that do not allow the CA (recognised in the CA's
  error text; no CAA lookup); ACME error kinds (`unauthorized` / 404 on the challenge → port 80 or a CDN proxy; `rateLimited`;
  `caa`; `dns`); staging selected on the proxy.

### When it runs

- After each route sync of an application (already wired), as today.
- `DockerCertificateWorker` (new, separate from the route sync worker): every 30 s it probes hosts with HTTPS domains
  that are `pending` (route active) and, once a day, hosts whose last check is older than the recheck interval.
  It never writes route files or touches the proxy.
- "Recheck" on a domain or an application (existing endpoints) also probes.

### Data

`docker_application_domains` gains `cert_issuer` (200), `cert_error` (1000), `cert_pending_since`. The existing
`cert_status`, `cert_not_after`, `cert_checked_at` keep their meaning. Settings (`ISettingsService.GetDomains()`):
`CertificateIssueTimeout` (10 min), `CertificateRecheckInterval` (24 h), `CertificateWarningDays` (14).

### API and UI

- `DockerDomainResponse` gains `certIssuer`, `certError`, `certHint`, `certCheckedAt` (additive).
- New `GET /api/v1/workspaces/{workspaceId}/domains`: every domain of the workspace (Docker now, clusters later) with
  app, host, DNS, route and certificate columns; paged, search, filters `certStatus` and `expiringWithinDays`.
- Domains tab: a Certificate column (badge + "expires in N days"), a popover with issuer, validity, last check, error
  and hint. Sidebar **Networking → Domains** becomes a page (read-only list; a row opens the app's Domains tab).
  **Certificates** stays "soon" until C2.

## C1b: switch the proxy's certificate authority

Staging is chosen at install for tests; moving to production (or back) is the common reason to want new certificates
early. `PUT …/docker-hosts/{hostId}/proxy/certificate-authority` `{ staging }`:

- Same value as today: nothing happens (no run), the proxy response is returned.
- Otherwise: a fixed script moves `acme/acme.json` to `acme/acme-<UTC time>.json.bak` (kept; the login user, else
  `sudo -n`, else exit 96 `DockerFailure.ProxyAcmeUnwritable` with the manual command), the proxy app's template input
  `ca_server` is re-rendered, and an apply run of the proxy starts (the proxy restarts, every domain of the host turns
  pending, certificates are requested from the other CA). Audited `docker.proxy.ca_change`.
- Known race: if the running proxy obtains a certificate between the move and the restart, it writes a new
  `acme.json` from memory; the probe then still shows `staging` and the action can be repeated.

## Renewal overdue (2026-12-07)

The proxy renews by itself (30 days before expiry for 90-day certificates, daily retries) and keeps serving the old
certificate while a renewal fails, so a failing renewal is invisible until the certificate nearly ends. TimeOps warns
early instead of offering a "renew now" (decided 2026-12-07: the proxy's automatic renewal is the path; a forced renew
deletes the old certificate before the new one exists and restarts the proxy for every domain of the host).

- Each probe of an issued or staging certificate stores `cert_renew_by` = expiry − min(30 days, lifetime / 3) +
  `Domains:CertificateRenewalGraceDays` (default 3, 1–20: a few daily retries before warning). `CertificateRenewal`
  (Application) is the one formula; the lifetime comes from the served certificate (`NotBefore` / `NotAfter`).
- Overdue = still issued or staging after `cert_renew_by` (`DockerAppDomain.IsRenewalOverdue`). The certificate check
  then reads the proxy's last ACME log line for the hostname (the same fixed script as a late issue, window since the
  renewal started, at most 31 days) into `cert_error`; the status stays `issued` / `staging`. Without a line:
  "logged no reason". The hint names the cause from that line or the DNS check, else `CertificateHints.RenewalOverdue`.
- API: `certRenewBy`, `certRenewalOverdue` on `DockerDomainResponse` and `DomainListItemResponse`; the Domains list
  filter `renewalOverdue=true`. UI: the certificate badge turns amber, "· renewal overdue" after the days left, a
  Renewal row in the popover; Domains page filter "Renewal overdue".
- Nothing new touches the host: the probe stays read-only, the log read is the existing fixed script.

## Renew one domain early (later, on demand)

The proxy has no "renew now"; it renews about 30 days before expiry and C1 reports a renewal that fails. A per-domain
renew needs the domain's entry removed from `acme.json` on the host (a fixed script; the file never reaches TimeOps)
and a proxy restart, and it counts against the CA's duplicate-certificate limit. When built:
`POST …/domains/{domainId}/certificate/renew` for every certificate source (automatic: renew; uploaded: 409
`DOMAIN_CERT_NOT_RENEWABLE`, "upload a new version"), a confirm dialog naming the restart and the limit, refused within
one hour of the last renew, audited.

API summary: **check** (`POST …/domains/{id}/check`, read-only, any time) is separate from **renew** (changes the
proxy, costs CA quota); replacing an uploaded certificate is `PUT …/certificates/{id}` (one certificate may serve many
domains).

## C2: certificates people upload (later)

- `certificates` (workspace level, `AuditedEntity`): `name` (unique per workspace), `certificate_pem` (leaf + chain,
  public, max 64 KB), `private_key_ciphertext` (`ISecretProtector`, purpose `certificate`), `subject`, `sans_json`,
  `issuer`, `not_before`, `not_after`, `fingerprint_sha256`, `key_algorithm`, `publicly_trusted`.
- Upload validates: PEM parses, key matches the leaf, chain order, not expired, size limits; warns (does not refuse)
  when the chain does not build to a public root (origin and company CAs are allowed, labelled "not publicly
  trusted"). PKCS#12 with a password later.
- Domain: `certificate_id` (nullable). Null + HTTPS = automatic; set = that certificate, no resolver on the router.
  Save refuses a certificate that does not cover the hostname (wildcards per RFC 6125) or has expired.
- Docker delivery: the route sync writes the certificates used by domains of the host to `certs/<id>.crt|.key`
  (600, key decrypted in memory and sent as a base64 variable) and `tls.certificates` in a `certs.yaml`; removes them
  when no domain of the host uses them. Replacing a certificate marks its domains pending.
- API `…/certificates`: list (usage counts), get (no key), create, replace (new PEM + key), delete (409 in use).
  Errors `CERTIFICATE_*`. Audit `certificate.create`, `certificate.replace`, `certificate.delete`.
- UI: Networking → Certificates (list, upload dialog with paste or file, detail sheet with SANs, chain, fingerprint,
  used by, Replace, type-to-confirm delete); the domain dialog gets a Certificate select (automatic / a library
  certificate covering the hostname). Expiry warnings at 30 / 14 / 7 days.

## C3: other ACME issuers (later)

Issuer on the proxy: directory URL, email, optional external account binding (credential kind with key id + HMAC),
challenge HTTP-01 or DNS-01 (D3 / D4). Rendered as proxy command-line flags by the template, like the current resolver.

## Left to the builder

Names of private helpers, the exact hint wording, the popover layout within `docs/ui.md` rules.
