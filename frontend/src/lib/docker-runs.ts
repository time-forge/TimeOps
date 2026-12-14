// Docker application runs queue per Docker host (spec 2026-12-14-docker-run-queue-design): one runs at a time, the
// others wait in the order they were started.
export const QUEUED_RUN_NOTE =
  "Queued: waits for the runs before it on this Docker host (one at a time, in the order they were started)."
