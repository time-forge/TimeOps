# Custom rules: block or allow clients by address (design, 2026-12-17)

Plan item: SEC-42 of `docs/security.md`. Phase B of `2026-12-17-security-rules-design.md`; what is not said here works as there.
Status: agreed and built 2026-12-17 (both steps).

## Goal

A system admin decides who may reach TimeOps at all: only the office and the VPN, or everyone but one address. Today a rule can
only limit how many requests a client sends.

## Behaviour

A **custom rule** is a rule without a number: a request that matches its conditions is refused at once.

| Wanted | Conditions | Action |
|---|---|---|
| Only these addresses (allowlist) | Client IP *is not in* `203.0.113.7, 10.8.0.0/24` | Block |
| Not this address (blocklist) | Client IP *is in* `198.51.100.0/24` | Block |
| Only these addresses, AI agents from anywhere | Client IP *is not in* … **And** Path *does not start with* `/mcp` | Block |

- The allowlist needs no action of its own: "is not in" and Block say it. No rule lets a request through that another one
  refuses, so the order of rules does not matter.
- **One allowlist is one rule.** Two ("not in A", "not in B") refuse A and B both. The form says so.
- Actions: **Log only** (selected at first) and **Block now**.

| | Custom rule | Rate limit rule |
|---|---|---|
| Fields | Path, Method, **Client IP** | Path, Method |
| Numbers | none | requests per period, counted per client address |
| Actions | Block, Log only | Block, Log only |
| Refused with | 403 `SECURITY_RULE_BLOCKED` | 429 `SECURITY_RULE_RATE_LIMITED` |

**Client IP leaves the rate limit form** (decided 2026-12-17): who may come in is a custom rule's question. A rate limit still
counts each address on its own. The Api refuses the field when a rate limit rule is saved. A rule saved with it before keeps
working as it is; the next edit has to remove the condition. The check is made on save, not in the library: there it would
make the old rule invalid, and an invalid rule is left out.

## Approaches

1. **A second kind of rule in the same table (chosen).** Conditions, matcher, snapshot, switch, audit and the way back exist.
2. An address list in `settings`. Smaller, but a second mechanism beside the rules, without paths or Log only.
3. Writing the list to the proxy. Refused clients would never reach TimeOps, but only where TimeOps manages the proxy (SEC-44, later).

## Not locking yourself out

- Saving or switching on a Block rule is refused (409 `SECURITY_RULE_BLOCKS_YOU`) when it matches the admin's own address on one
  of the requests needed to undo it: the pages, sign-in, and reading and changing the rules. The message names the address
  TimeOps sees. Log only is never refused.
- That address can change later (home or mobile connections). The way back exists: `disable-security-rules` on the host, or
  `Security:RulesEnabled=false`.
- `/healthz` and `/readyz` stay open. There is **no exception for loopback**: a proxy on the same host that TimeOps does not
  trust would make every client look like it. (Changes the note in SEC-42.)

## Where it runs

Before the rate limit rules, in the same middleware, so a refused request is not counted. It sees the real client only with
the proxy in `Network:TrustedProxies` (SEC-10), and not behind a CDN in front of the proxy TimeOps installs (SEC-13).

- A connection that is open already (terminal, live log) goes on until it closes; a new one is refused.
- Log: one line per rule, client and minute, with the rule's name, as today.
- A sign-in from a blocked address gets 403 too. Page requests get a short text page instead of JSON.

## Data and code

- **No migration.** `security_rules.kind` gets the value `custom`; `permit_limit` and `window_seconds` stay null, as the columns
  allow today.
- Library: `RuleKind.Custom`, its check in `RuleValidator` (no rate limit), the decision in the middleware.
- Application / Infra: fields per kind, `SECURITY_RULE_BLOCKS_YOU`. The kind of a rule never changes after it is created
  (409 `SECURITY_RULE_KIND_FIXED`).
- 50 rules of each kind.

## UI

Settings → Security: the card **Custom rules** above **Rate limit rules**, each with its list, search and Create rule. Both forms
are built from the same parts (name, conditions, action, status); fields and actions are declared per kind. The custom form
shows the admin's own address next to Client IP.

## Not now

Skip (leave out other rules for some clients; needs an order), blocking for a duration after a rate limit, named address lists,
host name and country as fields, challenges, reading the log in the UI.

## Tests

- Library: allow- and blocklist, IPv4-mapped and IPv6 networks, client without an address, Log only refuses nobody.
- Api, on SQLite and Postgres: every route, page, hub and `/mcp` refused; probes open; a forged `X-Forwarded-For` does not help;
  applies and stops without a restart; own address refused on create, change and switching on; the host command frees it;
  a rate limit rule with Client IP is refused on save, an old one still applies.
- UI: form per kind; browser check in both themes.

## Steps

1. Library and Api. 2. UI and user guide. Each is reviewed and committed on its own and leaves TimeOps usable.
