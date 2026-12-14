# Docker application runs: a queue per Docker host

Date: 2026-12-14. Status: agreed with the user, implemented in the same change.

## Problem

A Docker host allowed one **queued or running** run at a time (filtered unique index
`ux_docker_application_runs_active_host`): a second Plan, Apply or Uninstall on the same host was refused with 409
`DOCKER_APP_HOST_BUSY`, and with `DOCKER_APP_SERVER_BUSY` while a provisioning run was queued or running on the host's
server. Setting up several apps meant waiting for each run and clicking again.

Docker itself runs compose projects side by side; the limit is TimeOps' own, and it stays for what runs at the same
time (one compose run at a time per host: networks cut from the address pools, the proxy and shared network, a
provisioning run that may restart Docker, network deletion, the host's load). What changes is that a busy host
**queues** a run instead of refusing it.

## Decisions

- **Every run queues** (plan, apply, uninstall, the proxy's runs, delete with uninstall): a run is always accepted as
  `queued`. Plans queue too, so a plan never reads a host an apply is changing.
- **One running run per host** in the database: the index becomes unique on `docker_host_id` where `status = 'running'`
  (same name). Any number of queued runs per host.
- **The claim decides** (compare-and-swap, `.claude/rules/jobs.md` "Coordination"): the worker takes a queued run only
  when its host has no running run **and** the host's server has no queued or running provisioning run. Two workers
  claiming two runs of one host at once: the index refuses the second (`DbUpdateException` → not claimed).
- **Order**: oldest `queued_at` first (the queued backlog is listed in that order); a run that cannot be claimed yet stays
  queued.
- **Waking the next run**: after a Docker run ends (any status: succeeded, failed, cancelled), and after a provisioning
  run ends, the queued Docker runs are enqueued again; every sweep tick does the same (a lost wake-up only waits for the
  next tick). On start, queued runs are enqueued as before.
- **Cancel**: a queued run becomes cancelled at once (unchanged); a running one stops its compose command (TERM, unchanged)
  and the next queued run on the host starts. A failed run does not cancel the runs behind it.
- **Provisioning keeps its check**: starting a provisioning run on a server whose Docker host has a queued or running
  Docker run is still refused (`RUN_DOCKER_BUSY`); provisioning has its own queue and worker.
- **Unchanged "host busy" checks** (proxy settings, build cache prune, network delete and prune) still refuse while a run
  is queued or running on the host: a queued run will soon use the host the same way.
- `DOCKER_APP_HOST_BUSY` stays in the catalog (those checks); a run start no longer returns it. `DOCKER_APP_SERVER_BUSY`
  is no longer returned (kept in the catalog: codes are never reused).

## API and UI

- `POST …/docker-apps/{id}/runs` always answers `DockerAppRunResponse` (`queued`); 409 busy errors are gone from it.
- The run page and the Runs tab show a queued run as "Queued: waits for the run before it on this Docker host".
- Delete with uninstall waits for its uninstall run as before (its timeout + 60 s); behind other runs it may answer
  `DOCKER_APP_UNINSTALL_STILL_RUNNING` (call again).

## Tests

Integration (SQLite and Postgres): two runs on one host → the second waits, both succeed in order; cancel the running run
→ the next starts; cancel a queued run → skipped, the one after runs; a failed run → the next still runs; a provisioning
run queued on the host's server → the Docker run waits and starts after it.
