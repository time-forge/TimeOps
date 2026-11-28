# Desktop app (phase 2, macOS + Linux) – design

Status: draft, 2026-11-27. Roadmap: `docs/roadmap.md` §8 "Phase 2 – desktop app".

## Intent

Ship TimeOps as an installable desktop app **for other people**, not only for the author's machine: download, install,
open, sign in, use. It is the same product as the platform image (Api + embedded React UI, SQLite), wrapped in a
native window, signed, and updating itself.

## Goals

- Installers for **macOS** (Apple Silicon + Intel) and **Linux** (x64; arm64 later), built and published by CI from a GitHub
  Release, next to the container image.
- Opening the app starts everything it needs; closing it stops everything. No terminal, no settings file, no port to
  choose, no master key to generate by hand.
- macOS builds **ad-hoc signed in v1** (no Apple Developer account yet); the pipeline is ready for Developer ID
  signing + notarization: adding the secrets turns it on, no code change (see "macOS signing").
- Auto-update with signed update packages.
- The backend stays one codebase: the desktop app runs the same `TimeOps.Api` as the container.

## Non-goals (this design)

- **Windows**: a later, separate phase (roadmap §8 lists the backend work: `TimeOps.Sources`, `HelmTemplateRenderer`
  `UnixCreateMode`, SSH / provisioning checks, bundled MinGit, a Windows CI leg). Nothing here may make it harder.
- The `timeops` CLI; Postgres on desktop (desktop is SQLite only, AGENTS.md "Database").
- A no-login mode (`Auth:Mode = none`); sharing one desktop install with other machines over the network.
- Mac App Store / Snap / Flatpak distribution.

## Anti-goals

- A fixed port, or any port the user has to pick or free.
- Listening on anything but loopback.
- The master key stored next to the database, in a settings file, or in the app bundle.
- A desktop-only fork of the UI or any Api code change for packaging.

## Approaches considered

| Approach | Trade-off | Verdict |
|---|---|---|
| **Tauri v2** shell + Api as sidecar | Small shell, OS webview (WKWebView / WebKitGTK); sidecar, signing, notarization, `.dmg` / `.AppImage` / `.deb` bundling, signed updater and GitHub Actions all built in. Cost: Rust toolchain; WebKitGTK must be tested (xterm, SignalR, fonts) | **Chosen** |
| Electron + Api as sidecar | Bundled Chromium (identical rendering), most mature builder/updater, Node/TS. Cost: ~150 MB more, more RAM, Chromium patch cadence | Fallback if WebKitGTK proves unworkable |
| Photino.NET (pure .NET shell) | No Rust/Node. No installer, signing or updater: the hard part of a public release would be ours to build | Rejected |
| Server + "open in browser" launcher | Cheapest, but not a desktop app | Rejected |

## Architecture

```
TimeOps.app / AppImage
├── Tauri shell (Rust)            window, sidecar lifecycle, master key, updater, single instance
└── sidecar: TimeOps.Api          self-contained .NET 10 publish (UI embedded), unchanged
    └── helm (bundled, pinned)    git from the system
```

### No Api change (decided 2026-11-27)

Packaging must not change the product: the desktop app runs the **unchanged** `TimeOps.Api` (the same code as the
container image) and configures it only through settings the Api already reads, as environment variables. Everything
desktop-specific lives in the shell (`desktop/`), `deploy/desktop/` and CI. (A first version added a `Desktop` mode
to the Api: ready line, exit code 3, stdin watcher, backup before migration. It was removed for this reason.)

| Need | How, without Api code |
|---|---|
| Loopback only, automatic port | The shell picks the port (the last run's when free, else one the OS hands out) and sets `ASPNETCORE_URLS=http://127.0.0.1:<port>` |
| Port taken between pick and bind | The Api exits; the shell retries once on a fresh port |
| Ready | The shell polls `GET /healthz` (existing liveness probe) until 200; waits up to 10 min while the process lives (a first start after an update may migrate a large database), stops waiting as soon as it exits |
| DNS rebinding | `AllowedHosts=127.0.0.1;localhost` (ASP.NET Core host filtering): other host names get 400 |
| SQLite, paths, helm, git, master key | `Database__Provider`, `ConnectionStrings__TimeOps`, `Sources__CacheDirectory`, `Sources__GitPath`, `Kubernetes__HelmPath`, `Encryption__MasterKey` |
| Quit | SIGTERM (ASP.NET Core stops gracefully, runs release their leases), kill after 15 s |
| Shell killed (crash, `kill -9`) | Linux: `PR_SET_PDEATHSIG` sends the Api SIGTERM. macOS: the shell writes `api.pid`; the next start stops a leftover Api, only after checking that pid is still `TimeOps.Api` |
| Backup before an update migrates | The shell remembers the version that last started the Api; when it changes, it copies `timeops.db` (+ `-wal`, `-shm`) to `timeops.db.bak-<old version>` **before** starting the Api (file closed, so a copy is consistent), via a temporary name |

Why prefer the last port: the webview's origin includes the port; `localStorage` (theme) is per origin. A changed
port only resets local UI preferences, never data.

Login stays required (AGENTS.md "Auth"): any local process or other OS user can reach a loopback port. The first run
shows the existing setup page (first `system admin`).

### Master key

The Api already reads `Encryption:MasterKey` and removes `Encryption__*` from its environment once read
(`EncryptionConfig.ScrubProcessEnvironment`), so helm and git never inherit it. The desktop shell owns the key:

- First run: the shell generates 32 random bytes and stores them in the **OS credential store** through the `keyring`
  crate: macOS Keychain, Linux Secret Service (GNOME Keyring / KWallet via libsecret).
- Every start: read the key, pass it as `Encryption__MasterKey` in the sidecar's environment only.
- No backend change, no new `IMasterKeySource` (the existing configured source is enough). This refines the
  "CLI and desktop decide with their packaging" line of AGENTS.md "Master key": desktop = OS credential store, key
  generated by the shell.
- Linux without a Secret Service (minimal WM, headless): the app shows an error explaining how to install/enable
  one; it does **not** fall back to a key file next to the data (anti-goal).
- Losing the key (keychain wiped) makes the database unreadable, like the container. The user guide says so and shows
  how to export the key for safekeeping (a "Show master key" action in the shell's app menu, behind OS
  authentication on macOS).

### Data locations

The shell passes absolute paths; nothing is written next to the binary.

| What | macOS | Linux |
|---|---|---|
| Database (`ConnectionStrings:TimeOps`) | `~/Library/Application Support/TimeOps/timeops.db` | `$XDG_DATA_HOME/TimeOps/timeops.db` (`~/.local/share`) |
| Git cache (`Sources:CacheDirectory`) | `~/Library/Caches/TimeOps/sources` | `$XDG_CACHE_HOME/TimeOps/sources` |
| Logs (sidecar stdout/stderr, rotated) | `~/Library/Logs/TimeOps/` | `$XDG_STATE_HOME/TimeOps/logs` |
| Shell config (preferred port, window size) | Tauri app config dir | Tauri app config dir |

### Bundled tools

- **helm**: bundled as a Tauri sidecar binary, same pinned version and checksum check as `deploy/docker/Dockerfile`
  (one place for the version: a shared file both read, builder's choice). Passed as `Helm:HelmPath`.
- **git**: from the system, passed as `Sources:GitPath` = `git`. macOS: present with the Command Line Tools (macOS
  offers to install them on first use); `.deb` declares `Depends: git`; AppImage documents it. The UI already reports
  "git not found". Bundling git is Windows-phase work (MinGit).
- AppImage needs FUSE 2 (`libfuse2`, Ubuntu 24.04: `libfuse2t64`) and the WebKitGTK 4.1 runtime; the install page
  lists them. The `.deb` declares them as dependencies.
- **sqlite3**: not bundled; the backup page for desktop describes copying the database file with the app closed
  (or the in-app backup if `TimeOps.Backups` covers it – builder checks).

### Single instance and lifecycle

- `tauri-plugin-single-instance`: a second launch focuses the existing window (two Apis on one SQLite file would work
  thanks to run leases, but would confuse the user).
- Closing the last window quits the app (macOS included; no hidden background server in v1). Quit = SIGTERM,
  wait for graceful shutdown (runs release their leases), then kill after a timeout.

### Webview

- The window loads the remote `http://127.0.0.1:<port>` URL; it gets **no Tauri IPC** (capabilities grant nothing to
  that origin). The UI stays a plain web app.
- Links to other origins (docs, GitHub, Cloudflare dashboard) open in the system browser (shell navigation handler).
- Downloads triggered by the UI (exports, kubeconfig, logs) must save through a native save dialog: WKWebView and
  WebKitGTK ignore them otherwise. Builder lists every download in the UI and checks each.

### macOS signing

- **v1: ad-hoc** (`signingIdentity: "-"`): Apple Silicon refuses to run unsigned arm64 code, ad-hoc is enough to run.
  Gatekeeper blocks the first open of a downloaded build: the user opens it once, then **System Settings → Privacy &
  Security → Open Anyway** (macOS 15 removed the right-click → Open shortcut), or runs
  `xattr -dr com.apple.quarantine /Applications/TimeOps.app`. The install page of the user guide shows both.
- Updates installed by the app's updater are downloaded by the app, not a browser, so they carry no quarantine flag
  and open without that step.
- Keychain: the item's access list is bound to the code signature, and an ad-hoc signature changes with every build,
  so after each update macOS asks once more to allow access to the master key ("Always Allow"). The user guide says
  so; a Developer ID signature removes the prompt.
- **Later, Developer ID**: when the CI secrets `APPLE_CERTIFICATE` (+ password) and `APPLE_ID` / `APPLE_TEAM_ID` /
  app-specific password are set, the `desktop` job signs and notarizes; when absent it builds ad-hoc. Same workflow,
  plus one step still to build: signing the Api's Mach-O files under `Resources/api` with hardened runtime and the
  .NET JIT entitlements (Tauri signs only the shell and `externalBin`).

### Install paths

Every release offers both; the manual download always stays.

- **Manual**: download the `.dmg` / `.AppImage` / `.deb` from the GitHub Release and install it. On macOS the first
  open needs "Open Anyway" (above).
- **Install script** (`deploy/desktop/install.sh`, attached to every release and linked from the README):
  `curl -fsSL https://github.com/<owner>/<repo>/releases/latest/download/install.sh | sh`.
  - Detects OS and architecture; refuses unsupported ones (Windows, Linux arm64 in v1) with a clear message.
  - Downloads the matching artifact of the **same release** plus `SHA256SUMS`, verifies the checksum, refuses on
    mismatch.
  - macOS: mounts the `.dmg`, copies `TimeOps.app` to `/Applications` (or `~/Applications` without write access),
    detaches. Downloaded by `curl`, the app carries no quarantine flag: no Gatekeeper step.
  - Linux: installs the AppImage to `~/.local/bin/timeops-desktop` (+ `.desktop` entry and icon under
    `~/.local/share`); never uses `sudo`. Users who want the `.deb` install it themselves.
  - Re-running it upgrades in place; `--version vX.Y.Z` installs a given release. POSIX `sh`, `shellcheck`-clean,
    tested in CI on both OSes.
  - The user guide states the trade-off: the script is trusted like any `curl | sh`; the checksum guards the
    download, not the script itself.

### git missing

The UI's "git not found" only appears when an application needs it, too late for a new user. The shell checks once
at every start, before starting the sidecar (`git --version` on the resolved `PATH`):

- **macOS**: if missing, a native dialog explains that TimeOps needs git and offers **Install** → runs
  `xcode-select --install` (Apple's own installer for the Command Line Tools, free, a few minutes). The app keeps
  starting meanwhile; deploys from Git fail with "git not found" until it is installed.
- **Linux**: a dialog with the install command for the detected distribution (`/etc/os-release`: `apt`, `dnf`,
  `pacman`, `zypper`, else generic) and a **Copy command** button. No `sudo` from the app.
- Both have "Don't show again". The Api's "git not found" message (`GitRunner`) gains a pointer to the user-guide
  page `docs/user-guide/desktop/install.md#git`.

### Updates

- Tauri updater with its signing key (minisign; private key as a GitHub secret). Manifest `latest.json` attached to
  the GitHub Release; the app checks on start and from the menu, shows release notes, installs on confirm, restarts.
- macOS: `.app.tar.gz` update bundles. Linux: **AppImage** updates itself; `.deb` installs update through the user's
  package manager flow (download the new `.deb`) – documented, no apt repository in v1.
- Migrations run on start (`DatabaseInitializer`), forward only. Before the first start of a new version the shell
  copies the database to `timeops.db.bak-<old version>` (see "No Api change") so a failed update can be rolled back
  by hand.

## Repository and CI

- New top-level `desktop/` (Tauri project: `desktop/src-tauri/`), listed in AGENTS.md "Repository layout" with its
  own rule file `.claude/rules/desktop.md`.
- Build: `pnpm build` (frontend) → `dotnet publish TimeOps.Api -r <rid> --self-contained -p:Version=…` (the
  Dockerfile's settings rules: sample settings only, no `appsettings.json`, no pdb) → copy into Tauri's sidecar folder
  with the target-triple name → `tauri build`.
- `.github/workflows/release.yml` gets a `desktop` job (matrix: `macos-latest` arm64, `macos-13` x64 or a universal
  build, `ubuntu-22.04` x64) that runs after `test`, signs/notarizes, and uploads installers + `latest.json` to the
  release. Pre-releases do not move the updater's `latest.json`.
- Secrets: `TAURI_SIGNING_PRIVATE_KEY` (+ password), required. Optional, later: `APPLE_CERTIFICATE` (+ password),
  `APPLE_ID` / `APPLE_TEAM_ID` / app-specific password for Developer ID signing and notarization.
- `docs/releases.md` gains a desktop section; `docs/user-guide/` gains install / update / master key / backup pages
  for desktop.

## Decided in conversation

- Public release for other people (installer, auto-update in scope).
- No Apple Developer account yet: v1 is ad-hoc signed, Developer ID later without code changes.
- Linux arm64 later; v1 is x64.
- An install script next to the manual downloads; manual install always stays.
- The app tells the user when git is missing and how to install it.
- macOS + Linux first; Windows later.
- Tauri v2.
- Port chosen automatically; the user is never forced onto a port.

## Calls made in this document (please check)

- Login stays required on desktop.
- Master key generated by the shell and kept in the OS credential store; no key-file fallback on Linux.
- git from the system, helm bundled.
- Closing the window quits the app (no tray / background mode in v1).
- Linux formats: AppImage (auto-update) + `.deb`.
- On Linux without a Secret Service: an error explaining how to enable one (no key-file fallback).
- Database copy before the first start of a new version (by the shell).

## Left to the builder

- Exact Rust crate choices beyond Tauri plugins (`keyring`), log rotation, the error window's design.
- Universal macOS binary vs two builds.
- How the helm version is shared between the Dockerfile and the desktop build.
- The list of UI downloads and their native-save handling; WebKitGTK checks (xterm terminal, SignalR WebSockets,
  bundled fonts).
