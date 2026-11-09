---
paths:
  - "backend/Src/TimeOps.Provisioning/**"
  - "backend/Src/TimeOps.Application/Features/Provisioning/**"
  - "backend/Src/TimeOps.Application/Features/Cluster/**"
  - "backend/Src/TimeOps.Application/Features/Server/**"
  - "backend/Tests/TimeOps.Provisioning.E2E/**"
---

# Provisioning engine rules

Design: `docs/roadmap.md` section 5.

## Boundary

- `TimeOps.Provisioning` references **no** other TimeOps project and no EF Core, ASP.NET, Wolverine, Mapster or
  Scrutor. Allowed: SSH.NET, YamlDotNet, `Microsoft.Extensions.*.Abstractions`, and BouncyCastle through SSH.NET's
  own dependency (`SshKeyGenerator` uses it for ed25519; .NET has none built in).
- The engine never persists anything. It reports step events through `IProvisionReporter`; hosts and
  Application decide where they go (terminal, DB, SignalR).
- Host-specific needs come in through engine interfaces: `IRemoteShell`, `IHostKeyStore`, credentials,
  `IProvisionReporter`.

## Steps, profiles and playbooks

- Terminology: **step** (one idempotent action) → **profile** (steps for one machine) → **playbook** (profiles
  across machines in order). "Plan" means dry-run only (`check_mode`).
- Profiles and playbooks are **YAML data**. Never add a C# class per profile or step.
- Strict parsing: unknown keys, missing required fields and unsupported `apiVersion`/`kind` are errors with the
  file and path in the message. A broken built-in profile fails startup.
- Built-in profiles are embedded resources under `Data/Profiles/`.
- Every step is idempotent: `check` (exit 0 = desired state) → `run`/`upload` only when needed → `check` again.
  A step without `check` must be read-only (e.g. it only produces an `output`).
- Pin versions (k3s, packages) through inputs; never install "latest".

## Remote commands

- Inputs reach commands only as environment variables (`TIMEOPS_INPUT_*`), never by string concatenation.
- `become: true` uses `sudo`; a sudo password goes over stdin (`sudo -S`) and is never logged.
- Outputs marked `sensitive` are masked in logs, step results and error messages.
- Steps that can cut access (firewall, sshd config) set `verifyConnectivity: true`; the engine then proves a
  **new** SSH connection works before continuing. Open the SSH port before enabling a firewall; disable password
  login only after a key login succeeded.
- Every command has a timeout and honours the `CancellationToken`.

## SSH

- `ISshConnector.ConnectAsync(target, expectedFingerprint, …)`: with a fingerprint, any other host key is refused
  during the handshake (`SshFailure.HostKeyMismatch`); without one (test connection only) the key is reported for
  the user to trust. Fingerprints are OpenSSH `SHA256:<base64>`.
- Read-only scripts (facts, metrics) are engine constants sent base64-encoded to `sh`, whatever the login shell.

- Pin host keys on first connect (fingerprint confirmed by the user); refuse when it changes.
- The CLI reads keys from the path in `cluster.yaml` / `CredentialRef`; it never copies key material into the DB.

## Tests

- Engine unit tests (`Tests/TimeOps.Provisioning.Tests`) use fixtures and fake shells; no network, no DB. Test SSH
  keys under `Fixtures/Keys/` are throwaway keys generated for the tests.
- Integration tests replace `ISshConnector` with `FakeSshConnector` (`ServerApiFactory`); a manual check runs
  against `lscr.io/linuxserver/openssh-server` in Docker.
- E2E tests run built-in profiles against a real VM (Multipass/Lima), never against a developer's servers.
