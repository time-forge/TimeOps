# System API

Facts about the running TimeOps itself, not about a workspace. Needs a session (`docs/api/auth.md`); every signed-in user
may read it.

| Method | Route | Success | Errors |
|---|---|---|---|
| GET | `/api/v1/system` | `SystemInfoResponse` | 401 `UNAUTHORIZED` |

```jsonc
{
  "version": {
    "number": "0.1.0-dev.5",                          // the release tag without "v"; "0.0.0-dev" outside a release
    "commit": "dbd632b464b3089ee9c58277667e55f3a3386978" // the Git commit of the build; null when the build did not know it
  }
}
```

- The UI shows it at the bottom of the sidebar (`docs/ui.md` "Shell").
- **Only facts every signed-in user may see, and only facts that never change while the process runs.** New facts are
  added as new groups next to `version` (adding a field never breaks a client). Facts for system admins only (database
  provider, platform mode, …) get a route of their own under `/api/v1/system/…` with the system admin policy; values
  that change (health, running work) get their own endpoint too, because they need polling.
- Read once from the Api's assembly (`AssemblyInformationalVersion`: `-p:Version` and `-p:SourceRevisionId` of the
  build, `deploy/docker/Dockerfile`), never from a cache shared by replicas: during a rolling upgrade, two replicas run
  two versions. The answer is `Cache-Control: no-store` like every API answer, so a reload after an upgrade shows the
  new version.
