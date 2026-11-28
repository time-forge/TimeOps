# Update the desktop app

TimeOps checks for a new version when it starts, and on **TimeOps → Check for Updates…** (on Linux: the first menu).
When one is available it shows the release notes; **Install and Restart** downloads it, checks its signature and
restarts TimeOps. Pre-releases are never offered.

- **macOS** and the Linux **AppImage** update this way.
- **.deb**: the app does not update itself (**Check for Updates…** says so); download the next `.deb` and
  `sudo apt install ./TimeOps_*_amd64.deb`.
- The install script upgrades too: run it again.

**macOS, this build:** after each update macOS asks once more to allow TimeOps to read its master key from the
Keychain. Choose **Always Allow**. (The app is not signed with an Apple Developer ID yet; each build has a new
signature and the Keychain asks again. A signed build will not ask.)

**Before a new version starts for the first time**, TimeOps copies the database next to itself:
`timeops.db.bak-<previous version>`. If an
update goes wrong, quit TimeOps, install the previous version, and replace `timeops.db` with that copy (see
[backup](backup.md#restore)). Delete old copies when you no longer need them.
