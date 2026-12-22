# Assurance case

Why we believe TimeOps meets its security requirements: what it protects, from whom, where the trust boundaries are,
which design principles it follows, how common weaknesses are countered, and what evidence backs this up. The
details of every measure, and what is still open, are in the [security plan](security.md) (items `SEC-xx`). To report
a vulnerability, see [SECURITY.md](../SECURITY.md).

## The claim

An attacker who does not hold a valid TimeOps account (password and, where required, a second factor) or a valid
access token cannot read or change anything TimeOps manages. A signed-in user can read and change only what their
role allows in the workspaces they belong to. The secrets TimeOps holds (SSH keys, sudo passwords, kubeconfigs,
workspace secrets, tokens) never leave it in readable form, except to the server or cluster they belong to, and only
when a permitted user starts the work that needs them.

This holds for an installation that follows the documented setup: HTTPS through a proxy, port 8080 not open to the
Internet, the master key kept apart from the database ([Run TimeOps securely](user-guide/server/hardening.md)).

## What is protected

TimeOps is a control plane: it signs in to other machines. Its security is the security of everything it manages.

| Asset | Why it matters |
|---|---|
| SSH keys and sudo passwords of servers | Root on those servers |
| Kubeconfigs of clusters | Often `cluster-admin` on those clusters |
| Workspace secrets and variables | Passwords and keys of the applications deployed |
| Git and registry tokens | Source code and images of the user's projects |
| The terminal (`/hubs/terminal`) | A root shell on servers and a shell in pods |
| User accounts, sessions, access tokens | The way to all of the above |
| The master key | Decrypts every secret above, together with the database |

## Threat model

| Actor | Can | Must not be able to |
|---|---|---|
| Anyone on the Internet | Reach the proxy and the sign-in page | Sign in without credentials, guess them at speed, read anything, make a signed-in user's browser act for them |
| A signed-in **user** of a workspace | What their role allows in their workspaces | See or change another workspace (they get 404), act beyond their role's permissions, read a secret TimeOps stores back |
| A workspace **admin** | Everything in their workspace, including running commands on its servers by design | Reach other workspaces or installation settings |
| A **system admin** | Everything in the installation, by design | Read the secrets TimeOps stores (credentials, workspace secrets, kubeconfigs) back through the UI or the API: they are write-only |
| An **AI agent** with an access token (MCP) | The read-only tools of its scopes, in its workspaces | Write anything, go beyond its scopes and workspaces, guess tokens at speed |
| A **managed server or cluster**, or a Git repository, chart or registry the user connects | Return data to TimeOps | Make TimeOps run a command, read or write a file, or connect somewhere it should not, through that data |
| Someone with the **database or a backup** only | Read the tables | Decrypt any secret (the key ring is encrypted with the master key, which is not in the database) |
| Someone who changes the **published image** | Push an image elsewhere | Pass it off as a TimeOps release (releases are signed and attested) |

Out of scope, as stated in [SECURITY.md](../SECURITY.md): what an admin can do by design, request floods (the proxy's
job), and setups that ignore the documented deployment.

## Trust boundaries

```
 Browser / AI agent ──(1)──▶ Proxy (TLS) ──▶ TimeOps Api ──(2)──▶ Database (SQLite / PostgreSQL)
                                                  │
                                                  ├──(3)──▶ Servers over SSH (host key pinned)
                                                  ├──(4)──▶ Kubernetes API (kubeconfig, no exec plugins)
                                                  └──(5)──▶ Git, chart repositories, registries (outbound HTTPS)
```

1. **Client to Api.** Everything is untrusted: each request is authenticated (cookie or access token), checked
   against the workspace and the permission it needs, and validated field by field. Unsafe requests from another
   origin are refused; the cookie is `HttpOnly` and `SameSite=Strict`.
2. **Api to database.** Secrets are stored only encrypted (`ISecretProtector`); queries go through EF Core, never
   built as text. The database is not trusted to keep secrets on its own.
3. **Api to servers.** A server's answers are data. Commands run as fixed scripts; values travel as environment
   variables. A changed host key, a weak algorithm or a short RSA key refuses the connection.
4. **Api to clusters.** Kubeconfigs that would run a program (`exec`, `auth-provider`) are refused; manifests and
   chart output are parsed with limits.
5. **Api to the outside.** Only allowed schemes; cloud metadata and other special addresses are refused when
   connecting, on every redirect; downloads are limited in size, depth and time.

TimeOps never accepts a connection from a managed server (it always pulls, [agentless](developer-guide/architecture.md)),
so a compromised server cannot call into it.

## Secure design principles

| Principle | How TimeOps applies it |
|---|---|
| **Least privilege** | Permissions per role and workspace, declared on every endpoint; access tokens limited to workspaces and scopes, MCP tools read-only; the container runs as non-root with every capability dropped |
| **Fail-safe defaults** | Sign-in required on every route; MCP off until enabled; `X-Forwarded-*` ignored unless the proxy is trusted; bad configuration stops the start; an unknown workspace answers 404 |
| **Complete mediation** | Access is decided in one place (`IWorkspaceAccessService`) on every request, including WebSocket hubs; input is checked again in the engine that uses it, so values saved earlier are covered too |
| **Economy of mechanism** | One secret protector, one rule engine for security rules, one resolver for secrets and variables; no agent on servers |
| **Separation of privilege** | Secrets need both the database and the master key; a second factor can be required for everyone; host recovery commands need access to the machine |
| **Least common mechanism** | Each workspace has its own data, Git cache and secrets; nothing in memory decides who runs what (runs are claimed in the database) |
| **Open design** | The code, this document and the [security plan](security.md) are public; no security depends on keeping the design secret |
| **Psychological acceptability** | Secure choices are the defaults; recovery paths are documented ([Run TimeOps securely](user-guide/server/hardening.md)) |

## Common weaknesses countered

| Weakness (OWASP Top 10, CWE) | Countermeasure | Where |
|---|---|---|
| Broken access control (A01, CWE-284, CWE-639) | Workspace and permission checked on every endpoint and hub; ids looked up together with their workspace; outsiders get 404 | [security.md §4](security.md#4-authorization) |
| Cryptographic failures (A02, CWE-327, CWE-311) | Secrets encrypted (AES-256-GCM key ring under the master key); SHA-1, CBC, 3DES and short RSA keys refused for SSH; secrets compared in constant time and created with a secure generator | [security.md](security.md#already-in-place-baseline), [§7](security.md#7-servers-ssh) |
| Injection (A03, CWE-78, CWE-88, CWE-89) | No shell, arguments as a list, values as environment variables, `-` refused at the start of a lone value; EF Core only; YAML through a serializer with limits | [security.md §6](security.md#6-injection-and-input-handling), [secure coding](developer-guide/secure-coding.md) |
| Cross-site scripting (CWE-79) | React escapes text, no raw HTML, link schemes checked, strict CSP | [security.md §1](security.md#1-browser-and-request-forgery) |
| Cross-site request forgery (CWE-352) | `SameSite=Strict` cookie, origin check on unsafe methods and hubs, a GET changes nothing | [security.md §1](security.md#1-browser-and-request-forgery) |
| Server-side request forgery (A10, CWE-918) | Allowed schemes only; metadata and special addresses refused at connect time and on redirects | [security.md §5](security.md#5-inbound-and-outbound-policy) |
| Path traversal and archive bombs (CWE-22, CWE-409) | Paths resolved and checked against the root; entries and sizes limited | [security.md §6](security.md#6-injection-and-input-handling) |
| Authentication failures (A07, CWE-307) | Sign-in rate limit, account lockout, two-factor authentication (can be required), host-only password reset | [security.md §3](security.md#3-authentication-and-sessions) |
| Sensitive data in logs (CWE-532) | Secrets never logged; run output marked sensitive is masked; terminal input and output never stored | [security.md §8](security.md#8-detection-and-audit) |
| Man-in-the-middle on SSH (CWE-295) | Host keys pinned; a changed fingerprint refuses the connection | [security.md §7](security.md#7-servers-ssh) |
| Resource exhaustion (CWE-400, CWE-674) | Limits on length, count, depth and time for everything from outside, YAML depth included | [security.md §6](security.md#6-injection-and-input-handling) |
| Vulnerable and untrusted components (A06, A08) | Dependabot; CI fails on a vulnerable NuGet or pnpm package; base images pinned by digest; image scanned before it is tagged; Actions pinned by commit | [security.md §9](security.md#9-supply-chain-and-ci) |

## Evidence

- **Tests first, attacker tests for security.** A bug fix starts with a failing test; security work writes the
  attacks down as tests and shows them red before the fix ([secure coding](developer-guide/secure-coding.md#test-like-an-attacker)).
  Security tests carry the trait `Category=Security`.
- **Coverage.** About 3,500 backend tests on SQLite and PostgreSQL, line coverage near 98 %, published with every
  release.
- **Continuous checks.** On every pull request and push to `main`: all tests on both databases, frontend lint,
  typecheck and tests, Dockerfile lint, secret scanning over the whole history, and the dependency audit. CodeQL
  analyses every change.
- **Release integrity.** Each release runs every check again, scans the image, and publishes it signed and attested,
  with an SBOM ([verify an image](releases.md#verify-an-image)).
- **Tracked work.** Every risk has an item in the [security plan](security.md) with its status, and a fix records
  the hole, the tests that prove it and what was checked and found safe.

## Known gaps

Open work is listed in the [security plan](security.md) with a status of `[ ]` or `[~]`. The ones that weaken this
case most today:

- re-authentication before sensitive actions (SEC-23) and further session hardening (SEC-24);
- an outbound policy for every connection TimeOps makes, beyond the checks in place (SEC-43);
- the managed proxy cannot yet trust a CDN in front of it, so behind a CDN TimeOps sees the CDN's address (SEC-13);
- one maintainer: changes are not reviewed by a second person, and continuity depends on one account
  ([GOVERNANCE.md](../GOVERNANCE.md#continuity)).
