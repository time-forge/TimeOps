---
paths:
  - "backend/Tests/**/*.cs"
---

# Testing rules

- Integration tests run handlers against a real database (SQLite temp file and Postgres, CI matrix). Api tests go
  through HTTP with `WebApplicationFactory` (same as Time).
- One folder per feature under `backend/Tests/TimeOps.IntegrationTests/FeatureTests/{Feature}Test/` with its own
  fixture and xUnit collection definition.
- Test names: `Action_Condition_ExpectedResult` (e.g. `Apply_Cluster_With_TwoServerNodes_ReturnsBadRequest`).
- Cover the success path and every error result a handler or endpoint can return.
- External systems are faked behind their ports (`IRemoteShell`, `IImageBuilder`, `IGitSourceProvider`, ...) or a
  local stub HTTP server. Tests never call real servers, GitHub or registries.
- Control time with a fake `TimeProvider`, never `Thread.Sleep`/`Task.Delay` for timing assertions.
