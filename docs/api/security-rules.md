# Security rules API

Rules for the requests to TimeOps itself: today rate limits (`docs/superpowers/specs/2026-12-17-security-rules-design.md`).
Requests to deployed applications never pass through them. **System admins only**; everyone else gets 403 `FORBIDDEN`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/security-rules` | `SecurityRuleListResponse { rulesEnabled, clientIp, items }`, system rules first; `clientIp` is the caller's address as the rules see it | |
| POST | `/api/v1/security-rules` | `CreateSecurityRuleRequest` → `SecurityRuleResponse`, added at the end | 400 `VALIDATION_FAILED`, 409 `SECURITY_RULE_NAME_TAKEN`, 409 `SECURITY_RULE_LIMIT_REACHED`, 409 `SECURITY_RULE_BLOCKS_YOU` |
| PUT | `/api/v1/security-rules/{ruleId}` | `UpdateSecurityRuleRequest` → `SecurityRuleResponse` | 400 `VALIDATION_FAILED`, 404 `SECURITY_RULE_NOT_FOUND`, 409 `SECURITY_RULE_NAME_TAKEN`, 409 `SECURITY_RULE_IS_SYSTEM`, 409 `SECURITY_RULE_KIND_FIXED`, 409 `SECURITY_RULE_BLOCKS_YOU`, 409 `CONCURRENCY_CONFLICT` |
| DELETE | `/api/v1/security-rules/{ruleId}` | `204` | 404 `SECURITY_RULE_NOT_FOUND`, 409 `SECURITY_RULE_IS_SYSTEM` |

```json
{
  "name": "Access tokens", "kind": "rate_limit", "action": "log", "enabled": true,
  "conditions": [[
    { "field": "path", "operator": "starts_with", "values": ["/api/v1/auth/tokens"] },
    { "field": "method", "operator": "in", "values": ["POST"] }
  ]],
  "rateLimit": { "permitLimit": 60, "windowSeconds": 60 }
}
```

- **`kind`** (never changes; an update is told apart by `rateLimit`):
  - `rate_limit`: counts matching requests per client. Needs `rateLimit`; `client_ip` is refused when it is saved.
  - `custom`: refuses a matching request at once. `rateLimit` is null. An allowlist is `client_ip` `not_in` and `block`, in
    **one** rule: every rule applies on its own, so two allowlists refuse each other's addresses.
- **`conditions`** are groups: the rule matches when all conditions of any group match.

  | `field` | `operator` | Values |
  |---|---|---|
  | `path` | `in`, `not_in`, `starts_with`, `not_starts_with`, `wildcard` | Paths. Upper and lower case and a trailing slash do not matter; `starts_with` ends on a segment. Only `wildcard` reads `*`: one whole segment (`/api/v1/workspaces/*/builds`), at the end the path before it and everything below (`/api/*`) |
  | `method` | `in`, `not_in` | HTTP methods |
  | `client_ip` (custom rules) | `in`, `not_in` | Addresses and CIDR networks, IPv4 and IPv6 |

  The UI shows `in` / `not_in` with one value as "equals" / "does not equal", otherwise as "is in" / "is not in".

- **`rateLimit`**: requests per client (an IPv6 client is its /64 network) in each fixed window. Every matching rule counts the
  request; it is refused when one of them is used up.
- **`action`**: `block` refuses; `log` refuses nobody. Both log at most one line per rule, client and window
  (a custom rule: minute).
- **`SECURITY_RULE_BLOCKS_YOU`**: a switched-on custom rule with `block` is not saved when it matches the caller's present address
  on a request needed to change it back (the pages, sign-in, the rules; `OwnAccess`). When the address changes later:
  `disable-security-rules` on the host.
- **Limits:** 50 rules of each kind (system rules not counted), 1–5 groups of 1–5 conditions, 1–50 values each, 8000 characters of
  conditions in total, 5–10,000 requests, 10–3600 seconds. The name has no control, invisible or text-direction characters.
- **`isSystem`**: brought by TimeOps ("Sign-in attempts"). Name, action, numbers and `enabled` can change; the conditions cannot
  (send them back unchanged) and it cannot be deleted.
- **`changeToken`** on update: the token read with the rule. Someone saved since → 409 `CONCURRENCY_CONFLICT`. Null skips the check.
- **`rulesEnabled`** is false when the host runs with `Security:RulesEnabled=false`: only the system rules apply, with their
  defaults, whatever the list says.
- A change applies at once in the process that saved it, within 30 seconds in other replicas. New numbers start new
  counters. Counters are in memory, per process: a restart clears them, and replicas count separately.
- `/healthz` and `/readyz` are never limited.
- Audited: category `settings`, `security_rule.create` / `.update` (details `{ fields: [...] }`, names only) / `.delete`.

## A refused request

By a custom rule: `403` `SECURITY_RULE_BLOCKED` on any route, sign-in, hubs and `/mcp` included; a page gets one sentence of plain text.
It is decided before the rate limits, so it is not counted. Connections that are open already go on. By a rate limit:
`429` with `Retry-After` (seconds) and the error `SECURITY_RULE_RATE_LIMITED`, on any route. The rule is named in the log only.

## Error codes

| Code | Status | Meaning |
|---|---|---|
| `SECURITY_RULE_NOT_FOUND` | 404 | No such rule |
| `SECURITY_RULE_NAME_TAKEN` | 409 | Another rule has the name (upper and lower case do not matter) |
| `SECURITY_RULE_LIMIT_REACHED` | 409 | 50 rules of this kind exist |
| `SECURITY_RULE_IS_SYSTEM` | 409 | A system rule: delete, or other conditions |
| `SECURITY_RULE_KIND_FIXED` | 409 | An update with `rateLimit` for a custom rule, or without it for a rate limit |
| `SECURITY_RULE_BLOCKS_YOU` | 409 | The rule would lock out its author; the message names their address |
| `SECURITY_RULE_BLOCKED` | 403 | A custom rule refuses this request |
| `SECURITY_RULE_RATE_LIMITED` | 429 | This request is over a limit; wait `Retry-After` seconds |

Locked out by a rule: [user guide](../user-guide/security-rules-lockout.md).
