---
paths:
  - "backend/Src/TimeOps.Kubernetes/**"
  - "backend/Tests/TimeOps.Kubernetes.Tests/**"
  - "backend/Src/TimeOps.Application/Features/Apps/**"
  - "backend/Src/TimeOps.Application/Features/Clusters/**"
  - "backend/Src/TimeOps.Infra/Kubernetes/**"
  - "backend/Src/TimeOps.Infra/Services/Apps/**"
  - "backend/Src/TimeOps.Infra/Services/Clusters/**"
---

# Kubernetes deploy engine rules

Design: `docs/superpowers/specs/2026-11-10-kubernetes-deploy-design.md`; reference: `docs/kubernetes.md`.

## Boundary

- `TimeOps.Kubernetes` references **no** TimeOps project (not Provisioning), no EF Core, no ASP.NET. Allowed:
  KubernetesClient, CliWrap, YamlDotNet, `Microsoft.Extensions.*.Abstractions`.
- The engine never persists anything. It reports through `IApplyReporter`; Infra decides where it goes (DB, SignalR).
- It gets a cluster as a kubeconfig (already decrypted / read) and an optional server URL override. How the API is
  reached (SSH tunnel through a k3s node) is Infra's job (`Infra/Kubernetes/SshTunnelClusterConnector`).

## Rendering

- Charts render with the helm **CLI** (`helm template`) through CliWrap: timeout + cancellation, no shell. Values go
  to a private temp file (0600), deleted afterwards; never on the command line, never logged.
- Chart sources need a pinned version (no "latest").

## Apply

- Server-side apply only: `fieldManager: "timeops"`; plan = the same request with `dryRun=All` (never a write).
- Ownership: label `timeops.io/app=<app id>`, annotation `timeops.io/revision=<n>`. An existing object without the
  label is a conflict unless the application allows adoption.
- Prune and uninstall touch only the application's inventory; **never** a `Namespace` or a
  `CustomResourceDefinition`.
- Existing data keys of an owned Secret keep the cluster's value unless `overwriteSecrets`.
- Logs, step messages, diffs and errors never contain values or Secret data (Secret diffs name keys only).
- Application YAML and Helm values are stored only as `ISecretProtector` ciphertext (purposes `app-yaml` /
  `app-values`, `AppSourceProtection`), on the application and on each run's snapshot (copied as ciphertext). They are
  decrypted in memory for the response and for the renderer; rendered manifests are never stored. Round trips are byte
  exact (no trim, no newline changes); limits are UTF-8 bytes (`Utf8Limit`).
- **Workspace secrets** (`Secrets/` in the engine, no persistence): `SecretPlaceholders` resolves
  `${{ secrets.NAME }}` on parsed YAML scalars only (values: any string; YAML: only `stringData` of `kind: Secret`;
  `$${{` escapes), `SecretNames` is the one UPPER_SNAKE_CASE normalization (mirrored by `frontend/src/lib/secret-name.ts`).
  `ApplyOptions.StoreValues` makes a Secret holding a store value replace the cluster's value; chart-generated values
  keep the preservation rule. `RolloutStamp` writes `timeops.io/secrets-checksum` (hash only) on pod templates that read
  such a Secret; `LeakScanner` reports names, `ValueMask` masks values in every line, message and error. Values are
  resolved by `AppRunExecutionService` before connecting and never stored (runs record `secret_versions` only).
- Kinds without a typed client go through `IClusterSession.Rest` (`KubeRest`: GET / apply / DELETE with the client's
  credentials) and `Discovery` (kind → resource; `Invalidate()` after CRDs are established).
- Application runs: execution in `Infra/Services/Apps/AppRunExecutionService` (Connect → Render → Plan → Apply →
  Wait for health → Prune; uninstall: Connect → Delete → Wait for deletion), run from the run's snapshot; locks: one
  active run per cluster plus the provisioning cross-check (`APP_SERVER_BUSY` / `RUN_CLUSTER_BUSY`).
- `ClusterConnector` routes by `Cluster.Source`. **Server** clusters: the kubeconfig is never stored;
  `SshTunnelClusterConnector` reads it per session (`K3sKubeconfig`, `sudo -n`, plain `sh` for root) and reaches
  127.0.0.1:6443 through `IRemoteShell.ForwardLocalAsync`. **Imported** clusters: the pasted kubeconfig is checked by
  `KubeconfigInspector` (embedded certificate or token only; no `exec`/`auth-provider`/file paths; loopback server needs
  an API address), stored only through `ISecretProtector` (purpose `kubeconfig`), decrypted per session, never returned,
  logged or quoted in an error (parse errors report the exception type only).
- Sessions are always built from the inspector's **minimal copy** (only the checked context, cluster and user;
  `BuildConfigFromConfigObject`), never from the raw file: KubernetesClient matches names case-insensitively and would
  otherwise pick an unchecked entry (e.g. an `exec` user). TLS with a kubeconfig CA checks the chain only, not the host name.

## Tests

- Engine tests use a stub Kubernetes API (`DelegatingHandler`) and a fake helm script; no cluster, no network.
- Integration tests (`ClusterApiFactory`) run the real `SshTunnelClusterConnector` over `FakeSshConnector` and replace
  `IClusterSessionFactory` with sessions over the engine's `StubKubernetesApi` (linked source file) and
  `IManifestRenderer` with `FakeManifestRenderer` (YAML renders for real; charts render a ConfigMap; hold / fail).
