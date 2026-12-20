# Audit API

The workspace's audit trail (`audit_events`, `docs/database.md`): who changed what, when, with which outcome. Read
only; reading it is not audited. Needs a session (`docs/api/auth.md`).

| Method | Route | Query → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/audit-events` | `from?`, `to?`, `category?`, `clusterId?`, `search?`, `cursor?`, `pageSize?` → `AuditEventPageResponse { items, nextCursor }` | 400 `VALIDATION_FAILED` / `AUDIT_CURSOR_INVALID`, 404 `WORKSPACE_NOT_FOUND` |

- **Order**: newest first (`occurred_at`, then id). Keyset paging: pass `nextCursor` as `cursor` for the next (older)
  page; `nextCursor: null` = nothing older in the range. No offsets, no totals (the trail only grows).
- **Range**: always bounded. `to` defaults to now, `from` to 7 days before `to`; at most 90 days (`VALIDATION_FAILED`
  when `from` ≥ `to` or the span is longer).
- **Filters**: `category` (snake case: `cluster_resource`, `workspace_secret` (variables too), `cluster`, `server`, `application`,
  `auth`, `source_repository`, `credential`, `environment`, `docker`, `settings`, `workspace`, `pipeline`), `clusterId`, `search` (contained in the actor name, the
  action or the target name; **case-sensitive** on both providers, ≤ 200). `pageSize` 1–200, default 50.
- `AuditEventResponse { id, occurredAt, category, action, outcome, actorName, actorUserId, clusterId, clusterName,
  targetType, targetKey, targetName, details, traceId }`. `details` is the event's small JSON (names only, never secret
  values); `traceId` matches the server logs.

| Code | Status | Meaning |
|---|---|---|
| `AUDIT_CURSOR_INVALID` | 400 | The cursor was not produced by this API (reload the first page) |
