---
paths:
  - "backend/Src/TimeOps.Provisioning/**"
  - "backend/Src/TimeOps.Application/Features/Provisioning/**"
  - "backend/Src/TimeOps.Application/Features/Cluster/**"
  - "backend/Src/TimeOps.Application/Features/Server/**"
  - "backend/Tests/TimeOps.Provisioning.E2E/**"
---

# Provisioning engine rules

Design: `docs/roadmap.md` section 5. Reference (concept mapping, profile format, step flow): `docs/provisioning.md`;
update it when the profile format or step semantics change.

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
- Modules (`Modules/`, roadmap 5.9) are the exception that is engine code: one class per module in
  `TimeOps.Provisioning`, named and parameterised like the common configuration-management module it mirrors (`package`, `service`,
  `file`, …) so existing roles port easily. TimeOps never parses other tools' YAML.
- A module follows five phases: read state → compare → plan returns the diff → apply → re-read and verify (never
  `changed` without verifying; plan never runs an apply phase). Exception: `shell` runs the profile's own `cmd` and,
  as usual for `shell`, does not re-test `creates`/`removes` afterwards. Module scripts are fixed constants (except `shell.cmd`);
  the engine prepends `# timeops-module: <module> <phase>`; values travel only as `TIMEOPS_MODULE_*` env vars, after strict validation.
  Diffs never contain file contents or secrets. Args are parsed strictly at load time (`ModuleArgs`); `$TIMEOPS_*`
  references are expanded by `ValueExpander` at run time, never in `shell.cmd`.
- A new module needs unit tests with `FakeModuleShell` and, when a built-in profile uses it, support in the
  integration `FakeMachine`.
- Strict parsing: unknown keys, missing required fields and unsupported `apiVersion`/`kind` are errors with the
  file and path in the message. A broken built-in profile fails startup.
- Built-in profiles are embedded resources under `Data/Profiles/`.
- Every step is idempotent: `check` (exit 0 = desired state) → `run`/`upload` only when needed → `check` again.
  A step without `check` must be read-only (e.g. it only produces an `output`).
- Pin versions (k3s, packages) through inputs; never install "latest".

## Remote commands

- Engine: `ProvisionEngine.ApplyAsync` (`Engine/`); profiles: `Profiles/` (strict `ProfileParser`, embedded built-ins in
  `Data/Profiles/*.yaml`, `ProfileCatalog`). Input/output values travel base64-encoded inside the script
  (`NAME="$(printf '%s' '<b64>' | base64 -d)"`), so no value is ever parsed by the remote shell.
- A step marked `sensitive` never logs its output (not even before capture); its captured value is masked afterwards.

- Inputs reach commands only as environment variables (`TIMEOPS_INPUT_*`), never by string concatenation.
- `become: true` uses `sudo -n` (root or NOPASSWD sudo today). A sudo password, when added, goes over stdin
  (`sudo -S`) and is never logged.
- The step script reaches the server on stdin into a private temp file; the command line is fixed and holds no value.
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
- Algorithms: `SshNetConnection` calls `SshAlgorithms.Restrict` (no SHA-1 key exchange, signature or MAC, no CBC or 3DES)
  and refuses RSA host keys under 2048 bits; `SshKeyInspector.Load` refuses RSA login keys under 2048 bits. Never re-add a
  removed algorithm; never create an SSH.NET client outside `SshNetConnection` (docs/security.md SEC-106).
- Files: `ISftpConnector` → `ISftpSession` (SSH.NET `SftpClient`, login user's rights, no sudo). Login and host key check are
  shared with the shell in `SshNetConnection`. **Never call `SftpClient.Delete*` / `RenameFile` on a path the user picked**:
  they resolve links first and hit the target; act on the entry from its folder's listing. Changes here run
  `TIMEOPS_SFTP_E2E=1` (`RealSftpTests`, one OpenSSH container shared through `SshServerFixture`, reset before each test;
  ci.yml and release.yml run them in the SQLite job). Spec: `2026-12-15-server-files-design.md`.
- Interactive terminal: `IRemoteShell.OpenTerminalAsync(TerminalSize)` → `ITerminalSession` (SSH.NET `ShellStream`,
  `xterm-256color`). The session **owns the connection** (disposing it closes the client; the shell is not used or
  disposed after). Keystrokes go to the PTY as-is: the one place user input reaches a server without being an
  environment variable, because the user drives the shell; no command is built from it. Never log its input/output.
- Local port forward: `IRemoteShell.ForwardLocalAsync(remoteHost, remotePort)` → `ILocalForward` (SSH.NET
  `ForwardedPortLocal` on 127.0.0.1, random port). **Loopback only on both ends** (`LocalForward.Validate`: remote
  `127.0.0.1`/`localhost`), used to reach the k3s API (127.0.0.1:6443) without opening it. The forward belongs to the
  shell; dispose it (or the shell) to close it.
- Byte stream: `IRemoteShell.OpenStreamAsync(command)` → `IRemoteStream` (`SshNetStream`: an exec channel **without a
  PTY**, stdin / stdout as bytes, stderr discarded; several share the connection; disposing ends the channel only). For
  fixed relay commands only (`docker system dial-stdio`); no value in the command. The interface's default throws
  `NotSupportedException` so test doubles need not implement it.
- The CLI reads keys from the path in `cluster.yaml` / `CredentialRef`; it never copies key material into the DB.
- Changes to the SSH.NET adapters (`SshNetConnector`, `SshNetStream`, `SshNetTerminalSession`, `SshNetConnection`) run
  `TIMEOPS_SFTP_E2E=1` too: `RealSshTests` (login, host key, commands, streams, terminal, port forward) on the same container.

## Tests

- Engine unit tests (`Tests/TimeOps.Provisioning.Tests`) use fixtures and fake shells; no network, no DB. Test SSH
  keys under `Fixtures/Keys/` are throwaway keys generated for the tests.
- Integration tests replace `ISshConnector` with `FakeSshConnector` (`ServerApiFactory`); a manual check runs
  against `lscr.io/linuxserver/openssh-server` in Docker.
- E2E tests run built-in profiles against a real VM (Multipass/Lima), never against a developer's servers.
