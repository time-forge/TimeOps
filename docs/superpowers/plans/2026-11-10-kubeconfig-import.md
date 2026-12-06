# Kubeconfig Import Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Add a cluster by pasting a kubeconfig (as in desktop Kubernetes tools), connected directly to the API server.

**Architecture:** An engine helper inspects kubeconfigs (contexts, auth kind, server). `Cluster` gains a source and
encrypted kubeconfig; `IClusterConnector` routes imported clusters to a direct session, server clusters to the SSH
tunnel as today. Runs, plan/apply and the UI work unchanged on top of `IClusterSession`.

**Tech Stack:** .NET 10, KubernetesClient 21.0.8, YamlDotNet, EF Core (SQLite + Postgres), React (Base UI).

**Spec:** `docs/superpowers/specs/2026-11-10-kubeconfig-import-design.md`

## Global Constraints

- Kubeconfig only through `ISecretProtector` (purpose `kubeconfig`); never in responses, logs, errors or step output.
- Kubeconfig ≤ 32000 characters; ciphertext column 64000; `api_server` 500; `context_name` 253.
- `exec` / `auth-provider` users are refused. TLS is verified against the kubeconfig's CA.
- Migrations for both providers (`AddClusterImport`); `docs/database.md` updated. No commits.

## Review Focus

1. A loopback server without `apiServer` → 400 `CLUSTER_API_SERVER_REQUIRED`, never a connection to 127.0.0.1 of the Api host.
2. The kubeconfig never appears in a response, log line or error (including parse errors that quote YAML).
3. Address not in the API certificate → check fails with a TLS hint, cluster recorded unreachable, import still saved.
4. Apply/plan on an imported cluster works end to end (connector routing).
5. Replacing the kubeconfig of a server-created cluster → 400 `CLUSTER_NOT_IMPORTED`.

---

### Task 1: Engine — kubeconfig inspection and context selection

**Files:** Create `backend/Src/TimeOps.Kubernetes/Connection/KubeconfigInspector.cs`; modify `ClusterSession.FromKubeconfig`
(+ `string? context`). Test `Tests/TimeOps.Kubernetes.Tests/KubeconfigInspectorTests.cs`.

**Produces:** `KubeconfigInfo KubeconfigInspector.Inspect(string yaml, string? context)` →
`record KubeconfigInfo(string Context, string Server, bool IsLoopback, bool InsecureTls, IReadOnlyList<string> Contexts)`;
throws `KubeconfigInvalidException` (message without file content). `ClusterSession.FromKubeconfig(yaml, serverOverride, context, handlers)`.

- [ ] Failing tests: `Inspect_K3sYaml_IsLoopbackDefaultContext`, `Inspect_NamedContext_UsesIt`, `Inspect_UnknownContext_ListsAvailable`,
  `Inspect_ExecUser_IsRefused`, `Inspect_NotYaml_MessageHasNoContent`, `Inspect_InsecureSkipTls_IsReported`, `FromKubeconfig_Context_SelectsIt`.
- [ ] Implement (YamlDotNet over the kubeconfig model of KubernetesClient: `KubernetesYaml.Deserialize<K8SConfiguration>`), PASS.

### Task 2: Domain, DB, migrations

**Files:** `Cluster.cs` (`ClusterSource { Server, Kubeconfig }`, `Cluster.Import(...)`, `ReplaceKubeconfig(...)`,
`RecordReachable(version, nodeCount?)`), `ClusterConfiguration.cs`, migrations `AddClusterImport` ×2, `SecretPurposes.Kubeconfig`,
`docs/database.md`. Test: extend `AppRepositoryTests` (`Cluster_Imported_RoundTripsWithoutNodes`).

### Task 3: Import / replace / connect

**Files:** `ClusterContracts.cs` (`ImportClusterRequest`, `ReplaceKubeconfigRequest`, response fields), validators,
`ClusterErrors` (`CLUSTER_KUBECONFIG_INVALID`, `CLUSTER_API_SERVER_REQUIRED`, `CLUSTER_NOT_IMPORTED`), `ClusterService`
(`ImportAsync`, `ReplaceKubeconfigAsync`; check records node count), `Infra/Kubernetes/ClusterConnector` routing
(imported → `IClusterSessionFactory.Create(kubeconfig, server, context)`; server → `SshTunnelClusterConnector`),
TLS/connection errors → `CLUSTER_UNREACHABLE` with a hint, `ClusterEndpoints`, `docs/api/clusters.md`, `docs/kubernetes.md`.
Tests `ClusterImportTests`: `Import_K3sYamlWithApiServer_CreatesReadyCluster`, `Import_LoopbackWithoutApiServer_IsBadRequest`,
`Import_ExecAuth_IsBadRequest`, `Import_Invalid_ErrorHasNoKubeconfigContent`, `Get_NeverReturnsKubeconfig`,
`Import_Unreachable_SavedAsUnreachable`, `ReplaceKubeconfig_UpdatesConnection`, `ReplaceKubeconfig_ServerCluster_IsBadRequest`,
`AppRun_OnImportedCluster_Applies`.

### Task 4: Frontend

`pnpm gen:api` (temp Api on 5055, stop by PID); Clusters "Add cluster" menu (From server / Import kubeconfig), import
dialog (name, kubeconfig editor, API address, context, warnings), `imported` + insecure-TLS badges, API address in list
and overview, node count from API, "Replace kubeconfig" dialog. Checks: `pnpm lint && pnpm typecheck && pnpm build && prettier --check`.

### Task 5: Docs, review

`docs/ui.md`, `docs/roadmap.md` §4 status, `.claude/rules/kubernetes.md` (connector routing, stored kubeconfig rule);
full suite; `convention-reviewer`; whole-branch review (opus); one fix pass.
