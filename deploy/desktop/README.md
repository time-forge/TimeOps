# Desktop build

How to build, run and test the desktop app (`desktop/`, Tauri v2) on a developer machine. Design:
`docs/superpowers/specs/2026-11-27-desktop-app-design.md`; conventions: `.claude/rules/desktop.md`; releases:
`docs/releases.md` "Desktop app"; end users: `docs/user-guide/desktop/`.

The app bundles the **unchanged** `TimeOps.Api` (self-contained, UI embedded) and helm; the Rust shell starts the Api
on a loopback port and shows it in a window. Building the desktop app never changes backend code.

## Requirements

| | macOS (arm64 or x64) | Linux x64 |
|---|---|---|
| .NET SDK | 10.0.405 (`backend/global.json`); `~/.dotnet/dotnet` is used when `dotnet` is not on `PATH` | same |
| Node + pnpm | Node 22.13+, pnpm 10 (`corepack enable`) | same |
| Rust | stable via [rustup](https://rustup.rs) (`rustup target add x86_64-apple-darwin` to build for Intel on Apple Silicon) | same |
| System | Xcode Command Line Tools (`xcode-select --install`) | `sudo apt install libwebkit2gtk-4.1-dev libsecret-1-dev libayatana-appindicator3-dev librsvg2-dev patchelf` (+ `libfuse2` / `libfuse2t64` to run the AppImage) |
| Tools | `curl`, `git` | `curl`, `git`, `shellcheck` (optional, CI runs it) |

## Build

1. **Sidecar** (the Api + helm, into `desktop/src-tauri/binaries/`, git-ignored). Run it again whenever backend or
   frontend code changed:

   ```bash
   sh deploy/desktop/build-sidecar.sh aarch64-apple-darwin        # Apple Silicon
   sh deploy/desktop/build-sidecar.sh x86_64-apple-darwin         # Intel Mac
   sh deploy/desktop/build-sidecar.sh x86_64-unknown-linux-gnu    # Linux x64
   ```

   It builds the UI (`pnpm build`), publishes `TimeOps.Api` self-contained into `binaries/api/` (sample settings only,
   no `.pdb`) and downloads helm into `binaries/helm-<triple>`, checked against the `ARG HELM_*` lines of
   `deploy/docker/Dockerfile` (the one place for helm's version). A second argument sets the version
   (`… aarch64-apple-darwin 0.2.0`; default `0.0.0-dev`).

2. **App**:

   ```bash
   pnpm -C desktop install
   pnpm -C desktop tauri build --bundles app,dmg     # macOS
   pnpm -C desktop tauri build --bundles appimage,deb   # Linux
   ```

   Output in `desktop/src-tauri/target/release/bundle/`: `macos/TimeOps.app`, `dmg/TimeOps_<v>_aarch64.dmg`,
   `appimage/TimeOps_<v>_amd64.AppImage`, `deb/TimeOps_<v>_amd64.deb`. Local builds are ad-hoc signed (macOS) and
   have no updater key: **Check for Updates** says updates are not configured. That is expected; only CI builds carry
   the key.

## Run

```bash
open desktop/src-tauri/target/release/bundle/macos/TimeOps.app     # macOS (built locally: no Gatekeeper step)
./desktop/src-tauri/target/release/bundle/appimage/TimeOps_*_amd64.AppImage   # Linux
pnpm -C desktop tauri dev                                          # debug build of the shell, run directly
```

`tauri dev` rebuilds only the Rust shell; it runs the Api from `binaries/api/`, so rebuild the sidecar (step 1) after
backend or frontend changes. For UI work, `pnpm dev` in `frontend/` with the Api from `backend/` stays faster.

A run is a real install for your user:

- the master key goes into the **Keychain** (macOS) / **Secret Service** (Linux) as `dev.timeops.desktop` /
  `master-key`;
- data goes to `~/Library/Application Support/TimeOps`, `~/Library/Caches/TimeOps` (Git cache) and
  `~/Library/Logs/TimeOps/api.log` (macOS), or `~/.local/share/TimeOps`, `~/.cache/TimeOps`,
  `~/.local/state/TimeOps/logs` (Linux).

Start from scratch (delete the key **and** the data together; a database without its key is refused):

```bash
# macOS
security delete-generic-password -s dev.timeops.desktop -a master-key
rm -rf ~/Library/Application\ Support/TimeOps ~/Library/Caches/TimeOps ~/Library/Logs/TimeOps
# Linux
secret-tool clear service dev.timeops.desktop username master-key
rm -rf ~/.local/share/TimeOps ~/.cache/TimeOps ~/.local/state/TimeOps
```

The Api's log is `api.log` in the logs folder; the window shows its last lines when the Api does not start.

## Test

```bash
cd desktop/src-tauri
cargo test                          # shell unit tests
cargo test -- --include-ignored     # + the real Api from binaries/api (build the sidecar first)
cargo clippy --all-targets -- -D warnings
cd ../..
sh deploy/desktop/build-sidecar.test.sh   # builds the sidecar for this machine and checks the output
sh deploy/desktop/install.test.sh         # install.sh against a local HTTP server (Linux paths, fake uname)
```

Pull requests touching `desktop/` or `deploy/desktop/` run the same in `.github/workflows/desktop-check.yml`.

## Scripts

| Script | What it does |
|---|---|
| `build-sidecar.sh <triple> [version]` | Step 1 above |
| `build-sidecar.test.sh` | Runs the build for this machine's triple and checks its output |
| `install.sh` | The one-line installer attached to every release (`docs/user-guide/desktop/install.md`) |
| `install.test.sh` | Tests `install.sh` against a local HTTP server |

## Release builds

CI builds the release assets (`.github/workflows/release.yml`, jobs `desktop` and `desktop-publish`) with the version
from the tag, the updater key and, when present, the Apple Developer ID. Setup and secrets: `docs/releases.md`
"Desktop app".
