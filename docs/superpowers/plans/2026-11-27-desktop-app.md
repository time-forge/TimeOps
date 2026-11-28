# Desktop App (macOS + Linux) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship TimeOps as a Tauri v2 desktop app for macOS (arm64 + x64) and Linux x64: the self-contained
`TimeOps.Api` (UI embedded) runs as a sidecar on an automatic loopback port, with the master key in the OS credential
store, a git check, auto-update, an install script, and CI that attaches everything to the GitHub Release.

**Architecture:** One small Api change (`Desktop` mode: loopback bind, ready line, host guard, exit on stdin EOF,
backup before migration). Everything else lives in a new `desktop/` Tauri project (Rust shell, no Tauri IPC for the
web origin) plus `deploy/desktop/` (build + install scripts) and a `desktop` job in `release.yml`.

**Tech Stack:** .NET 10 (existing), Tauri 2 (Rust stable), plugins `single-instance`, `updater`, `dialog`,
`opener`, `process`; crates `keyring` (apple-native + sync-secret-service), `rand`, `base64`; POSIX `sh` +
`shellcheck`; GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-11-27-desktop-app-design.md`

> **Superseded in part (2026-11-27):** Tasks 1 and 2 (Api `Desktop` mode, backup before migration in Infra) were
> implemented, then removed: packaging must not change Api code. Their jobs moved to the shell (spec "No Api change"):
> `ASPNETCORE_URLS` + `AllowedHosts`, `/healthz` polling, SIGTERM, `api.pid`, `upgrade.rs`. Task 7's `GitRunner` message
> change was removed for the same reason.

## Global Constraints

- **Never commit, amend or push** (AGENTS.md "Git"). Each task ends with changes left in the working tree and the
  `convention-reviewer` subagent run on them; no `git commit` steps.
- English for all code, comments, docs, identifiers.
- No magic strings: literals only in constant declarations (C# `const`, Rust `const`).
- Api binds **loopback only** (`127.0.0.1`), never `0.0.0.0`; the port is never fixed or chosen by the user.
- Ready line format, exact: `TIMEOPS_READY http://127.0.0.1:<port>` (one line on stdout, then nothing else from the
  protocol).
- Desktop mode is SQLite only; `Desktop:Enabled=true` with `Database:Provider=postgres` fails at startup.
- Login stays required; `Auth` is untouched.
- The master key reaches the Api only as the env var `Encryption__MasterKey` (already scrubbed by
  `EncryptionConfig.ScrubProcessEnvironment`); never in a file, argument or log.
- macOS v1 is ad-hoc signed (`signingIdentity: "-"`); Developer ID signing turns on only when the `APPLE_*` secrets
  exist, with no code change.
- Linux: x64 only; formats AppImage + `.deb`. No Windows code paths, but nothing Unix-only in the Rust shell beyond
  what Tauri already abstracts.
- helm version and checksums have one source of truth: the `ARG HELM_*` lines in `deploy/docker/Dockerfile`.
- The install script never uses `sudo` and always verifies `SHA256SUMS`.
- Backend: `Application`/`Infra` stay free of ASP.NET; Desktop mode code lives in `TimeOps.Api`.

## Review Focus

1. **Preferred port taken by another program** → Api exits with `ExitCodes.PortUnavailable` (3), shell retries
   once with no preferred port; the user sees the app open normally (Task 1 test `PreferredPortBusy_ExitsWithPortUnavailable`, Task 5 test `retries_without_preferred_port_on_exit_3`).
2. **Shell killed (`kill -9`, crash)** → the sidecar exits within 10 s instead of holding the SQLite file and port
   (Task 1 test `StdinClosed_ProcessExits`).
3. **A request with a foreign `Host` header** (DNS rebinding: `Host: evil.example:<port>`) → 400, even for the UI
   and health paths (Task 1 test `ForeignHost_IsRejected`).
4. **Keychain item deleted or access denied after an ad-hoc update** → the app does **not** generate a new key over
   an existing database (that would lock the user out); it shows an error naming the database path (Task 6 test
   `existing_database_without_key_is_an_error`).
5. **Install script on an unsupported platform or with a corrupted download** → clear message, non-zero exit,
   nothing installed (Task 10 tests `unsupported_platform`, `checksum_mismatch`).

---

### Task 1: Api Desktop mode (bind, ready line, host guard, stdin EOF)

**Files:**
- Create: `backend/Src/TimeOps.Api/Configs/DesktopConfig.cs` (options section `Desktop`, `AddTimeOpsDesktop`,
  `UseTimeOpsDesktop`, `ConfigureDesktopKestrel`)
- Create: `backend/Src/TimeOps.Api/Extensions/DesktopHostGuard.cs` (middleware)
- Create: `backend/Src/TimeOps.Api/Workers/DesktopStdinWatcher.cs` (`BackgroundService`)
- Modify: `backend/Src/TimeOps.Api/Program.cs` (register after `AddTimeOpsHealth`; `UseTimeOpsDesktop` first in the
  pipeline, before `UseApiErrorHandling`)
- Modify: `backend/Src/TimeOps.Api/Commands/ResetPasswordCommand.cs:197` (`ExitCodes.PortUnavailable = 3`; move
  `ExitCodes` to its own file `Commands/ExitCodes.cs` while there)
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/DesktopTest/DesktopModeTest.cs` (process-level),
  `.../DesktopTest/DesktopOptionsTest.cs`

**Interfaces:**
- Produces (config keys the shell sets, Task 5):
  `Desktop__Enabled=true`, `Desktop__PreferredPort=<int, optional>`, `ConnectionStrings__TimeOps`,
  `Sources__CacheDirectory`, `Kubernetes__HelmPath`, `Sources__GitPath`, `Encryption__MasterKey`,
  `ASPNETCORE_ENVIRONMENT=Production`.
- Produces: `public sealed class DesktopOptions { const string Section = "Desktop"; bool Enabled; int? PreferredPort; }`,
  `public const string ReadyPrefix = "TIMEOPS_READY ";` in `DesktopConfig`.
- Produces: exit code `3` = preferred port busy.

- [ ] **Step 1: Write the failing tests**

`DesktopModeTest` starts the built `TimeOps.Api.dll` with `dotnet` as a child process (stdin redirected), env as
above, a temp SQLite path and a test master key (reuse the key the factory uses). Helper
`StartDesktopApiAsync(int? preferredPort) -> (Process, Uri)` reads stdout until the ready line (timeout 60 s).

```csharp
[Fact] ReadyLine_PointsAtLoopbackAndServesHealth()
    // uri.Host == "127.0.0.1", uri.Port > 0; GET {uri}health/live (ApiRoutes.Liveness) == 200
[Fact] PreferredPort_IsUsedWhenFree()
    // pick a free port via TcpListener(Loopback, 0), stop it, start with it → uri.Port == that port
[Fact] PreferredPortBusy_ExitsWithPortUnavailable()
    // hold a TcpListener on the port → process exits with code 3, no ready line
[Fact] ForeignHost_IsRejected()
    // GET liveness with Host: "evil.example:{port}" → 400; Host "localhost:{port}" → 200
[Fact] StdinClosed_ProcessExits()
    // process.StandardInput.Close() → WaitForExit within 10 s, exit code 0
```

`DesktopOptionsTest`: `Enabled` + provider `postgres` → validation error mentioning `Desktop:Enabled`;
`PreferredPort` outside 1024–65535 → error; disabled → no validation.

- [ ] **Step 2: Run to verify they fail**

Run: `~/.dotnet/dotnet test --solution TimeOps.slnx --filter "FullyQualifiedName~DesktopTest"` (from `backend/`)
Expected: FAIL (no `Desktop` section; process never prints the ready line → timeout).

- [ ] **Step 3: Implement**

- `ConfigureDesktopKestrel(WebApplicationBuilder)`: when enabled, `builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, port))`
  where `port` = `PreferredPort` if a `TcpListener` probe on it succeeds, else exit the process with
  `ExitCodes.PortUnavailable` after one stderr line; `PreferredPort` null → `0`. Must run before `builder.Build()`
  and override `Urls` / `ASPNETCORE_URLS`.
- On `IHostApplicationLifetime.ApplicationStarted`: read `IServerAddressesFeature`, write
  `ReadyPrefix + address` with `Console.Out.WriteLine` + `Flush`, store the bound port in a singleton
  `DesktopEndpoint { int Port }`.
- `DesktopHostGuard`: `Host` must equal `127.0.0.1:{Port}` or `localhost:{Port}` (ordinal ignore case), else 400
  with no body. Only registered when enabled.
- `DesktopStdinWatcher`: reads `Console.OpenStandardInput()` until EOF, then `StopApplication()`. Only when enabled.
- Validation through `IValidateOptions<DesktopOptions>` + `ValidateOnStart`, as `EncryptionConfig` does.

- [ ] **Step 4: Run to verify they pass**

Same command. Expected: PASS. Then the full suite on SQLite (`dotnet test --solution TimeOps.slnx`): no regressions.

- [ ] **Step 5: Review**

Run the `convention-reviewer` subagent on the diff. Leave changes uncommitted.

---

### Task 2: Backup before migration (desktop mode)

**Files:**
- Modify: `backend/Src/TimeOps.Infra/Extensions/InfraSetup.cs:135` (new optional parameter)
- Modify: `backend/Src/TimeOps.Api/Workers/DatabaseInitializer.cs` (pass it when `Desktop:Enabled`)
- Modify: `docs/superpowers/specs/2026-11-27-desktop-app-design.md` ("Updates": the backup name is
  `timeops.db.bak-<last applied migration id>`, not the app version: Infra does not know the app version)
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/DesktopTest/BackupBeforeMigrationTest.cs`

**Interfaces:**
- Produces: `public sealed record DatabaseInitOptions(bool BackupSqliteBeforeMigration);` and
  `InitializeTimeOpsDatabaseAsync(this IServiceProvider services, DatabaseInitOptions? options = null, CancellationToken ct = default)`
  (update the existing callers; the CLI passes nothing).

- [ ] **Step 1: Write the failing tests** (SQLite only; skip on postgres with the existing provider switch)

```csharp
[Fact] PendingMigrations_OnExistingDatabase_WriteBackupFirst()
    // migrate a temp db to the second-to-last migration (IMigrator.MigrateAsync(target)), then initialize with
    // BackupSqliteBeforeMigration: true → file "<db>.bak-<that migration id>" exists and its __EFMigrationsHistory
    // max id == that migration id
[Fact] NoPendingMigrations_WritesNoBackup()
[Fact] NewDatabase_WritesNoBackup()
[Fact] OptionOff_WritesNoBackup()
```

- [ ] **Step 2: Run to verify they fail** — `--filter "FullyQualifiedName~BackupBeforeMigration"`; Expected: FAIL.

- [ ] **Step 3: Implement**

Before `MigrateAsync`: only for the SQLite provider, when applied ≠ ∅ and pending ≠ ∅, run
`VACUUM INTO {path}` (path as a parameter; the file name built from the data source + `.bak-` + last applied id; an
existing file with that name is left as is). SQL text as a `const`.

- [ ] **Step 4: Run to verify they pass**, then both providers:
`dotnet test --solution TimeOps.slnx` and `TIMEOPS_TEST_DB_PROVIDER=postgres dotnet test --solution TimeOps.slnx`.
Expected: PASS on both (Postgres: the new tests skip, others unchanged).

- [ ] **Step 5: Review** — `convention-reviewer`; uncommitted.

---

### Task 3: Sidecar build script

**Files:**
- Create: `deploy/desktop/build-sidecar.sh`
- Create: `deploy/desktop/README.md` (what the script produces, how to run it locally)
- Modify: `.gitignore` (`desktop/src-tauri/binaries/`)

**Interfaces:**
- Consumes: `ARG HELM_VERSION`, `ARG HELM_SHA256_*` from `deploy/docker/Dockerfile` (parsed with `sed`; add
  `HELM_SHA256_DARWIN_ARM64`, `HELM_SHA256_DARWIN_AMD64` ARGs there, checksums from `https://get.helm.sh/<file>.sha256sum`
  for `v4.3.1`).
- Produces: `build-sidecar.sh <target-triple> [version]` writes
  `desktop/src-tauri/binaries/timeops-api-<triple>/` (self-contained publish, `appsettings.json` = the sample, no
  `.pdb`, no `appsettings.Development.json`) and `desktop/src-tauri/binaries/helm-<triple>`.
  Triples: `aarch64-apple-darwin`, `x86_64-apple-darwin`, `x86_64-unknown-linux-gnu`.

- [ ] **Step 1: Write the check** — `deploy/desktop/build-sidecar.test.sh`: runs the script for the host triple,
  asserts `binaries/timeops-api-<triple>/TimeOps.Api` is executable, `appsettings.json` equals
  `backend/Src/TimeOps.Api/appsettings.Sample.json`, no `*.pdb`, `helm-<triple> version --short` prints the
  Dockerfile's `HELM_VERSION`; an unknown triple exits non-zero.
- [ ] **Step 2: Run it** — `sh deploy/desktop/build-sidecar.test.sh`; Expected: FAIL (script missing).
- [ ] **Step 3: Implement** — `set -eu`; `pnpm -C frontend install --frozen-lockfile && pnpm -C frontend build`;
  `dotnet publish backend/Src/TimeOps.Api -c Release -r <rid> --self-contained true -p:Version=<version>`
  (rid map: `osx-arm64`, `osx-x64`, `linux-x64`); helm download + `shasum -a 256 -c`; same cleanup as the Dockerfile.
- [ ] **Step 4: Run it** — Expected: PASS; `shellcheck deploy/desktop/*.sh` clean.
- [ ] **Step 5: Review** — `convention-reviewer`; uncommitted.

---

### Task 4: Tauri project scaffold

**Files:**
- Create: `desktop/package.json` (only `@tauri-apps/cli` 2.x, scripts `tauri`, `build`, `dev`; pnpm, same
  `packageManager` as `frontend/`)
- Create: `desktop/src-tauri/{Cargo.toml,build.rs,tauri.conf.json,capabilities/default.json,icons/*}`
- Create: `desktop/src-tauri/src/{main.rs,lib.rs}`
- Create: `desktop/loading/index.html` (local page shown while the sidecar starts; also used for the error view)

**Interfaces:**
- Produces: app identifier `dev.timeops.desktop`, product name `TimeOps`; `bundle.externalBin` =
  `binaries/helm`; `bundle.resources` = `binaries/timeops-api-<triple>/` → resource dir `api/`;
  `bundle.macOS.signingIdentity` = `"-"`; `bundle.targets` = `["dmg", "app", "appimage", "deb"]`;
  `bundle.linux.deb.depends` = `["git", "libwebkit2gtk-4.1-0", "libsecret-1-0"]`.
- Produces: capabilities grant IPC only to the local `loading` page (window label `main`), **no remote URLs**.
- Produces: `single-instance` plugin focusing the `main` window.

- [ ] **Step 1: Test** — `cargo test` in `desktop/src-tauri` with one test `config_grants_no_remote_ipc` that
  parses `capabilities/default.json` and asserts no `remote` key.
- [ ] **Step 2: Run** — Expected: FAIL (crate missing).
- [ ] **Step 3: Implement** the scaffold; the `main` window starts on `loading/index.html`.
- [ ] **Step 4: Run** `cargo test` (PASS) and `pnpm -C desktop tauri build --debug --bundles app` on macOS
  (or `--bundles appimage` on Linux) after Task 3's script: the app opens the loading page.
- [ ] **Step 5: Review** — `convention-reviewer`; uncommitted.

---

### Task 5: Sidecar lifecycle

**Files:**
- Create: `desktop/src-tauri/src/sidecar.rs`, `desktop/src-tauri/src/paths.rs`, `desktop/src-tauri/src/state.rs`
- Modify: `desktop/src-tauri/src/lib.rs`

**Interfaces:**
- Consumes: Task 1 env keys, ready line, exit code 3; Task 4 resource layout; `master_key::load_or_create` (Task 6).
- Produces: `paths::DataPaths { database: PathBuf, sources_cache: PathBuf, logs: PathBuf }` from
  `DataPaths::resolve(&AppHandle)` (spec table: macOS `~/Library/Application Support/TimeOps`,
  `~/Library/Caches/TimeOps/sources`, `~/Library/Logs/TimeOps`; Linux XDG data/cache/state).
- Produces: `parse_ready_line(&str) -> Option<Url>` (accepts only `http://127.0.0.1:<port>`),
  `sidecar::start(&AppHandle, preferred: Option<u16>) -> Result<Sidecar, StartError>`,
  `Sidecar::shutdown(self, grace: Duration)` (closes stdin, waits `grace` = 15 s, then kills).
- Produces: `state::ShellState { preferred_port: Option<u16>, git_notice_dismissed: bool }` stored as JSON in the
  app config dir.

- [ ] **Step 1: Unit tests** (`cargo test`)

```rust
parse_ready_line_accepts_loopback()         // "TIMEOPS_READY http://127.0.0.1:53124" → port 53124
parse_ready_line_rejects_other_hosts()      // "…http://0.0.0.0:1", "…http://localhost:1", "garbage" → None
retries_without_preferred_port_on_exit_3()  // with a fake spawner: first exit 3 → second spawn has no Desktop__PreferredPort
env_contains_paths_and_key()                // env map has the 8 keys of Task 1, key value never in Debug output
shell_state_roundtrip_and_missing_file()    // missing/corrupt file → default state
```

- [ ] **Step 2: Run** — Expected: FAIL.
- [ ] **Step 3: Implement** — spawn `api/TimeOps.Api` from the resource dir with `Command` (stdin piped),
  stdout/stderr appended to `logs/api.log` (rotate at 10 MB, keep 3); wait for the ready line with a 60 s timeout;
  on success save `preferred_port`, navigate `main` to the URL; on failure show the loading page's error view with
  the last 50 log lines. App exit (last window closed, Cmd-Q, menu Quit) → `shutdown`.
- [ ] **Step 4: Run** `cargo test` (PASS); manual: build, open, sign-in page appears; quit → no `TimeOps.Api`
  process left (`pgrep -f TimeOps.Api` empty); reopen → same port.
- [ ] **Step 5: Review** — `convention-reviewer`; uncommitted.

---

### Task 6: Master key in the OS credential store

**Files:**
- Create: `desktop/src-tauri/src/master_key.rs`
- Modify: `desktop/src-tauri/src/lib.rs` (app menu item "Show Master Key…")

**Interfaces:**
- Produces: `master_key::load_or_create(store: &dyn KeyStore, database_exists: bool) -> Result<SecretString, KeyError>`;
  `trait KeyStore { fn get(&self) -> Result<Option<String>>; fn set(&self, v: &str) -> Result<()>; }`, real impl on
  `keyring::Entry::new("dev.timeops.desktop", "master-key")`.
- `KeyError::{NoCredentialStore, MissingForExistingDatabase { database: PathBuf }, Store(String)}`.

- [ ] **Step 1: Unit tests** (in-memory `KeyStore`)

```rust
first_run_generates_32_byte_base64_key()     // decode == 32 bytes, stored once
existing_key_is_returned_unchanged()
existing_database_without_key_is_an_error()  // database_exists = true, store empty → MissingForExistingDatabase, nothing stored
no_credential_store_maps_to_error()          // store returns platform-failure → NoCredentialStore
```

- [ ] **Step 2: Run** — FAIL. **Step 3: Implement** with `rand::rngs::OsRng` + standard Base64. Error views:
  `NoCredentialStore` explains installing/enabling GNOME Keyring or KWallet; `MissingForExistingDatabase` names
  the database path and points to the user guide's master-key page. "Show Master Key…" shows the key in a dialog
  after a confirm dialog (macOS: the Keychain prompt itself is the OS authentication).
- [ ] **Step 4: Run** `cargo test` (PASS); manual on macOS: first run creates item `dev.timeops.desktop` in
  Keychain Access; second run reads it without generating.
- [ ] **Step 5: Review** — `convention-reviewer`; uncommitted.

---

### Task 7: git check

**Files:**
- Create: `desktop/src-tauri/src/git_check.rs`
- Modify: `backend/Src/TimeOps.Sources/Git/GitRunner.cs:16` (message gains
  ` – install git: docs/user-guide/desktop/install.md#git`)
- Test: `backend/Tests/TimeOps.Sources.Tests/` (update the test asserting the missing-git message)

**Interfaces:**
- Produces: `git_check::install_hint(os_release: &str) -> InstallHint` with variants
  `Apt` (`sudo apt install git`), `Dnf` (`sudo dnf install git`), `Pacman` (`sudo pacman -S git`),
  `Zypper` (`sudo zypper install git`), `Generic`; chosen from `ID` / `ID_LIKE` of `/etc/os-release`.
- Produces: `git_check::run(&AppHandle, &mut ShellState)` called before `sidecar::start` (non-blocking for start).

- [ ] **Step 1: Tests** — `install_hint` for ubuntu, debian, fedora, arch, opensuse-tumbleweed, `ID_LIKE="rhel fedora"`,
  unknown → `Generic`; the Sources test expects the new message.
- [ ] **Step 2: Run** — FAIL. **Step 3: Implement** — `git --version` on `PATH`; missing → macOS dialog
  (Install → `xcode-select --install`, Later, Don't show again), Linux dialog (command + Copy, Don't show again).
  `git_notice_dismissed` in `ShellState`.
- [ ] **Step 4: Run** `cargo test` + `dotnet test` for Sources tests (PASS); manual with `PATH` without git.
- [ ] **Step 5: Review** — `convention-reviewer`; uncommitted.

---

### Task 8: External links and downloads

**Files:**
- Create: `desktop/src-tauri/src/navigation.rs`
- Modify: `desktop/src-tauri/src/lib.rs` (`on_navigation`, `on_download` handlers of the `main` window)

**Interfaces:**
- Produces: `navigation::is_app_url(url: &Url, app_origin: &Url) -> bool` (same scheme, host, port).

- [ ] **Step 1: Tests** — app origin → true; other port, `https`, other host, `mailto:` → false.
- [ ] **Step 2: Run** — FAIL. **Step 3: Implement** — non-app navigations and `target=_blank` open with the
  `opener` plugin and are cancelled in the webview; downloads ask for a path with the `dialog` plugin
  (default `~/Downloads/<suggested name>`). List every download in the UI (`grep -rn "download" frontend/src`) in the
  task's notes and check each manually on macOS and Linux; check the terminal (xterm), SignalR run logs and fonts on
  WebKitGTK at the same time and note findings in `deploy/desktop/README.md`.
- [ ] **Step 4: Run** `cargo test` (PASS) + the manual checks.
- [ ] **Step 5: Review** — `convention-reviewer`; uncommitted.

---

### Task 9: Updater

**Files:**
- Modify: `desktop/src-tauri/tauri.conf.json` (`plugins.updater.endpoints` =
  `https://github.com/<owner>/<repo>/releases/latest/download/latest.json`, `pubkey` = the public key generated with
  `pnpm tauri signer generate`; `bundle.createUpdaterArtifacts: true`)
- Create: `desktop/src-tauri/src/updates.rs`

**Interfaces:**
- Produces: `updates::check(&AppHandle, interactive: bool)`: on start (silent unless an update exists) and from the
  menu "Check for Updates…" (always answers). Shows version + notes, installs on confirm, then `sidecar.shutdown`
  before `app.restart()`.

- [ ] **Step 1: Test** — `cargo test` for `should_offer(current, latest) -> bool` (semver; pre-release never offered
  to a stable install).
- [ ] **Step 2–4:** FAIL → implement → PASS; manual: build version `0.0.1`, serve a local `latest.json` for `0.0.2`,
  update succeeds and the app restarts with the sidecar.
- [ ] **Step 5: Review** — `convention-reviewer`; uncommitted. Note for the user: store the private key as the
  GitHub secrets `TAURI_SIGNING_PRIVATE_KEY` / `TAURI_SIGNING_PRIVATE_KEY_PASSWORD`; never commit it.

---

### Task 10: Install script

**Files:**
- Create: `deploy/desktop/install.sh`, `deploy/desktop/install.test.sh`

**Interfaces:**
- Consumes: release asset names from Task 11: `TimeOps_<version>_aarch64.dmg`, `TimeOps_<version>_x64.dmg`,
  `TimeOps_<version>_amd64.AppImage`, `SHA256SUMS`.
- Produces: `install.sh [--version vX.Y.Z]`; env `TIMEOPS_RELEASE_BASE` overrides the download base (tests).

- [ ] **Step 1: Tests** (`install.test.sh`, serves a temp dir with `python3 -m http.server`, `HOME` in a temp dir):
  `unsupported_platform` (fake `uname` on PATH: `MINGW64`, Linux `aarch64` → exit ≠ 0, message names the platform,
  nothing written), `checksum_mismatch` (exit ≠ 0, nothing installed), `linux_install` (AppImage at
  `$HOME/.local/bin/timeops-desktop`, mode 755, `.desktop` file present), `reinstall_upgrades` (second run replaces it).
  macOS install path checked manually (needs `hdiutil`).
- [ ] **Step 2: Run** `sh deploy/desktop/install.test.sh` — FAIL.
- [ ] **Step 3: Implement** — POSIX `sh`, `set -eu`, `curl -fsSL`, `shasum -a 256` / `sha256sum`; macOS:
  `hdiutil attach -nobrowse -readonly`, `ditto` to `/Applications` (fallback `~/Applications`), detach in a `trap`.
- [ ] **Step 4: Run** tests (PASS) and `shellcheck` (clean).
- [ ] **Step 5: Review** — `convention-reviewer`; uncommitted.

---

### Task 11: Release CI

**Files:**
- Modify: `.github/workflows/release.yml` (job `desktop` after `test`; job `desktop-publish` after `desktop`)
- Create: `.github/workflows/desktop-check.yml` (on PRs touching `desktop/**`, `deploy/desktop/**`: `cargo test`,
  `shellcheck`, `install.test.sh`, a debug build on ubuntu)

**Interfaces:**
- Consumes: Task 3 script, Task 9 updater artifacts, Task 10 asset names.
- Produces: release assets: the installers, `.app.tar.gz` + `.sig` (macOS), `.AppImage` + `.sig`, `.deb`,
  `latest.json`, `SHA256SUMS`, `install.sh`.

- [ ] **Step 1:** Matrix: `macos-15` (`aarch64-apple-darwin`), `macos-15-intel` or `macos-13`
  (`x86_64-apple-darwin`), `ubuntu-22.04` (`x86_64-unknown-linux-gnu`, apt: `libwebkit2gtk-4.1-dev libsecret-1-dev
  libayatana-appindicator3-dev librsvg2-dev patchelf`). Pin every action by SHA like the existing workflow. Version
  from `prepare.outputs.version` into `tauri.conf.json` (`--config` override) and `build-sidecar.sh`.
- [ ] **Step 2:** Signing env: `TAURI_SIGNING_PRIVATE_KEY*` always; `APPLE_CERTIFICATE`, `APPLE_CERTIFICATE_PASSWORD`,
  `APPLE_SIGNING_IDENTITY`, `APPLE_ID`, `APPLE_PASSWORD`, `APPLE_TEAM_ID` passed **only when set** (a step output
  `apple_signing=true|false`), so v1 builds ad-hoc.
- [ ] **Step 3:** `desktop-publish`: merge the per-platform updater entries into one `latest.json`, write
  `SHA256SUMS` over all installers, upload with `gh release upload --clobber`. Pre-releases: upload installers but
  **not** `latest.json`.
- [ ] **Step 4: Verify** — publish a pre-release `v0.2.0-rc.1` from a branch fork or `workflow_dispatch` dry run;
  every asset present; `install.sh --version v0.2.0-rc.1` installs it on a Mac and an Ubuntu VM.
- [ ] **Step 5: Review** — `convention-reviewer`; uncommitted.

---

### Task 12: Docs and conventions

**Files:**
- Modify: `AGENTS.md` (layout: `desktop/`, `deploy/desktop/`; Decisions rows: *Desktop shell* = Tauri v2, sidecar,
  loopback auto port; *Master key* row: desktop = OS credential store, generated by the shell; *Order*: phase 2 now)
- Create: `.claude/rules/desktop.md` (no IPC for the web origin, ready-line protocol, env keys, ad-hoc vs Developer
  ID, helm version source, never `sudo` in scripts)
- Modify: `docs/roadmap.md` §8 phase 2 (macOS + Linux done/in progress; Windows, Linux arm64, Developer ID as next)
- Modify: `docs/releases.md` (desktop assets, secrets, pre-release rule)
- Create: `docs/user-guide/desktop/install.md` (script, manual `.dmg` + Open Anyway / `xattr`, AppImage + `libfuse2` /
  `libfuse2t64`, `.deb`, `#git` section, Keychain prompt after updates), `update.md`, `master-key.md` (show, back up,
  what losing it means), `backup.md` (copy the database with the app closed; `.bak-<migration>` files)
- Modify: `README.md` (install one-liner)

- [ ] **Step 1:** Write the docs; every path, key and command in them matches Tasks 1–11.
- [ ] **Step 2:** `grep -rn "Desktop__\|TIMEOPS_READY" docs .claude AGENTS.md` matches the constants in code.
- [ ] **Step 3: Review** — `convention-reviewer` over the whole change; uncommitted.
