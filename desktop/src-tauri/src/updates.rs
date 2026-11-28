//! Auto-update (spec "Updates"): signed packages from the GitHub Release's latest.json.

use semver::Version;
use tauri::AppHandle;
use tauri_plugin_dialog::{DialogExt, MessageDialogButtons};
use tauri_plugin_updater::UpdaterExt;

/// Every release attaches latest.json; GitHub's "latest" never points at a pre-release.
pub const ENDPOINT: &str = "https://github.com/time-forge/TimeOps/releases/latest/download/latest.json";
/// The updater's public key, baked in at build time by CI (`TIMEOPS_UPDATER_PUBKEY`). Local builds have none:
/// their updater is off.
pub const PUBKEY: Option<&str> = option_env!("TIMEOPS_UPDATER_PUBKEY");
const TITLE: &str = "Software Update";

/// Offer `latest` to an install running `current`? Only newer versions; a pre-release never to a stable install.
pub fn should_offer(current: &str, latest: &str) -> bool {
    let parse = |v: &str| Version::parse(v.trim_start_matches('v')).ok();
    match (parse(current), parse(latest)) {
        (Some(current), Some(latest)) => latest > current && (latest.pre.is_empty() || !current.pre.is_empty()),
        _ => false,
    }
}

/// Checks for an update; `interactive` (menu) also answers "up to date" and errors. On confirm: install, restart.
pub fn check(app: &AppHandle, interactive: bool) {
    let app = app.clone();
    tauri::async_runtime::spawn(async move {
        let say = |message: String| {
            if interactive {
                app.dialog().message(message).title(TITLE).show(|_| {});
            }
        };
        let appimage = std::env::var(APPIMAGE_VARIABLE).ok();
        if channel(cfg!(target_os = "linux"), appimage.as_deref()) == Channel::PackageManager {
            return say("This copy of TimeOps was installed from a .deb package: install the next .deb from the \
                        Releases page (sudo apt install ./TimeOps_<version>_amd64.deb) or run the install script."
                .into());
        }
        let Some(pubkey) = PUBKEY.filter(|k| !k.is_empty()) else {
            return say("Updates are not configured for this build.".into());
        };
        let updater = app
            .updater_builder()
            .pubkey(pubkey)
            .endpoints(vec![ENDPOINT.parse().expect("valid endpoint")])
            .and_then(|b| b.version_comparator(|current, remote| should_offer(&current.to_string(), &remote.version.to_string())).build());
        let update = match updater {
            Ok(updater) => updater.check().await,
            Err(e) => return say(format!("Could not check for updates: {e}")),
        };
        let update = match update {
            Ok(Some(update)) => update,
            Ok(None) => return say(format!("TimeOps {} is the latest version.", app.package_info().version)),
            Err(e) => return say(format!("Could not check for updates: {e}")),
        };
        let notes = update.body.clone().unwrap_or_default();
        let install = app
            .dialog()
            .message(format!("TimeOps {} is available (you have {}).\n\n{notes}", update.version, update.current_version))
            .title(TITLE)
            .buttons(MessageDialogButtons::OkCancelCustom("Install and Restart".into(), "Later".into()))
            .blocking_show();
        if !install {
            return;
        }
        match update.download_and_install(|_, _| {}, || {}).await {
            // The exit handler stops the Api before the new version starts.
            Ok(()) => app.restart(),
            Err(e) => {
                app.dialog().message(format!("The update failed: {e}")).title(TITLE).show(|_| {});
            }
        }
    });
}

/// How this install gets updates.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Channel {
    /// macOS app, Linux AppImage: the in-app updater.
    InApp,
    /// Linux .deb (no `APPIMAGE` variable): the package manager; latest.json only carries the AppImage.
    PackageManager,
}

pub fn channel(linux: bool, appimage: Option<&str>) -> Channel {
    if linux && appimage.is_none_or(str::is_empty) { Channel::PackageManager } else { Channel::InApp }
}

/// Set by the AppImage runtime for the process it starts.
const APPIMAGE_VARIABLE: &str = "APPIMAGE";

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn deb_installs_update_through_the_package_manager() {
        assert_eq!(channel(false, None), Channel::InApp);
        assert_eq!(channel(true, Some("/home/a/.local/bin/timeops-desktop")), Channel::InApp);
        assert_eq!(channel(true, None), Channel::PackageManager);
        assert_eq!(channel(true, Some("")), Channel::PackageManager);
    }

    #[test]
    fn offers_only_newer_and_no_prerelease_to_stable() {
        assert!(should_offer("0.2.0", "0.2.1"));
        assert!(should_offer("0.2.0", "v0.3.0"));
        assert!(!should_offer("0.2.0", "0.2.0"));
        assert!(!should_offer("0.2.1", "0.2.0"));
        assert!(!should_offer("0.2.0", "0.3.0-rc.1"));
        assert!(should_offer("0.3.0-rc.1", "0.3.0-rc.2"));
        assert!(should_offer("0.3.0-rc.1", "0.3.0"));
        assert!(!should_offer("0.2.0", "not-a-version"));
    }
}
