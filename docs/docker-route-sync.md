# Docker route sync

How domain changes reach the proxy (Traefik) on a Docker host. The background mechanism is the outbox: read
[outbox.md](outbox.md) for claims, leases, retries and restarts. The proxy itself (files, certificates, Traefik) is in
[proxy.md](proxy.md).

## In one paragraph

Saving a domain never touches the host. The save stores the domain and, in the same transaction, an outbox message
`docker.route_sync` for the Docker host. The outbox worker claims it and runs `DockerRouteSyncHandler`, which takes the
host's route sync lease and calls `DockerRouteSync.SyncHostAsync`: it rebuilds **every** route file of the host from the
database, removes files nobody owns any more, and records each domain's route status.

## When a message is created

| Change | Where | How |
|---|---|---|
| Add, edit, generate a domain | `DockerAppDomainService` | `EnqueueAsync` in the domain's save |
| Delete a domain (the app's last one too) | `DockerAppDomainService.DeleteAsync` | `EnqueueAsync` in the delete's save |
| "Sync now" | `DockerAppDomainService.SyncAsync` | domains → `pending` + `EnqueueAsync`, one save |
| App apply / uninstall, proxy apply (succeeded) | `DockerAppRunExecutionService.WakeRoutesAsync` | bulk update of domains to `pending`, then `PublishAsync` |
| A domain still `pending` (host was unreachable, a message was lost) | `DockerRouteSyncWorker` (the sweep) | every `Domains:RouteSyncIntervalSeconds` (30 s): one message per host with pending domains and no open message |

The aggregate is the **Docker host**: all changes of one host coalesce into one sync.

```mermaid
sequenceDiagram
    autonumber
    actor U as User
    participant API as DockerAppDomainService
    participant DB as Database
    participant W as OutboxWorker
    participant S as DockerRouteSyncHandler · DockerRouteSync
    participant H as Docker host (SSH)

    U->>API: DELETE /docker-apps/{id}/domains/{domainId}
    API->>DB: delete domain + insert outbox_messages(docker.route_sync, host) (one save)
    API->>W: IOutboxSignal.Notify()
    W->>DB: claim the host's pending messages (processing, locked_until)
    W->>S: HandleAsync(host)
    S->>DB: claim docker_hosts.route_sync_* lease
    S->>H: rewrite route files from the database; remove app-shop.yaml (no domain left)
    S->>DB: route statuses · release the host lease
    W->>DB: messages → processed
```

## What the handler does

1. Host deleted meanwhile → done (nothing to sync).
2. Take the host lease (`docker_hosts.route_sync_owner` / `route_sync_lease_expires_at`, 5 minutes, owner = the claim
   token). Busy → `Retry(5 s)`, not counted as an attempt.
3. `SyncHostAsync` (4-minute timeout):
   - no proxy installed or running → domains `waiting_proxy` (deployed apps) or `inactive`;
   - write `dynamic/timeops.yaml`;
   - per application: not deployed → `inactive`; else join the proxy to its networks, write `app-<name>.yaml` (or
     remove it when no route is left);
   - remove every other `app-*.yaml` (apps that lost their last domain, uninstalled, deleted);
   - record `active` / `failed` per domain, DNS for pending ones, certificate probe.
4. Release the host lease, return `Done`.

Host or proxy unreachable is **not** an exception: the domains stay `pending` with the reason, the message is
processed, and the sweep enqueues the host again after `Domains:RouteSyncIntervalSeconds`. Unexpected exceptions follow
the outbox backoff (`MaxAttempts` 10).

## Why it is safe to run twice

Every sync rebuilds all files of the host from the database and removes the rest, so two runs write the same files.
A user change made during a sync moves the domain's `change_token`; the sync's results for that domain are dropped
(`TrySaveRouteResultsAsync`) and the change's own message runs next.

## Code map

| Piece | Where |
|---|---|
| Enqueue | `Infra/Services/Docker/DockerAppDomainService.cs`, `DockerAppRunExecutionService.WakeRoutesAsync` |
| Handler | `Infra/Services/Docker/DockerRouteSyncHandler.cs` |
| Sync | `IDockerRouteSync` → `Infra/Services/Docker/DockerRouteSync.cs` |
| Sweep | `Api/Workers/DockerRouteSyncWorker.cs` |
| Host lease | `IDockerHostRepository.TryClaimRouteSyncAsync` / `ReleaseRouteSyncAsync` |
| Tests | `FeatureTests/DockerTest/DockerDomainTests.cs` (`DeleteLastDomain_RemovesRouteFile`, `RouteSyncHandler_*`, the route tests); sweep: `FeatureTests/OutboxTest/OutboxTests.cs` (`RouteSyncSweep_*`) |
