# Docker container detail and networks Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A container detail page (Overview / Logs / Exec) for any container of a Docker host, and a read-only Networks page.

**Architecture:** Two new Docker API reads in `TimeOps.Docker` (`InspectContainerAsync`, `ListNetworksAsync`), exposed through
`IDockerContainerService.GetAsync` and a new `IDockerNetworkService`, two GET endpoints; frontend routes under
`/docker-hosts/$hostId/` reusing `DockerContainerLogs`, `DockerContainerShell` and the list's action confirmations.

**Tech Stack:** .NET 10, FluentResults/FluentValidation, xunit v3 integration tests with `FakeDockerApi`; React, TanStack Router/Query, shadcn on Base UI.

**Spec:** `docs/superpowers/specs/2026-12-10-docker-container-detail-and-networks-design.md`

## Global Constraints

- Never deserialize or return `Env`, `Cmd`, `Entrypoint`, `Args`, or health-check output.
- No magic strings: Docker API paths, labels and kinds as constants.
- No commits: changes stay uncommitted for the user's review.
- Reads are not audited.

## Review Focus

- A daemon body carrying `Config.Env` with a secret → the response JSON never contains it (test in Task 1).
- A container name that is not a valid `ContainerRef` → 400 (Task 1).
- A container removed between list and detail → 404 `DOCKER_CONTAINER_NOT_FOUND`, page shows "gone" (Tasks 1, 3).
- Built-in networks (`bridge`, `host`, `none`) and `timeops-network` → kinds Docker / TimeOps (Task 2).
- A stopped container → Exec disabled, Logs not live (Task 3).

---

### Task 1: Container inspect (backend)

**Files:** `Src/TimeOps.Docker/DockerClient.HostObjects.cs`, `DockerModels.cs`, `DockerClient.cs` (operation name);
`Contracts/Docker/DockerHostObjectContracts.cs` (+ `DockerContainerContracts.cs` request); `Application/Features/Docker/IDockerContainerService.cs`,
`Validators/DockerContainerValidators.cs`; `Infra/Services/Docker/DockerContainerService.cs`; `Api/Endpoints/DockerContainerEndpoints.cs`;
tests `FeatureTests/DockerTest/DockerHostObjectTests.cs`, fake `Infrastructure/Fakes/FakeDockerApi.cs`.

**Produces:** `GET …/docker-hosts/{hostId}/containers/{container}` → `DockerContainerDetailResponse` (spec fields), operation `GetDockerContainer`;
`IDockerContainerService.GetAsync(Guid workspaceId, Guid dockerHostId, GetDockerContainerRequest request, CancellationToken ct)`.

- [ ] Fake inspect returns a fuller body (Image, Config { Image, Env: ["SECRET=leak-me"], Cmd: ["--password=leak-me"], Labels }, State { Status, Health { Log: [{ Output: "leak-me" }] } }, HostConfig { RestartPolicy, Memory, NanoCpus }, Mounts).
- [ ] Tests: `Container_Get_ReturnsDetailsWithoutSecrets` (fields + no "leak-me" in raw body), `Container_Get_Missing_ReturnsNotFound`, `Container_Get_InvalidName_ReturnsBadRequest`, `Container_Get_UnknownHost_ReturnsNotFound`.
- [ ] Implement, run tests on SQLite and Postgres.

### Task 2: Networks (backend)

**Files:** `Src/TimeOps.Docker/DockerClient.HostObjects.cs` (+ `NetworkSettings.Networks` on the container list), `DockerModels.cs`;
`Contracts/Docker/DockerHostObjectContracts.cs`; `Application/Features/Docker/IDockerNetworkService.cs`, `DockerOwnership.cs`;
`Infra/Services/Docker/DockerNetworkService.cs`; `Api/Endpoints/DockerNetworkEndpoints.cs`; tests + fake `GET /networks`.

**Produces:** `GET …/docker-hosts/{hostId}/networks` → `DockerHostNetworkListResponse { Items: DockerHostNetworkResponse[] }`, operation
`ListDockerHostNetworks`; `DockerManagedKind.Docker` (built-ins); TimeOps-owned label → `DockerManagedKind.Instance`.

- [ ] Tests: `Networks_List_ShowsOwnersAndAttachedContainers`, `Networks_List_UnknownHost_ReturnsNotFound`.
- [ ] Implement, run tests.

### Task 3: Frontend

**Files:** regenerate OpenAPI types; `services/api/docker-service.ts`, `hooks/api/use-docker.ts`, `@types/models/docker.ts`;
`routes/_app/docker-hosts/$hostId/containers.tsx` → `containers/index.tsx` + `containers/$container.tsx`; `networks.tsx`;
`components/docker/docker-container-actions.tsx` (shared confirm + run); host sidebar nav; `components/docker/managed-by-badge.tsx` (Docker kind).

- [ ] List: name link, row Logs / Exec.
- [ ] Detail: header + actions, tabs Overview / Logs / Exec, 404 state.
- [ ] Networks page.
- [ ] `pnpm lint && pnpm typecheck && pnpm build`.

### Task 4: Docs

`docs/ui.md`, `docs/roadmap.md`, `docs/user-guide/docker-apps.md`, spec status → built.
