# Security plan

**To report a vulnerability, see the security policy:
[SECURITY.md](https://github.com/time-forge/TimeOps/blob/main/SECURITY.md)** (private report through GitHub, never a
public issue).

The security work of TimeOps in one list: every item has an id (`SEC-xx`), a reason, a size, what it depends on and a
status. Work through it item by item; a spec, PR or commit names the id it implements.

**Status:** `[ ]` todo · `[~]` in progress · `[x]` done (link the spec or PR) · `~~dropped~~` (with the reason and
the date). **Size:** S small · M medium · L large.

Rules for this file:

- A change that works on an item updates its status here in the same change.
- An item that turns out not to be needed is struck through with the reason, never deleted.
- A new risk found while working gets a new id at the end of its section.
- Reference frame: OWASP ASVS level 2 (requirements) and the OWASP Top 10 (risk classes).

Why it matters: TimeOps holds SSH keys, kubeconfigs (often `cluster-admin`) and every workspace secret, and its
terminal is a root shell on the servers it manages. When a server closes its SSH port to everyone but TimeOps, a
TimeOps sign-in is root on that server. The security of TimeOps is the security of everything it manages.

## Already in place (baseline)

- Secrets: `ISecretProtector` only; Data Protection keys encrypted with the master key (AES-256-GCM); `Encryption__*`
  removed from the environment before helm or git run.
- SSH: host keys pinned, connection refused when a fingerprint changes; user input reaches remote commands only as
  environment variables.
- Git: host `GIT_*` variables cleared, allowed transports only, token as a host-scoped `http.extraHeader` in
  `GIT_CONFIG_*` (never in arguments or URLs).
- Kubeconfig: `exec` / `auth-provider` plugins refused. Chart repositories: link-local (cloud metadata), multicast and
  unspecified addresses refused at connect time.
- Browser: session cookie `HttpOnly`, `SameSite=Strict`; unsafe methods from another origin refused
  (`SameOriginGuard`, `Sec-Fetch-Site`); CSP `script-src 'self'`, `frame-ancestors 'none'`; API responses never
  compressed (BREACH).
- MCP: its own authentication scheme, tokens limited to workspaces and scopes, read-only tools, failed checks limited
  per client IP. Fixed 2026-12-18 (found through code coverage): the limit counted the raw address, so a new IPv6
  address of the same /64 for each guess, or the `::ffff:` spelling of an IPv4 address, was never limited and each one
  added a counter. It now uses the security rules' client key (`ClientAddress.Key`: IPv6 per /64, IPv4-mapped as IPv4);
  tests `McpTest/McpTests.cs` `FailedAttempts_*`.
- Image and Kubernetes manifest: non-root, all capabilities dropped, seccomp `RuntimeDefault`, no service account token
  mounted, helm checked against its sha256; GitHub Actions pinned by commit SHA.

## Decisions taken while planning (2026-12-12)

- **The hub origin check comes first** (SEC-01): small, depends on nothing, and closes the most dangerous path.
- **`AllowedHosts` is not configured on its own.** The instance domain is created in the UI after the Api starts, and
  the built-in host filter reads its list only at start. Host filtering becomes a `host` condition of the inbound
  policy, built from the instance domain (SEC-41). It does not control access (a client sets any `Host` it likes); it
  protects browsers against DNS rebinding and Host header injection.
- **Port 8080 is never published on the Internet.** Everything comes in through the proxy (Traefik); TimeOps trusts
  `X-Forwarded-For` only from the proxy, so it sees the real client IP. Loopback stays allowed as the recovery path
  (SSH tunnel to `127.0.0.1:8080`).
- **One rule engine for inbound and outbound policy** (named lists, Include / Require / Exclude), not separate
  allowlists per feature. Inbound requests are matched on client IP and Host; outbound connections on destination
  domain and resolved IP. A source domain is never matched (reverse DNS is chosen by the owner of the IP).
- **Login rate limiting ships before the allowlist** and stays separate: an allowlisted IP is not exempt from rate
  limits (a raised limit at most).
- **Security is a UI module.** Single values are stored in the `settings` table, rules in a table of their own,
  `security_rules` (changed 2026-12-17, `docs/superpowers/specs/2026-12-17-security-rules-design.md`): configuration
  under Settings → Security (installation; a workspace can only add stricter rules), findings and posture on a Security page. The hard denylist and the recovery
  commands live in host config, out of reach of the UI and the database.
- **No HTML sanitizer for now:** TimeOps stores no rich HTML. Cross-site scripting is handled at output (React escapes
  text, markdown renders no raw HTML, URLs are checked by scheme, CSP); input is validated per field type and rejected,
  never silently cleaned.
- **Security tests stay in the existing test projects** (trait `Category=Security`); a separate test project only when browser, DAST or fuzz tests arrive (SEC-101).

## Suggested order

| Phase | Items | Goal |
|---|---|---|
| 1. Before exposing TimeOps to the Internet | SEC-01, SEC-101, SEC-10, SEC-11, SEC-02, SEC-21, SEC-22, SEC-23 | Close the doors |
| 2. Sessions, process, CI | SEC-24, SEC-100, SEC-80, SEC-81, SEC-102 | Keep them closed |
| 3. Inbound and outbound policy | SEC-40, SEC-45, SEC-41, SEC-42, SEC-43 | Who may come in, where TimeOps may go |
| 4. Injection review | SEC-50 to SEC-58, SEC-104 | One pass per class, each with tests |
| 5. Servers and detection | SEC-60 to SEC-63, SEC-70 to SEC-75 | Harden and watch the managed servers |
| 6. Build, release, deploy | SEC-82 to SEC-86, SEC-90 to SEC-93 | Supply chain and runtime hardening |
| Gate | SEC-30 | Must be done before adding a user you would not give every server |
| Later | SEC-31, SEC-44, SEC-64, SEC-76 | When the product needs them |

## 1. Browser and request forgery

- [x] **SEC-01 Origin check on `/hubs/*`** · S · depends on nothing · done 2026-12-12
  (`Extensions/SameOriginGuard.cs`, tests `SecurityTest/RequestForgery/HubOriginTests.cs`)
  `SameOriginGuard` checks only unsafe methods, but the WebSocket handshake (and SSE, long polling) is a `GET`.
  `SameSite=Strict` still sends the cookie from a same-site sub-domain, so a page on an app TimeOps deployed under the
  same registrable domain could open `/hubs/terminal` with the user's session. Check every method under `/hubs`:
  `Sec-Fetch-Site` first (must be `same-origin`), else `Origin` against `Host`; requests with neither are not browser
  cross-origin requests and pass (they still need the cookie). `Sec-Fetch-Site` first keeps the Vite dev proxy working
  (`changeOrigin` rewrites `Host`, not `Origin`). Tests: foreign origin refused, same origin accepted, no header
  accepted, cross-site `negotiate` refused, for both hubs.
- [x] **SEC-02 `__Host-` session cookie behind TLS** · S · done 2026-12-17 (`Configs/SessionCookieManager.cs`, tests
  `SecurityTest/Authentication/SessionCookieTests.cs`)
  Stops an app on a sibling domain from setting (tossing) the session cookie; a TimeOps on a base domain of its host has
  such siblings. The name follows the request instead of an option: `__Host-timeops.auth` over HTTPS, where the plain
  name is no longer read, and `timeops.auth` over plain http (first access by IP address, development), where
  browsers refuse the prefix. Needs the proxy in `Network:TrustedProxies` (SEC-10); without it TimeOps sees http and
  keeps the plain name. The rename signs everyone on HTTPS out once: say so in the release notes.

## 2. Network edge

- [x] **SEC-10 Forwarded headers: trust the proxy only** · S · done 2026-12-16
  (`Configs/ForwardedHeadersConfig.cs`, tests `SecurityTest/Network/ForwardedHeadersTests.cs`)
  `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` cleared the known proxies, so anyone could set `X-Forwarded-For` and
  `X-Forwarded-Proto`: rate limits and IP rules bypassed, the `Secure` cookie decision faked. Now they count only from
  `Network:TrustedProxies` (host config, CIDR list, empty = nobody); the old switch alone has no effect. `install.sh` fills in
  the subnet Docker gave `timeops_default` (the proxy joins it; a fixed subnet would break existing installs), the
  Kubernetes manifest the k3s pod network. Table per deployment: `docs/releases.md` "Behind a proxy".
  HSTS is not added by the Api: it is already a switch per domain, the instance domain included, applied by the proxy;
  a second header would override a switch that is off. Known limit: the Docker network's gateway address is inside the
  trusted subnet, so a connection that arrives through it (started on the server itself) can still set the headers; SEC-11
  reduces who can reach the port.
- [x] **SEC-11 Port 8080 closed once the domain works** · S · done 2026-12-17 (docs: `docs/user-guide/server/install.md`
  "Close the port")
  Docker published ports bypass ufw. Decided: `install.sh` keeps publishing on `0.0.0.0`, because the first access is by
  IP address, before a domain exists; the user then closes the port in the cloud firewall. The proxy reaches TimeOps on
  the Docker network and does not need it. The Kubernetes Service stays `ClusterIP`. Risk accepted: the first password
  goes over plain HTTP (the guide says to change it), and TimeOps does not notice a port left open. Later: a posture
  check (SEC-74) that inspects the TimeOps container's port bindings.
- [ ] **SEC-12 Absolute URLs from the instance domain only** · S
  Never build a link from `Request.Host` (webhooks, OAuth callbacks, mails later). Today no code does; write it down
  as a rule in [secure coding](developer-guide/secure-coding.md) with the first feature that needs absolute URLs.
- [ ] **SEC-13 Managed proxy behind a CDN** · S · before SEC-42 is used behind a CDN
  The Traefik that TimeOps installs trusts no forwarded header (`timeops-proxy.yaml`), which is the safe default, but
  behind a CDN every client then shows the CDN's address: limits per IP are shared and an IP allowlist cannot work. A
  proxy setting for the CDN's ranges (`forwardedHeaders.trustedIPs`), and the same ranges in `Network:TrustedProxies`.

## 3. Authentication and sessions

- ~~**SEC-20 Setup token**~~ dropped 2026-12-16: whoever installs TimeOps creates the first admin right away. Risk
  accepted: until then, the first visitor of a new install becomes `system admin`.
- [x] **SEC-21 Rate limit for sign-in** · S · depends on SEC-10 · done 2026-12-17
  `/auth/login` is limited per client IP (20 per minute, IPv6 per /64, `429` with `Retry-After`) by the system rule
  `sign_in` of SEC-45 (tests `SecurityTest/Authentication/SignInLimitTests.cs`, `docs/api/auth.md`); system admins change its
  numbers without a restart. Counters in memory are accepted (per process; the lockout itself is in the database).
  No limit per email: the lockout already counts per account, and a second one would be another way to keep someone out.
  Not limited, because it would protect nothing: `/auth/setup` (refused before any hashing once a user exists; before
  that, one request is enough to take it) and `PUT /auth/password` (needs a session, and a wrong password counts towards
  the same lockout as sign-in). Risk accepted: anyone who knows an account's email can keep it locked (5 failures / 5
  minutes); a threshold of 10 would not stop that, since one client may try 20 times a minute.
- [x] **SEC-22 Multi-factor authentication** · M · spec `docs/superpowers/specs/2026-12-17-two-factor-design.md` · done 2026-12-17
  TOTP, with recovery codes (`docs/user-guide/two-factor.md`); a system admin can reset it. Optional, or required for system
  admins or everyone (Settings → Security), enforced on every request of a session and every hub call
  that opens or subscribes to something; a live log that is open already goes on until it is closed (tests
  `SecurityTest/Authentication/TwoFactorTests.cs`, `TwoFactorResetTests.cs`, `TwoFactorRequirementTests.cs`).
  Not part of it: passkeys (the only protection against a fake sign-in page), and access tokens, which need no code (SEC-23).
  `reset-password` on the host also turns it off.
- [ ] **SEC-23 Re-authentication for sensitive actions** · M
  Password (or MFA) again before opening a terminal, revealing or changing a credential, creating an access token,
  changing security rules; valid for a few minutes.
- [ ] **SEC-24 Session hardening** · M · depends on SEC-22
  Shorter lifetime than 14 days sliding, server-side revocation, "sign out everywhere". An open terminal session is
  checked again while it runs, not only when the cookie expires. Done 2026-12-16: locking or deleting a user ends their
  sessions, tokens and terminals at once (`docs/api/users.md`). Open: live updates (run and build logs) a page already
  subscribed to go on after a lock, a delete or a lost role.

## 4. Authorization

- [x] **SEC-30 Workspace membership and role policies** · L · **gate: before adding a user you would not give every server** · done 2026-12-16
  Done: three system roles and workspace members (`docs/superpowers/specs/2026-12-15-workspace-members-design.md`).
  Also done (2026-12-16): permissions per role, enforced (`docs/api/permissions.md`). An outsider gets 404 from every workspace
  endpoint, a member without the permission 403; a write that declares nothing stops the start. Hubs, MCP and access
  tokens follow the same roles. Tests: `SecurityTest/WorkspaceAccess/`, over every endpoint of the route table.
  System admins choose what `user` may do and add roles of their own (Administration → Roles, audited).
  The UI does not hide what a role may not use (decided 2026-12-16): the Api alone decides. Known limit: a
  live log subscription survives the loss of the role until the run ends or the page closes.
- [ ] **SEC-31 Access token limits** · M · later, depends on SEC-40
  Maximum lifetime, allowed client IPs per token.

## 5. Inbound and outbound policy

- [~] **SEC-40 Rule engine** · M · spec `docs/superpowers/specs/2026-12-17-security-rules-design.md` · started 2026-12-17
  Done: step 1, the library `Core/TimeOps.Security` (rules, matching, validation, snapshot) with its tests;
  step 2, `Core/TimeOps.Security.AspNetCore` (middleware, counters, refresh);
  steps 3 and 4, TimeOps uses them: table, API and UI (SEC-45); custom rules by client IP (SEC-42).
  Open: the fields and lists of SEC-41 and SEC-43.
  The spec is the first part (inbound, a library without a database in `Core/`); it replaces "in Application" below.
  Pure code in Application, unit tests only, no UI. Conditions: `client_ip` and `host` (inbound), `domain`, `ip`,
  `port`, `scheme` (outbound), `purpose` (`ui`, `mcp`, `api`, `git`, `chart`, `registry`, `kubernetes`, `ssh`,
  `webhook`), workspace, environment. Named lists (Office, VPN, provider ranges). Include (any), Require (all),
  Exclude (none). Order: hard denylist (host config) → exclusions → inclusions and requirements → default (allow all
  while no inclusion exists). Wildcards match on a dot boundary (`*.example.com` never matches `evilexample.com`);
  values normalized (IPv4-mapped IPv6, lower case, trailing dot, IDN to punycode). Evaluation returns the matching
  rule, for dry runs and the "Test" button.
- [ ] **SEC-41 Host filter from the instance domain** · M · depends on SEC-40
  Allowed hosts = instance domain (database) + loopback + the static `AllowedHosts` of config. No instance domain yet:
  every host is allowed. A domain change accepts the old and the new name until the new route works. `/healthz` and
  `/readyz` are skipped (probes use the pod IP). Cached, invalidated on save, re-read after a short TTL by other
  replicas. Update the coding rule that `AllowedHosts` is host config in the same change.
- [x] **SEC-42 Inbound IP allowlist** · M · depends on SEC-10, SEC-40 · spec `docs/superpowers/specs/2026-12-17-custom-rules-design.md` · done 2026-12-17
  Done: custom rules in the library and the Api (`docs/api/security-rules.md`, tests `SecurityTest/Rules/CustomRuleTests.cs`),
  the UI, Settings → Security → Custom rules (`docs/user-guide/security-rules.md`). Behind a CDN: SEC-13.
  Allow- and blocklists as rules of Settings → Security, for everything or by path (`/mcp`). Log only to try one, a refusal
  to save a rule that would lock out its author, the host command `disable-security-rules`. No exception for loopback: behind
  an untrusted proxy on the same host everyone would have it. User guide: the install flow (8080 private, instance domain,
  optional allowlist, recovery).
- [ ] **SEC-43 Outbound policy (SSRF)** · L · depends on SEC-40
  The hard denylist (`169.254.0.0/16`, `fd00:ec2::254`, link-local, multicast, unspecified) on every outbound path,
  not only chart repositories; allowlists per purpose. Checked at connect time on the resolved address (DNS rebinding)
  and again on every redirect: `SocketsHttpHandler.ConnectCallback` (charts, Kubernetes client, webhooks); SSH resolves,
  checks, then connects to the address; git resolves, checks and pins the address with `http.curloptResolve` through
  `GIT_CONFIG_*`. Engines receive a callback, never a TimeOps reference. Generalizes the chart repository guard.
  Kubeconfigs with `insecure-skip-tls-verify` need an explicit opt-in.
- [ ] **SEC-44 Push IP rules to Traefik** · M · later
  Write the inbound IP rules as a Traefik `ipAllowList` middleware on the instance route (file provider), so refused
  clients never reach the Api. Optional second layer; the Api stays the authority.
- [x] **SEC-45 Rate limit rules** · M · depends on SEC-40 · done 2026-12-17
  Done: table `security_rules`, API (`docs/api/security-rules.md`), sign-in as a system rule, the ways back in
  (`disable-security-rules`, `Security:RulesEnabled=false`); tests `SecurityTest/Rules/`;
  the UI, Settings → Security (`docs/user-guide/security-rules.md`).
  Settings → Security: system admins limit requests by path and method (client IP moved to custom rules, SEC-42), without a restart; the sign-in limit
  (SEC-21) becomes the first rule, created by TimeOps and not deletable. Same spec as SEC-40, phase A.

## 6. Injection and input handling

One review per class: find every place, fix, add tests that send the payloads.

- [x] **SEC-50 SQL injection** · S · done 2026-12-18
  EF Core parameterizes; review every `FromSqlRaw` / `ExecuteSqlRaw` / raw command for string building; a test with
  quotes and comment sequences in names and searches.
  Audit 2026-12-18: no hole. Checked and safe: the one raw statement outside migrations (`InfraSetup`, a constant
  `PRAGMA`); migrations (constant SQL only); no ADO.NET or Dapper; names and searches go through LINQ, so values are
  parameters, and `Contains` is translated without LIKE (`instr` / `strpos`), so `%`, `_` and `\` match only themselves;
  `ListUsingSecretAsync` (UPPER_SNAKE_CASE name, same `Contains`). The `sortBy` of the 8 paged lists cannot be a parameter:
  `OrderByProperty` passes it to `EF.Property`, which looks the name up in the model and quotes the column itself, so a
  name that is not a property fails before any SQL is built. Such a name answers 500 instead of 400 (no data reached, a
  usability bug, not a security one), and any scalar column of the entity can be sorted, hidden ones included: filtered by
  workspace first, secrets encrypted with a random nonce, so the order reveals nothing a member cannot read. Tests in
  `FeatureTests/SecurityTest/Injection/SqlInjectionTests.cs` (`Create_NameWithSqlSyntax_IsStoredAndReadBackAsText`,
  `List_SearchWithSqlSyntaxOrWildcards_MatchesOnlyTheLiteralText`, `AuditList_SearchWithWildcardsOrQuotes_MatchesOnlyTheLiteralText`,
  `List_SqlInSortField_RunsNoSql`), green on SQLite and Postgres.
- [x] **SEC-51 Command and argument injection** · M · done 2026-12-17
  Audit Provisioning, Docker, Builds, Sources and Kubernetes against the environment-variable rule. Argument injection
  too: values that start with `-` (`--upload-pack`, `-o`) passed to git, helm, docker or ssh; use `--` and validate
  names. Tests with `;`, `$( )`, backticks, newlines and leading dashes.
  Found and fixed: the chart name of a Helm repository application reached `helm template` unchecked, so `--set-file=x=<path>`
  put a file of the TimeOps host into the rendered manifests. `ChartRules` now checks it in the renderer (applications
  already stored included), the Api validator and the form. The `helm` provisioning module refuses a `chart_ref` starting with
  `-`. No other hole found in the five engines. The patterns behind command values end with `\z`; some others (host names,
  secret names, template ids, colours) still end with `$`, which accepts one trailing newline: no way into a command found.
  Rules for new code: [secure coding](developer-guide/secure-coding.md).
- [x] **SEC-52 Template injection** · M · done 2026-12-18
  `${{ secrets.NAME }}` resolves in one pass (a secret value containing `${{ ... }}` is never expanded again);
  template inputs (`{{ inputs.x }}`) are escaped for the YAML or compose context they land in; `helm template` of
  untrusted charts runs without plugins or cluster lookups.
  Audit 2026-12-18: no hole. **Docker template inputs:** `DockerTemplateRenderer` replaces `{{ inputs.NAME }}` inside
  parsed string scalars in one pass (a regular expression with an evaluator, never run again) and doubles `$`, so a value
  with a line break, quotes, `: `, an anchor, an alias, a tag, another input or `${{ secrets.X }}` / `${VAR}` stays one
  literal string, in the rendered file and in the host's (`DockerTemplateRendererTests.Render_HostileTextInput_StaysOneLiteralString`,
  12 cases; red with the `$` doubling off or a second pass). **Docker secret values** go only to the env file, escaped by
  `ComposeEnvFile` (`$$`, quotes, line feeds; checked against real compose by `RealDockerTests`): a value holding a
  reference, a variable or a new line is one value (`EnvFile_SecretValueWithAReferenceOrALine_IsOneEscapedValue`; red
  with the `$` escape off). **Kubernetes:** values are substituted before helm with every `${{` of a value handed on as
  `$${{`, so the second pass over the rendered manifests resolves only the chart's own references
  (`SecretPlaceholdersTests.ValuesThenRender_RoundTrip_ResolvesOnlyTheChartsReferences`, `SubstituteValues_KeepEscaped_EscapesEveryOpening`;
  both red with the escape off). **helm:** `helm template` without a shell, the chart checked by scheme (http(s)
  repositories, `oci://`, a local chart from a snapshot), value files resolved inside the snapshot (no URL), the
  arguments fixed (`HelmTemplateRendererTests` asserts the exact list), so no plugin scheme and no server-side flag is
  reached; a probe with helm 4 and a reachable `KUBECONFIG` showed `lookup` returns `{}` without a connection.
  Not covered: a chart that runs `tpl` on a value renders `{{ }}` written in that value (a secret's value included); the
  chart decides that, as for any value.
- [x] **SEC-53 Header, log and terminal escape injection** · S · spec `docs/superpowers/specs/2026-12-18-terminal-escapes-design.md` · done 2026-12-18
  CR/LF rejected in values that become headers (tokens in `http.extraHeader`); structured logging only; the terminal
  and log viewers ignore OSC 52 (clipboard writes) and check OSC 8 links.
  Audit 2026-12-18: **hole** in the run log. Its filter listed what it removed and let through the 8-bit forms xterm
  reads (`U+009B` CSI, `U+009D` OSC), CSI with intermediates (`ESC[!p`) and an OSC left open, which swallowed every later
  line; step names were not filtered at all, and a colour such as `ESC[8m` (hidden text) carried over to the next lines.
  A server could rewrite a line above ("FAILED" into "ok") or hide the rest of a step. Fixed in `logLineForDisplay`
  (`frontend/src/lib/terminal-output.ts`: keeps only `ESC[<digits ; :>m`, removes every other sequence whole in both
  forms, an open string to the end of the line, then every C0 and C1 control) used for lines and step names, and a reset
  at the end of every line. **Hole** in the Api's console log: control characters in a log value (remote errors from
  SSH, git, helm) reached stdout, so `docker logs` / `kubectl logs` in a terminal honouring OSC 52 could write the
  admin's clipboard, clear the screen and print a forged line at column 0, or overwrite a line with `\r`. Fixed in
  `SafeConsoleFormatter` (default layout, control characters written as `\u001B`, a line feed keeps the indent; a host
  may still choose `json`). Tests in `frontend/src/lib/terminal-output.test.ts`, `frontend/src/components/runs/run-log.test.tsx`,
  `SecurityTest/Injection/SafeConsoleFormatterTests.cs`; with each check switched off on purpose its tests turn red.
  Checked and safe: the Git token header (`GitRunnerTests.Build_TokenOrUserWithLineBreak_StaysOneHeaderLine`: inside the
  Base64 of the Basic value), download names in `Content-Disposition`
  (`ServerFileTests.Download_NameWithLineBreakOrQuote_StaysInsideTheHeader`: encoded by ASP.NET), no other header built
  from outside values, all 87 log calls with constant templates, OSC 52 (xterm.js 6 has no handler without the clipboard
  addon), OSC 8 links in the interactive terminal (xterm.js 6 ignores every non-http(s) link unless a `linkHandler`
  allows it, and asks before opening; `terminal-view.test.tsx` checks it on the real xterm, so a handler or an upgrade
  that changes it turns red), logs shown in the DOM (React writes text). The interactive terminal writes output
  as it is on purpose.
- [x] **SEC-54 Cross-site scripting** · S · spec `docs/superpowers/specs/2026-12-18-xss-design.md` · done 2026-12-18
  Check that no `dangerouslySetInnerHTML` or `innerHTML` appears, markdown renders no raw HTML, every dynamic `href` is
  checked by scheme. Validators reject control and bidirectional characters (`U+202E`) in names and descriptions.
  `X-Content-Type-Options: nosniff` and `Cache-Control: no-store` on API responses.
  Audit 2026-12-18: **hole** in names, descriptions and emails people type (workspaces, servers, clusters, credentials,
  secrets, variable groups, source repositories, Docker hosts, access tokens, environments, users, security rules,
  provisioning profile name, description and step names). They took `U+202E` and the other bidirectional controls,
  zero-width and tag characters and C0/C1 controls: a credential named `invoice\u202Efdp.exe` reads as another name in
  lists, pickers and the audit, ESC sequences reach logs, a NUL answered 500 on Postgres. **Hole** in API responses: no
  `nosniff` and no `no-store` on `/api`, `/hubs`, `/openapi` and `/mcp`. Fixed in `DisplayTextValidator` (Core, by Unicode
  category: no `Cc`, `Cf`, `Zl`, `Zp`, `Cn`, `Co` or lone surrogate; only the emoji joiner `U+200D`; line breaks and tabs
  in descriptions), used by the validators (`DisplayTextValidationExtensions` `.SafeName()` / `.SafeDescription()`), `RuleValidator` and
  `ProfileYaml`; and in `ApiResponseHeaders`. Tests in `SecurityTest/Injection/XssTests.cs`, `DisplayTextValidationTests.cs`,
  `TimeOps.Security.Tests/Input/DisplayTextValidatorTests.cs`, `RuleValidatorTests` (`Validate_NameWithBidiOrInvisibleCharacter_IsRefused`),
  `UserTests` / `SetupTests` (`*EmailWith*`), `frontend/src/components/shared/markdown.test.tsx`, `frontend/src/lib/chart.test.ts`;
  with each check switched off on purpose its tests turn red, and React still escapes markup in names (the rule guards
  how a name reads, not script). Checked and safe: no raw HTML sink in the UI, markdown without raw HTML (links
  `http(s)`, images `https` only), chart links and icons through `httpUrl` / `chartIconUrl`, server file downloads as
  `application/octet-stream` attachments, the UI's CSP; fields with a strict pattern (slugs, DNS labels, role, group and
  repository names) already refused these characters. Values stored before stay; saving them again asks for a fix.
- [x] **SEC-55 Path traversal and archive extraction** · S · spec `docs/superpowers/specs/2026-12-18-path-traversal-design.md` · done 2026-12-18
  Snapshot extraction, build contexts, any upload or file path: review the guards (`..`, absolute paths, symlinks out
  of the root), tests with crafted archives.
  Audit 2026-12-18: **hole** in Git snapshots. Each symlink's target was checked as text, but the system follows links
  on the way, so two links that are each "inside" can lead out together (`up -> ../..`, `leak -> up/../../../etc/hosts`):
  a repository could make helm or the YAML source read any file of the TimeOps host (database, other workspaces'
  snapshots). Fixed in `SnapshotExtractor`: `..` only at the start of a link's target, and every link resolved on disk
  after extraction (loops and chains over 40 links refused). Tests in `TimeOps.Sources.Tests/CheckoutTests.cs`
  (`Checkout_Symlink*`); with either check switched off on purpose, the chain tests still fail to get through. Checked and safe: build contexts (links packed, never followed; context resolved with links), chart
  archives (only two files read, size caps, nothing written), compose and proxy file names (fixed patterns). Server
  files: by design the user reaches the whole server with the login user's rights; names without `/` or `..`.
- [ ] **SEC-56 Manifest scope** · M
  Plain YAML and charts can create cluster-scoped resources or resources in other namespaces. Decide the policy (show
  in the plan with a warning, or restrict to the application's namespace unless allowed) and check it at plan time.
- [x] **SEC-57 Parsing limits** · S · spec `docs/superpowers/specs/2026-12-18-parsing-limits-design.md` · done 2026-12-18
  YAML and JSON: strict parsing, no type tags, size and depth limits on every request body and stored document.
  Audit 2026-12-18: **holes** in every YAML reader. `YamlStream` builds its tree recursively: 6 000 nested `[` (12 KB)
  in application YAML, Helm values, a compose file, a resource edit or a kubeconfig, or 3 000 in a profile's module
  arguments, overflowed the stack and **killed the Api** (.NET cannot catch it), from a validator on save or from a chart
  through `helm template` in the run worker; an alias bomb of 493 bytes took 16 s and 8 GB in `ManifestParser`, and every
  walk of a shared node (`SecretPlaceholders`) repeated it; `helm template`'s output was read whole (out of memory).
  Fixed in `YamlLimits.Load` (`TimeOps.Kubernetes/Manifests`), the one way to build a YAML tree (`new YamlStream()` /
  `new Parser(` anywhere else fails `Conventions/YamlLoadingTests`): an `IParser` wrapper counts on each event, before the
  tree goes deeper, depth (100), nodes of the stream (1 000 000) and nodes aliases add (100 000, the whole stream), and
  refuses an alias whose anchor is not complete before it (forward, into its own open node, or another document's:
  `YamlStream` resolves those into an uncounted bomb or a cycle); a refusal is a `YamlException`, answered like invalid
  YAML. `KubeconfigInspector` checks the text through it before typed reading. `ProfileParser`: `WithMaximumRecursion`
  (100, kept equal by a test) and a walk of each module's values refusing a cycle and more than 100 000 values once
  expanded. `HelmCli` reads stdout up to `Kubernetes:MaxOutputBytes` (64 MiB; more stops helm) and stderr up to the error
  length. Kestrel's body limit is 1 MiB (`RequestLimitsConfig`; the file upload raises its own). Tests in
  `Kubernetes.Tests/YamlLimitsTests`, `ParsingLimitsTests`, `HelmTemplateRendererTests`, `Provisioning.Tests/ProfileParserTests`,
  `SecurityTest/Injection/ParsingLimitsTests`, `DockerTest/DockerComposeParsingLimitsTests`, `GitSourceLayoutTests`,
  `Conventions/YamlLoadingTests`; with each check switched off on purpose its tests fail (depth and kubeconfig: the test
  host dies of the stack overflow). Checked and safe: JSON bodies (System.Text.Json depth 64 → 400), type tags (typed
  deserializers refuse unresolved tags), `ChartIndex` (typed, no `object` value, skips unknown nodes without recursion),
  the event parser itself (no recursion, linear time), cluster API answers (depth 64, caught). Manifests 65–100 levels
  deep pass `YamlLimits` but would make `JsonSerializer.Serialize(Body)` throw: no code does that today.
- [ ] **SEC-58 Prompt injection through MCP** · S
  Logs and resources returned to agents are data: keep tools read-only, mark tool output as untrusted, require a
  confirmation step when write tools arrive.
- [ ] **SEC-104 Malformed YAML answers 500** · S
  Found with SEC-57 (2026-12-18), no crash: a complex or alias key (`? [a] : b`) throws `InvalidCastException` in
  `ManifestParser.ToJson`, a non-text `metadata.name` or `apiVersion` throws `InvalidOperationException` in `ToManifest`,
  and an unclosed flow sequence (`a: [1, 2` then a new key) makes YamlDotNet's scanner throw `InvalidOperationException`
  instead of a `YamlException`. Validators and `ResourceEdit` catch only `ManifestFormatException` / `YamlException`: a
  save answers 500 and a run fails with an internal error. Refuse them as invalid YAML (400) in the parsers.
- ~~**NoSQL injection**~~ dropped 2026-12-12: TimeOps queries no document database (MongoDB templates are deployed
  apps, not TimeOps storage).
- ~~**LDAP injection**~~ dropped 2026-12-12: no LDAP. Revisit with SSO.
- ~~**XPath / XML injection**~~ dropped 2026-12-12: TimeOps processes no XML.

## 7. Servers (SSH)

- [x] **SEC-106 Modern SSH algorithms only** · S · done 2026-12-22
  SSH.NET offered SHA-1 key exchanges (`diffie-hellman-group1-sha1`: 1024 bits) and signatures (`ssh-rsa`), CBC and 3DES
  ciphers and SHA-1 MACs by default, so a server offering only those was accepted (proved against OpenSSH by
  `RealSshTests`). Now every connection goes through `SshAlgorithms.Restrict` (`SshNetConnection`), and RSA keys under
  2048 bits are refused, the server's host key during the handshake and the user's key on save and on every connection
  (`SshKeyInspector.Load`). Tests: `SshAlgorithmsTests`, `SshKeyInspectorTests`, `RealSshTests`
  (`Connect_ServerOfferingOnlyWeakAlgorithms_IsRefused`, `Connect_RsaHostKeyShorterThan2048Bits_IsRefused`). Users:
  `docs/user-guide/servers.md` (OpenSSH 7.4 or newer). TOTP keeps HMAC-SHA1: RFC 6238 and every authenticator app use it,
  and HMAC is not affected by SHA-1 collisions.
- [ ] **SEC-60 Profile `ssh-hardening`** · M
  Keys only (`PasswordAuthentication no`, `KbdInteractiveAuthentication no`), `PermitRootLogin no`, `AllowUsers`,
  modern algorithms, `MaxAuthTries`, forwarding off (on for the TimeOps user through `Match User` if the SSH tunnel is
  reused). Never lock out: check key login first, `sshd -t` before reload, keep the session, roll back on a timer
  unless a new connection confirms.
- [ ] **SEC-61 Profile `ssh-access` (source allowlist)** · M · depends on SEC-40
  ufw and `AllowUsers user@cidr` from named lists, IPv6 included, the address the server sees for TimeOps
  (`SSH_CONNECTION`) always added, same rollback as SEC-60.
- [ ] **SEC-62 TimeOps on its own host** · S
  Docs (and later the profile): `sshd` listens on the Docker bridge gateway of a fixed subnet only, TimeOps connects to
  that address, k3s API and kubelet ports never public. Signing in to TimeOps is then root on that host.
- [ ] **SEC-63 Credential hygiene** · S
  Key credentials preferred over passwords, key age shown, rotation flow; posture checks in SEC-74.
- [ ] **SEC-64 SSH certificate authority** · L · later
  TimeOps signs short-lived user certificates per run or terminal session (`source-address`, principals, no
  forwarding); servers trust the CA through `TrustedUserCAKeys`; host certificates replace first-use host keys.

## 8. Detection and audit

- [ ] **SEC-70 Audit coverage** · M
  Sign-ins (success and failure, with client IP), terminal open and close, credential reveal, token creation, security
  rule changes, policy denials.
- [ ] **SEC-71 Security alerts** · M · depends on notifications
  Sign-in from a new IP or device, a new admin, a new access token.
- [ ] **SEC-72 SSH sign-in watcher** · M
  A leased worker reads `journalctl -u ssh` after a stored cursor on every server (agentless, pulled): sign-ins not
  from TimeOps or an allowed list, unknown users or keys, brute force, a broken cursor (logs removed).
- [ ] **SEC-73 File integrity** · S
  Hashes of `authorized_keys` (every user), `/etc/passwd`, `/etc/sudoers*`, compared with the previous read.
- [ ] **SEC-74 Security page** · L · depends on SEC-70, SEC-72
  Posture checks with a score (TLS, MCP exposed, 8080 public, password SSH, insecure kubeconfigs, `cluster-admin`
  kubeconfigs, master key backed up) and the findings list; warnings also on the server and cluster pages.
- [ ] **SEC-75 Drift and unmanaged resources** · L
  Docker hosts: containers, images, volumes owned by no TimeOps app, image digest changed, privileged containers,
  `docker.sock` or host root mounts, `docker events` between polls. Clusters: workloads without TimeOps labels in its
  namespaces, other field managers in `managedFields`, new `cluster-admin` bindings, privileged pods; k3s audit logging
  enabled by the profile. Acknowledge / ignore through the rule engine.
- [ ] **SEC-76 Runtime detection and admission templates** · M · later
  Falco as a Docker / cluster template (alerts read from its logs, pulled), Pod Security Admission labels on namespaces
  TimeOps creates, a Kyverno template (allowed registries, signed images, no privileged pods).

## 9. Supply chain and CI

- [x] **SEC-80 Pull request workflow** · S · done 2026-12-22
  Backend tests on SQLite and Postgres, frontend lint and typecheck, `dotnet list package --vulnerable`, `pnpm audit`,
  CodeQL, secret scanning. The release workflow is today the only one that runs tests.
  2026-12-19: secret scanning done as SEC-86 (Gitleaks in `ci.yml` and `release.yml`).
  Done 2026-12-22: `ci.yml` runs on every pull request and on pushes to `main` (not for docs-only changes), with
  `pull_request`, never `pull_request_target`, so a fork's code gets a read-only token and no secrets. New job
  `dependency-audit`: `dotnet list package --vulnerable --include-transitive` fails on any finding (the command itself
  exits 0, so its report decides), `pnpm audit --audit-level high` on high and critical. Its first run found
  YamlDotNet 18.1.1 (GHSA-r5w3-c3gf-w53h, high: recursive node hashing exhausts the stack, so a crafted YAML could stop
  the process); raised to 18.1.2. CodeQL runs as GitHub's default setup (repository settings, Code security), on
  pushes and pull requests.
- [x] **SEC-81 Dependency update bot** · S · done 2026-12-19
  NuGet, pnpm, GitHub Actions, Docker base images (Cargo went with the desktop app, dropped 2026-12-19).
  Done: `.github/dependabot.yml` (weekly, grouped, 3 to 7 days of cooldown; packages bound to .NET 10, TypeScript 6 and
  Node 22 get no major version), alerts and security updates on in the repository settings; CI on its pull requests by
  hand (automatic runs turned off 2026-12-19, too many; on again for every pull request since 2026-12-22, SEC-80). First catch: YamlDotNet 18.1 brought a depth limit of its own, one below
  `YamlLimits.MaxDepth` (SEC-57) and with an exception callers do not expect; `YamlLimits.Load` now sets it one above.
- [x] **SEC-82 Image integrity** · M · started 2026-12-19 · done 2026-12-22
  Base images pinned by digest, image scan in the release, SBOM and provenance, keyless signing (cosign).
  2026-12-19: the three base images of `deploy/docker/Dockerfile` are pinned by tag and digest (Dependabot proposes the
  new digest when a tag moves). Image scan in the release (Trivy 0.77, after the smoke test,
  before any tag): a CRITICAL finding with a fix stops the release, CRITICAL and HIGH are listed on the summary page.
  First scan (before helm 4.3.3): no CRITICAL; 10 HIGH, all in the Go code of the bundled helm (stdlib, x/net), 8 still in
  helm 4.3.3, the newest release; nothing HIGH in the Debian packages or the .NET libraries. Still to do: SBOM and
  provenance, signing.
  2026-12-22: in `release.yml`, BuildKit attaches an SBOM and the full build provenance (`mode=max`) to each
  architecture's image; the job `manifest` signs the multi-arch digest with cosign (keyless, the run's OIDC identity;
  `id-token: write` on that job only, no key to keep) and adds a GitHub build attestation, also attached to the release
  as `timeops-X.Y.Z.sigstore.json`. How to check: [releases](releases.md#verify-an-image). The release also runs the
  dependency audit of SEC-80 now. 2026-12-22: the release also attaches the provenance alone as
  `timeops-X.Y.Z.intoto.jsonl` (the signed in-toto envelope of the bundle), and NuGet restores are locked:
  `packages.lock.json` per project (with the image's `linux-x64` / `linux-arm64`), locked mode on CI and in the
  Dockerfile; a changed hash fails with NU1403 (tried by editing one). Checked on `v0.1.0-dev.2`: `gh attestation verify` and `cosign verify` pass (SLSA
  provenance v1 naming `release.yml` at the tag and its commit; the signature in the transparency log), and both refuse
  another repository or identity; the SBOM (SPDX 2.3) and the BuildKit provenance are readable for each architecture.
- ~~**SEC-83 Desktop release integrity**~~ dropped 2026-12-19: the desktop app was dropped ([roadmap](roadmap.md)).
  It was: signed `SHA256SUMS`, updater key in a protected environment with approval, Developer ID signing on macOS.
- [~] **SEC-84 Repository protection** · S · started 2026-12-19
  Release secrets in protected GitHub environments, branch protection on `main`, signed tags.
  2026-12-19: ruleset on the default branch (restrict deletions, block force pushes; no pull request or status check
  required) was saved but not enforced while the repository was private. 2026-12-22: the repository is public, and
  the ruleset `Protect main` is enforced. The branch `badges` stays out of it (CI force-pushes it). Still to do:
  protected environments for the release secrets, signed tags; a required status check (CI) once pull requests are
  the way changes reach `main`.
- [x] **SEC-85 Known advisory: `ws` through `@microsoft/signalr`** · S · done 2026-12-19
  Used only on Node (the browser has its own WebSocket), so not reachable; override to `>=7.5.14` for a clean audit.
  Done 2026-12-19: `overrides` in `frontend/pnpm-workspace.yaml` (`ws@<7.5.14: ^7.5.14`, resolves 7.5.15), with the
  same floors for `cross-spawn` (`<7.1.1: ^7.1.2`) and `minimatch` (`>=10 <11.0.8: ^11.0.8`), both through eslint,
  and `vite` raised to `^8.3.8`; `pnpm audit` finds nothing. The desktop shell's crates (`glib`) went with the desktop
  app (dropped 2026-12-19).
- [x] **SEC-86 Secrets in the git history** · S · done 2026-12-19
  Before the repository goes public, every commit is searched for secrets, and every release and CI run searches again.
  Audit 2026-12-19 (Gitleaks 8.30): **one real key**, a development `Encryption:MasterKey` that had been in
  `backend/Src/TimeOps.Api/appsettings.json` for a day. It is no longer in the history, and it opens nothing: every
  installation sets its own master key ([releases](releases.md#run-the-image); rotating one: SEC-92).
  The 12 other findings are test values (fixture SSH keys, the test master key, made-up
  passwords, the RFC 6238 TOTP key). Done: `.github/scripts/gitleaks.sh` (pinned version, checksum checked, output
  redacted) as the job `secret-scan` of `ci.yml` and `release.yml` (a finding tags no image); accepted findings by
  fingerprint in `.gitleaksignore`, each group with its reason. Checked in a Linux container: the repository scans
  clean, a planted GitHub token in a scratch clone fails the job.

## 10. Deployment hardening

- [ ] **SEC-90 Container hardening** · S
  Read-only root file system with an `emptyDir` / tmpfs for `/tmp`, resource limits, a fixed Docker subnet.
- [ ] **SEC-91 Kubernetes manifest** · M
  NetworkPolicy (ingress from the ingress controller only, egress to what TimeOps needs), the `cluster-admin` service
  account optional and in its own file, how to narrow it to namespaces, token rotation.
- [ ] **SEC-92 Master key operations** · M
  A rotation procedure; docs on encrypting Kubernetes Secrets at rest or using an external store; keep the key apart
  from backups. Limit to state plainly: the master key protects backups and a stolen database, not a host where root
  is already lost.
- [x] **SEC-93 Operator hardening guide** · S · done 2026-12-22
  User guide: TLS, 8080 private, UI on its own domain, MCP only when needed,
  recovery paths (provider console, SSH tunnel, `reset-password`, `reset-access-rules`).
  Done: [Run TimeOps securely](user-guide/server/hardening.md), linked from the install page and the user guide: a
  checklist (HTTPS on a domain, port 8080 closed, a hostname of its own, two-factor required, security rules, MCP off
  or limited, master key apart from the backups, image verification, updates) and a table of the ways back in (SSH
  tunnel, `disable-security-rules`, which replaced the planned `reset-access-rules`, `reset-password`, the provider's
  console, a new server from the backup).

## 11. Process and tests

- [x] **SEC-100 `SECURITY.md`** · S · done 2026-12-22
  Threat model: roles and what each can already do, in scope / out of scope, intended behaviour, how to report.
  Done: `SECURITY.md` (how to report, response times, in and out of scope) and [assurance case](assurance-case.md)
  (assets, threat model per role, trust boundaries, design principles, weaknesses countered, evidence, known gaps).
- [x] **SEC-101 Security test layout** · S · with SEC-01 · done 2026-12-17
  Trait `Category=Security` (`TestTraits.cs`) on every security test, engine tests included (`dotnet test --solution TimeOps.slnx
  --filter-trait "Category=Security"`). What protects the whole installation is in
  `backend/Tests/TimeOps.IntegrationTests/FeatureTests/SecurityTest/{Area}/`; the security of one feature stays next to its
  other tests. The rule: [testing](developer-guide/testing.md). A folder for a new area comes with its first test. A project of its own
  (`TimeOps.SecurityTests` over a shared `TimeOps.Testing`) only for browser, DAST or fuzz tests.
- [x] **SEC-105 Property-based tests for hostile input** · S · done 2026-12-19
  `frontend/src/lib/hostile-input.fuzz.test.ts` (fast-check, 5 000 random inputs per rule, part of `pnpm test`) for what
  stands between outside text and the browser: `safeRedirect`, `httpUrl` / `chartIconUrl`, `logLineForDisplay`.
  **Hole** found: `safeRedirect` compared text, but the browser drops tabs and line breaks and resolves dot segments, so
  `/login?redirect=/%09/evil.com` or `/.//evil.com` passed as a path of this origin (open redirect after signing in; not
  tried end to end in a browser). Fixed: the address is read with `URL` and must keep the origin, with no path that starts
  with `//`. Tests: `frontend/src/lib/redirect.test.ts`, red on the old code. Client only: the Api never redirects to an
  address from a request.
- [ ] **SEC-102 Scan-style tests** · M · depends on SEC-101
  Every endpoint requires a session unless allowlisted (read from `EndpointDataSource`); every endpoint and hub refuses
  an id of another workspace. New endpoints are covered without a new test.
- [ ] **SEC-103 A regression test per fixed vulnerability** · ongoing
  In `SecurityTest/Regressions/`, named after the item or advisory.
