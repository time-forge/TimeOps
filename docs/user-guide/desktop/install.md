# Install the desktop app

TimeOps for macOS and Linux: the same TimeOps as the container image, in a window of its own. It keeps its data on
your computer (SQLite) and its master key in the system's credential store. Windows and Linux on ARM come later.

| System | Download |
|---|---|
| macOS 12+, Apple Silicon | `TimeOps_<version>_aarch64.dmg` |
| macOS 12+, Intel | `TimeOps_<version>_x64.dmg` |
| Linux x64 | `TimeOps_<version>_amd64.AppImage` (updates itself) or `TimeOps_<version>_amd64.deb` |

All of them are on the [Releases](https://github.com/time-forge/TimeOps/releases) page.

## With the install script (macOS, Linux)

```bash
curl -fsSL https://github.com/time-forge/TimeOps/releases/latest/download/install.sh | sh
```

The script picks the download for your system, checks it against the release's `SHA256SUMS` (it installs nothing if
the check fails) and installs it:

- macOS: `TimeOps.app` into `/Applications` (or `~/Applications` when `/Applications` is not writable).
- Linux: the AppImage as `~/.local/bin/timeops-desktop`, plus a TimeOps entry in the app menu. It never uses `sudo`.

A given version: `curl -fsSL …/install.sh | sh -s -- --version v0.2.0`. Running the script again upgrades.

The checksum proves the download matches the release; it does not prove the script itself. If you would rather read it
first: download `install.sh`, read it, then run `sh install.sh`.

## By hand

### macOS

1. Open the `.dmg` and drag **TimeOps** to **Applications**.
2. Open TimeOps. macOS says it *cannot verify the developer*: this build is not signed with an Apple Developer ID yet.
3. **System Settings → Privacy & Security**, scroll down, **Open Anyway**, confirm. (From macOS 15 on, right-click →
   Open no longer skips this.) Only the first open needs it.

Or, from a terminal, instead of steps 2–3: `xattr -dr com.apple.quarantine /Applications/TimeOps.app`.

Installed with the script, or updated from inside the app, TimeOps opens without this step: only files downloaded by a
browser carry the flag macOS checks.

### Linux: AppImage

```bash
chmod +x TimeOps_*_amd64.AppImage
./TimeOps_*_amd64.AppImage
```

AppImages need FUSE 2: `sudo apt install libfuse2` (Ubuntu 24.04: `libfuse2t64`). TimeOps also needs WebKitGTK 4.1 and
a credential store (GNOME Keyring or KWallet), present on most desktops.

### Linux: .deb

```bash
sudo apt install ./TimeOps_*_amd64.deb
```

It pulls git, WebKitGTK and libsecret. A `.deb` does not update itself: install the next one the same way.

## First start

1. TimeOps creates its **master key** and stores it in the Keychain (macOS) or the Secret Service (Linux). macOS may ask
   to allow access: choose **Always Allow**. See [the master key](master-key.md): keep a copy.
2. The first visit creates the first `system admin`, like the web version.

Where TimeOps keeps its data:

| | macOS | Linux |
|---|---|---|
| Database | `~/Library/Application Support/TimeOps/timeops.db` | `~/.local/share/TimeOps/timeops.db` |
| Git cache | `~/Library/Caches/TimeOps/sources` | `~/.cache/TimeOps/sources` |
| Logs | `~/Library/Logs/TimeOps/api.log` | `~/.local/state/TimeOps/logs/api.log` |

TimeOps listens only on `127.0.0.1`, on a port it picks itself (the one of the last run when it is free). Nothing on
your network can reach it; you still sign in, because other programs on the same computer could.

## git

TimeOps uses git to fetch application sources from Git repositories. The desktop app uses the git of your system:

- **macOS**: git comes with Apple's free *Command Line Tools*. When they are missing, TimeOps says so at start and
  **Install** opens Apple's installer (a few minutes). Or run `xcode-select --install`.
- **Linux**: install the `git` package (`sudo apt install git`, `sudo dnf install git`, `sudo pacman -S git`,
  `sudo zypper install git`). The `.deb` does it for you.

Without git, everything works except deploys from Git, which fail with *git not found*. Restart TimeOps after
installing it.

## When it does not start

The window shows the error and the last lines of the log; the full log is `api.log` (table above).

| Message | What to do |
|---|---|
| *No credential store* (Linux) | Install and unlock GNOME Keyring (`gnome-keyring`) or KWallet, sign out and in, start TimeOps |
| *Master key missing* | The database exists but its key is gone from the Keychain / Secret Service: [restore the key](master-key.md#restore) |
| *did not answer in time* / *stopped* | Read `api.log`; a database from a newer TimeOps version cannot be opened by an older one |
