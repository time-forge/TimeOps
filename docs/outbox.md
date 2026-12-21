# Outbox

The outbox is how TimeOps runs background work that a change in the database requires, without losing it when the
process stops and without running it twice at the same time. It is a table (`outbox_messages`), one worker
(`OutboxWorker`) and one handler per message type.

First user: the Docker route sync ([docker-route-sync.md](docker-route-sync.md)). Later: secret "save and apply",
DNS records, webhooks.

## What problem it solves

A request changes data, and something else must happen because of it, for example "rewrite the proxy routes of this
host". Doing that inside the request is slow and fails when the host is down. Doing it in the background needs a
record of "this still has to happen":

- An **in-memory** signal or queue is lost on restart, and a second process (CLI, another replica) never sees it.
- **Status columns on the business rows** (`route_status = pending`) work only while a row exists to carry the flag. A
  delete leaves nothing behind: that is why deleting the last domain of an application used to leave its route file
  on the host.

The outbox stores the "this still has to happen" fact as its own row, **in the same `SaveChangesAsync` as the
change** (transactional outbox). The change and its message are saved together or not at all.

## What it is not

- Not a message bus or pub/sub: there is one handler per type and no subscribers.
- Not a run: user-visible work with logs and steps (provisioning, application runs) stays in the run tables
  ([conventions](developer-guide/conventions.md#runs-and-background-work)).
- Not periodic checks: health and certificate checks are timers over all rows, not messages.

## Table `outbox_messages`

| Column | Meaning |
|---|---|
| `id` | UUID v7 |
| `workspace_id` | The tenant (FK, cascade on workspace delete) |
| `type` | Which handler runs it, e.g. `docker.route_sync` (`OutboxMessageTypes`; never change a released value) |
| `aggregate_id` | What to reconcile, e.g. the Docker host id. The handler reads the current state itself |
| `status` | `pending` → `processing` → `processed`, or `failed` |
| `occurred_at` | When the change happened (oldest groups run first) |
| `next_attempt_at` | Not claimed before this (backoff, "retry later") |
| `attempts` | Claims so far |
| `locked_by` | The claim token: worker id + claim id. Only its holder may renew, complete or release |
| `locked_until` | **The lease.** Past this time the worker counts as dead |
| `processed_at` | When it finished |
| `error` | Last failure or "retry later" reason (never a secret) |

There is no payload: a message only says *what* to reconcile, never *how* it looks now. Add a payload column when a
type really needs one.

## Lifecycle

```mermaid
stateDiagram-v2
    [*] --> pending: EnqueueAsync + SaveChanges (with the change)
    pending --> processing: claim (compare-and-swap)
    processing --> processed: handler returned Done
    processing --> pending: handler threw (backoff) or asked to retry later
    processing --> pending: lease expired (worker died), sweep
    processing --> failed: attempts reached MaxAttempts
    pending --> failed: unknown type, or attempts exhausted
    processed --> [*]: deleted after Outbox:RetentionHours
```

### 1. Enqueue

```csharp
app.RemoveDomain(domainId);
await outbox.EnqueueAsync(app.WorkspaceId, OutboxMessageTypes.DockerRouteSync, app.DockerHostId, ct); // tracked
await apps.SaveChangesAsync(ct);   // domain delete + message: one transaction
signal.Notify();                   // wake the worker now (optional)
```

Every change inserts a row; there is no "already queued" check (that check would race with a claim). Rows of one
(type, aggregate) are **coalesced at claim time** instead.

`IOutbox.PublishAsync` saves a message on its own, for code that changed data with bulk `ExecuteUpdate`s (no unit of
work to join). A crash between the two saves loses that message, so such callers keep a sweep as a safety net.

### 2. Claim: marked at pickup, before any work

The worker marks the messages as taken **before** it calls the handler, in one statement:

```sql
UPDATE outbox_messages
SET status = 'processing', locked_by = @token, locked_until = @now + @lease, attempts = attempts + 1
WHERE type = @type AND aggregate_id = @aggregate
  AND status = 'pending' AND next_attempt_at <= @now
  AND NOT EXISTS (SELECT 1 FROM outbox_messages o
                  WHERE o.type = @type AND o.aggregate_id = @aggregate
                    AND o.status = 'processing' AND o.locked_until >= @now)
```

- Rows updated > 0: this worker owns them. 0: another worker has them, skip.
- All pending messages of the group are claimed at once, so ten changes run the handler once.
- A message inserted **after** the claim stays `pending` and runs next. It is never swallowed by a run that may have
  read the data before it existed.
- One live claim per (type, aggregate), **best effort**: the `NOT EXISTS` is not atomic with another worker's claim
  of *other* rows of the group, so on Postgres two Api replicas could, rarely, both claim part of one group. A single
  Api (SQLite, the default) never does. A handler that must not run twice at once takes a lease of its own (the route
  sync takes the host's `route_sync_*` lease and returns `Retry` when it is busy).
- Plain `UPDATE ... WHERE`: the same on SQLite and Postgres (no `SKIP LOCKED`, no advisory locks).

### 3. Run, with a heartbeat

The handler runs in its own DI scope with `handler.Timeout`. Meanwhile a heartbeat renews `locked_until` every third
of the lease (`Outbox:LeaseSeconds`, default 120 s) through a separate scope. If a renewal finds the claim gone (it
expired and another worker took it), the handler is cancelled.

### 4. Finish

| Handler result | Messages become |
|---|---|
| `OutboxOutcome.Done` | `processed`, `processed_at = now` |
| `OutboxOutcome.Retry(delay, reason)` (e.g. the aggregate is busy) | `pending`, `next_attempt_at = now + delay`, attempt **not** counted |
| Exception or timeout | `pending` with backoff `RetryBase × 2^(attempt − 1)` up to `RetryMax`, or `failed` at `MaxAttempts` |
| Host shutting down | `pending` right away, attempt not counted |

`failed` messages are kept for inspection; `processed` ones are deleted after `Outbox:RetentionHours`.

## When the server restarts mid-run

`locked_until` is the timestamp that answers this. Nothing in memory is needed:

1. A worker claims a message: `processing`, `locked_until = now + 2 min`, renewed every 40 s while it runs.
2. The process dies. Nobody renews the lease.
3. Every round, any worker (the restarted one included) runs the sweep:
   `processing AND locked_until < now` → `pending`, `error = "lease expired"`.
4. The next claim runs it again (`attempts` + 1). After `MaxAttempts` it is `failed`.

Short leases detect a dead worker sooner; the heartbeat keeps a long handler alive, so a short lease is safe.

**Consequence: at-least-once.** A worker that dies after the work but before "processed" leaves the messages to run
again. Every handler must be **idempotent**: read the current state from the database and converge to it (write the
whole file, not "append a line").

## Rules

- **Who runs what is decided only by the claim in the database**, never by a static field, a singleton `lock` or
  `SemaphoreSlim`, or an in-memory set. `IOutboxSignal` only wakes the
  worker; losing it delays work by at most `Outbox:PollIntervalSeconds`.
- Enqueue in the same unit of work as the change whenever there is one.
- Handlers are idempotent, read current state, and never log or store secrets in `error`.
- Never rely on the outbox alone for "one at a time per aggregate". A handler that needs exclusivity takes a lease of its own (the route sync keeps the
  host's `route_sync_*` lease) and returns `Retry` when it is busy.

## Adding a message type

1. Add a constant to `OutboxMessageTypes` (`area.verb`, lowercase, snake_case).
2. Implement `IOutboxHandler` in Infra (`Type`, `MaxAttempts`, `Timeout`, `HandleAsync`), idempotent.
3. Register it in `InfraSetup`: `services.AddScoped<IOutboxHandler, XxxHandler>()`.
4. Enqueue it next to the change, then `IOutboxSignal.Notify()` after the save.
5. Test the handler through the real worker (integration test), and running it twice.

## Settings (`Outbox` section, `ISettingsService.GetOutbox()`)

| Key | Default | Range | Meaning |
|---|---|---|---|
| `PollIntervalSeconds` | 10 | 1–3600 | Idle poll when nothing wakes the worker |
| `LeaseSeconds` | 120 | 15–3600 | Claim lease (renewed every third) |
| `RetryBaseSeconds` | 5 | 1–3600 | First backoff after a failure |
| `RetryMaxSeconds` | 300 | base–86400 | Backoff cap |
| `RetentionHours` | 24 | 1–720 | Processed messages kept |
| `BatchSize` | 20 | 1–500 | Groups per round |

Invalid values stop the start.

## Code map

| Piece | Where |
|---|---|
| Entity, status | `TimeOps.Domains/Entities/OutboxMessage.cs` |
| Repository (claim, renew, complete, release, sweep, cleanup) | `IOutboxMessageRepository` → `Infra/Repos/OutboxMessageRepository.cs` |
| Contracts | `TimeOps.Application/Features/Outbox/IOutbox.cs` (`IOutbox`, `IOutboxSignal`, `IOutboxHandler`, `OutboxOutcome`, `OutboxMessageTypes`) |
| Enqueue, signal | `Infra/Services/Outbox/Outbox.cs` |
| One round | `Infra/Services/Outbox/OutboxProcessor.cs` |
| Loop | `Api/Workers/OutboxWorker.cs` |
| Tests | `Tests/TimeOps.IntegrationTests/FeatureTests/OutboxTest/OutboxTests.cs` |

## Prior art

The pattern is the transactional outbox with a leased work queue: a message stays invisible while a consumer holds it,
reappears when the lease ends without an acknowledgement, and consumers must be idempotent because delivery is at least
once (the same model as a message queue's visibility timeout).
