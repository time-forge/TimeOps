# Security rules: rules a system admin edits, on a reusable library (design, 2026-12-17)

Plan items: SEC-40 (rule engine), SEC-45 (rate limit rules), then SEC-42 (allow / block rules) of `docs/security.md`.
Status: agreed 2026-12-17; phase A built (steps 1 to 4); phase B (SEC-42) built,
designed in `2026-12-17-custom-rules-design.md`, which replaces what is said about phase B here.

## Problem

- The sign-in limit (SEC-21) reads its numbers from the configuration: a change needs a restart.
- Other endpoints have no limit, and nobody can allow or block an address from the UI.
- The same protection is useful in other applications; today it would be code inside the Api.

## Scope

| | Phase A (first) | Phase B (SEC-42) | Not planned here |
|---|---|---|---|
| Rules | rate limits by path, method, client IP | allow / block by client IP and host, named IP lists | free-text expressions, regular expressions |
| Action | `block`, `log` (try a rule without refusing anyone) | + `allow` | challenges, "block for N minutes" |
| UI | Settings → Security: Rate limit rules | Access rules, IP lists | workspace rules |

**Rules protect TimeOps itself only.** Requests to deployed applications go from the proxy straight to the application and
never reach TimeOps. Writing rules to the proxy is a separate item (SEC-44).

## Decisions

1. **Two projects in `Core/`, without a database:** `TimeOps.Security` (pure) and `TimeOps.Security.AspNetCore`.
2. **The application brings the rules** (`IRuleSource`). TimeOps stores them in a table of its own, `security_rules`.
3. **The sign-in limit is a rule like the others** (decided 2026-12-17): same table, same list, same middleware, matched by
   path and method. It replaces the endpoint policy of SEC-21. TimeOps creates it (a **system rule**, see below), so a new
   install is protected without anyone writing a rule.
4. **Rules are read from memory, never from the database during a request.** Under attack, the check must cost nothing.
5. **No NuGet publishing yet:** when a second application uses it. Until then the interfaces may change freely.

## Library

```
Core/TimeOps.Security/              no package, no ASP.NET, no EF, no TimeOps project
  Rules/                            RuleDefinition, RuleCondition, RuleMatcher, RuleValidator, RuleSet, IRuleSource
  Network/                          ClientAddress: one spelling per client, the key a limit counts by
  Snapshot<T>                       a value in memory, loaded once and reloaded on demand
Core/TimeOps.Security.AspNetCore/   references TimeOps.Security and the ASP.NET framework only
  Rules/                            AddSecurityRules / UseSecurityRules, RuleMiddleware, RuleRefresher, IRuleCounter
Tests/TimeOps.Security.Tests/       unit tests of both
```

**What belongs here:** what protects incoming requests and outgoing connections, knows no database and nothing of TimeOps.
Candidates to move later, each in a change of its own: forwarded headers (SEC-10), the origin check (SEC-01), the host
filter (SEC-41), the outbound denylist (SEC-43). **What does not:** secrets and the master key, sign-in, roles and
permissions, SSH.

Two projects because `Application` validates rules on save and `Infra` loads them, and neither may reference ASP.NET. Both set `IsAotCompatible`
(no reflection), so a Native AOT application can use them.

```csharp
public sealed record RuleDefinition(
    Guid Id, string Name, RuleKind Kind, RuleAction Action,
    IReadOnlyList<IReadOnlyList<RuleCondition>> Conditions,   // any group, all conditions of the group
    RateLimit? RateLimit);

public sealed record RuleCondition(RuleField Field, RuleOperator Operator, IReadOnlyList<string> Values);
public sealed record RateLimit(int PermitLimit, TimeSpan Window);

public interface IRuleSource { Task<IReadOnlyList<RuleDefinition>> LoadAsync(CancellationToken ct); }  // enabled rules, in order
```

### Conditions

| Field | Operators | Values |
|---|---|---|
| `path` | `in`, `not_in`, `starts_with`, `not_starts_with`, `wildcard` | absolute paths |
| `method` | `in`, `not_in` | HTTP methods |
| `client_ip` | `in`, `not_in` | addresses and CIDR networks, IPv4 and IPv6 |
| `host` (phase B) | `in`, `not_in` | host names; `*.example.com` matches on a dot boundary |

A condition that can be got around is worse than none, so the matcher compares like routing does:

- `wildcard` (added 2026-12-17: workspace ids sit in the middle of most paths): `*` is one whole segment; at the end the path
  before it and everything below, so `/api/*` is `starts_with` `/api`. Part of a segment, `**` and a `*` in another operator are
  refused. No `contains` / `ends with`: they match more than meant.
- Paths ignore case and a trailing slash (`/API/v1/Auth/Login/` is `/api/v1/auth/login`); `starts_with` ends on a segment
  boundary (`/api/v1/builds` does not match `/api/v1/builds-old`).
- IPv4-mapped IPv6 addresses are compared as IPv4. The address is the real client's (SEC-10).
- A client without an address is in no network: `in` does not match, `not_in` does ("everyone but the office" includes it).
- An unknown field or operator makes the rule invalid, never "matches nothing" in silence.

### Rate limits

- A fixed window per rule and client: the IPv4 address, or the /64 network of an IPv6 address (as SEC-21).
- **Every matching rule counts the request**; it is refused when one of them is used up. The order does not matter.
- Refused: `429` with `Retry-After`. Action `log`: the request passes and is logged.
- At most one log line per rule, client and window, so an attack cannot fill the disk.
- The counter's key holds the rule id and its numbers: new numbers start new counters, a new name does not.
- Counters are in memory, per process, as SEC-21. Idle counters are dropped by the framework's partitioned limiter.

### System rules

The catalog `SystemSecurityRules` (Application) declares the rules TimeOps brings; today one, `sign_in`: `POST` on the
sign-in path, 20 requests per 60 seconds, `block`. The start adds the missing ones to the table.

- Name, numbers, action and the switch are edited like any rule's. Switching it off, or to Log only, asks for confirmation:
  only the lockout per account then protects the sign-in.
- Rules people create have none of these limits: created, changed and deleted freely.
- `system_key` is set only by TimeOps, never from a request; the entity refuses the delete, not only the UI.
- **Not deletable, conditions read-only.** The conditions come from the catalog, not from the row (a test compares its path with
  the endpoint's route): a typing mistake or a renamed route cannot leave the sign-in without a limit.
- Not loaded yet, the first load failed, or the row is missing or damaged: the catalog's values apply.

### Snapshot

`Snapshot<T>` holds the last loaded value: loaded at start (after the migrations), reloaded **right after a save** in the same
process and every 30 seconds for other replicas. A failed reload keeps the last value and logs. It holds data, it never
decides who runs what (`.claude/rules/jobs.md` "Coordination").

### Where a shared cache could go later

Everything is in the memory of one process now. Two places can change, independently, without touching the rules, the
matcher or the API:

| | Now | To change | When it is worth it |
|---|---|---|---|
| **The rules** | `Snapshot<T>`, loaded from the database | only the `load` function given to `Snapshot<T>` (or another `IRuleSource`); the middleware keeps reading `Snapshot.Value` | Hardly ever: at most 50 rules, rarely changed; memory is faster than a call over the network on each request |
| **The counters** | the framework's limiter, per process | the registration of `IRuleCounter` (`TimeOps.Security.AspNetCore`; now `InMemoryRuleCounter`), e.g. one backed by Redis | Several replicas: each counts alone, so 20 per minute on 3 replicas lets up to 60 through |

- Not `IMemoryCache` for the rules: its entries expire, so a request would wait for the database, and an expired entry with
  the database down would leave no rules. A snapshot never expires and keeps the last value.
- A shared counter needs an answer for "the cache is down": count in memory again, never refuse everyone.

## Pipeline

```
forwarded headers (SEC-10) → error envelope → access rules (B) → origin check (SEC-01) → rate limit rules (A)
  → UI → authentication → authorization
```

`/healthz` and `/readyz` are never checked: a limit must not make the orchestrator restart TimeOps.

## Database

**`security_rules`** (installation-wide, no `workspace_id`; migration for SQLite and Postgres):

| Column | Type | Notes |
|---|---|---|
| `id` | uuid v7 | |
| `name` | string 100 | unique ignoring case, through `normalized_name` |
| `normalized_name` | string 100 | unique index |
| `system_key` | string 50, null | the flag: set = a system rule (`sign_in`), null = a rule someone created; unique index where not null |
| `kind` | string 20 | `rate_limit`; `access` in phase B |
| `action` | string 20 | `block`, `log`; `allow` in phase B |
| `position` | int | order in the list; decides the result for access rules only |
| `enabled` | bool | |
| `conditions` | string 8000, null | JSON, always read whole, never queried by field; null exactly for a system rule (the catalog has them) |
| `permit_limit`, `window_seconds` | int, null | set exactly when `kind` is `rate_limit` |
| `change_token` | uuid | concurrency token: an edit based on an older read gets 409 |
| audit columns | | created / updated at and by |

No index on other columns: all rules are always read together, at most 50.

**Why not the `settings` table** (the earlier decision in `docs/security.md`): rules are many rows with an order and a switch
each. In one JSON value, two admins editing different rules would conflict, the audit log would only say "rules changed",
and the 16,000 characters of a value would limit the list.

**Phase B** adds `security_lists` (name, networks) and the condition value `list:<id>`.

## TimeOps code

| Piece | Where |
|---|---|
| `SecurityRule` (aggregate), `ISecurityRuleRepository` | Domains / `Infra/Repos` |
| `ISecurityRuleService`, validators (call `RuleValidator`), `SecurityRuleErrors`, mappings | `Application/Features/SecurityRules` |
| `SecurityRuleService` (reloads the snapshot after its save); the `IRuleSource` over the repository | `Infra/Services/SecurityRules` |
| `SystemSecurityRules`, added by a start task after the migrations | `Application/Features/SecurityRules`, `Infra` |
| Removed: the SEC-21 policy, `Auth:LoginRateLimit`, `ISettingsService.GetLoginRateLimit`, `AUTH_RATE_LIMITED` | its tests move to the rule |

`Application` (and through it `Infra`) gets a reference to `TimeOps.Security`, `Api` to both. `Domains` references neither (conditions are a string there).

### API (system admins only, `Policies.SystemAdmin`)

| Method | Route | |
|---|---|---|
| GET | `/api/v1/security-rules` | all rules, in order, and `rulesEnabled` (`Security:RulesEnabled`) |
| POST | `/api/v1/security-rules` | create, at the end |
| PUT | `/api/v1/security-rules/{id}` | change, switch on or off |
| DELETE | `/api/v1/security-rules/{id}` | a system rule: 409 |

Errors: 400 `VALIDATION_FAILED`, 404 `SECURITY_RULE_NOT_FOUND`, 409 `SECURITY_RULE_NAME_TAKEN`, 409 `SECURITY_RULE_LIMIT_REACHED`,
409 `SECURITY_RULE_IS_SYSTEM` (delete, or changed conditions), 409 `CONCURRENCY_CONFLICT`. A refused request: 429 `SECURITY_RULE_RATE_LIMITED` (the rule's name is logged, never returned).

Limits: 50 rules (system rules not counted); 1–5 groups with 1–5 conditions; 1–50 values per condition; 5–10,000 requests per 10–3600 seconds. A rule
needs at least one condition; "everything" is written on purpose as path `starts_with` `/`.

Audit: `security_rule.create`, `.update`, `.delete` with the rule's name and the changed fields.

### UI

Settings gets a tab **Security** (system admins only):

- **Rate limit rules**, "Sign-in attempts" first with a System badge: name, summary ("POST /api/v1/builds · 60 per minute"), action, switch, menu; search by name;
  empty state with Create rule.
- **Create / edit** on a page of its own: name; "When requests match" (field, operator, values, And / Or); requests and
  period; active or not; and the action as two visible choices, each with its effect:
  - **Log only** (selected at first): "Nobody is refused. Check the log, then switch to Block."
  - **Block now**: "Requests over the limit get 429 as soon as you save."

## Not locking yourself out

A rule such as `/` with 5 requests per hour makes the UI unusable, the Security tab included.

- Every rule has a lower bound of 5 requests.
- The editor warns when a rule matches the pages and requests of the UI itself.
- **`TimeOps.Api disable-security-rules`** on the host switches all rules off except the system rules (kept, to repair them); running
  processes follow within 30 seconds. Access to the host is the authorization, as with `reset-password`.
- `Security:RulesEnabled=false` in the configuration ignores every rule but the system rules, which then use the catalog's
  values, for when the command cannot reach the database.
- Phase B also refuses to save a rule that blocks the admin's own current address.

## Tests

- **Library** (unit): every field and operator; path case, trailing slash and segment boundary; IPv4-mapped and /64; And / Or;
  invalid rules; counting over several rules; `log` never refuses; a failed reload keeps the last value.
- **Api** (`SecurityTest/Rules/`, SQLite and Postgres): a saved rule applies without a restart; switching it off frees the
  client; another client is not affected; a forged `X-Forwarded-For` does not help; `admin` and `user` get 403;
  health probes are never limited; the host command; sign-in stays limited after the host command;
  a system rule cannot be deleted; its path is the sign-in endpoint's.

## Steps

1. `TimeOps.Security` with its tests.
2. `TimeOps.Security.AspNetCore` with its tests.
3. Table, repository, service, API, host command; the sign-in limit becomes a system rule.
4. UI.
5. With step 1, in the same change: `AGENTS.md` (layout, dependency rules, `security_rules` as the exception to "one `settings`
   table"), `TimeOps.slnx`, a rule file `.claude/rules/security.md`. With step 3: `docs/database.md`, `docs/api/`, the user guide.

Each step is a commit of its own and leaves TimeOps working.
