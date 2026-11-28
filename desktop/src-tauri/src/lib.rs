//! TimeOps desktop shell (docs/superpowers/specs/2026-11-27-desktop-app-design.md): starts the TimeOps Api as a
//! sidecar on a loopback port, keeps the master key in the OS credential store, and shows the web UI in one window.

mod git_check;
mod master_key;
mod navigation;
mod paths;
mod secret;
mod sidecar;
mod state;
mod updates;
mod upgrade;

use master_key::{KeyError, OsKeyStore};
use paths::DataPaths;
use secret::SecretString;
use serde_json::json;
use sidecar::{Sidecar, SidecarConfig, StartError};
use state::{ShellState, STATE_FILE};
use std::path::PathBuf;
use std::sync::{Arc, Mutex};
use tauri::webview::{DownloadEvent, NewWindowResponse};
use tauri::{WebviewUrl, WebviewWindowBuilder};
use url::Url;
use tauri::menu::{Menu, MenuItem, MenuItemKind, PredefinedMenuItem};
use tauri::{AppHandle, Manager, RunEvent};
use tauri_plugin_dialog::{DialogExt, MessageDialogButtons, MessageDialogKind};

/// The one window; the capability in `capabilities/default.json` names it.
pub const MAIN_WINDOW: &str = "main";
const MENU_SHOW_MASTER_KEY: &str = "show-master-key";
const MENU_CHECK_UPDATES: &str = "check-updates";
const API_RESOURCE_DIR: &str = "api";
const HELM_BINARY: &str = "helm";
const USER_GUIDE_MASTER_KEY: &str = "docs/user-guide/desktop/master-key.md";

/// Shared between the startup thread, the menu and the exit handler.
#[derive(Default)]
struct Shell {
    sidecar: Mutex<Option<Sidecar>>,
    master_key: Mutex<Option<SecretString>>,
    /// The Api's origin once it is ready: the only web origin allowed in the window.
    app_origin: Arc<Mutex<Option<Url>>>,
}

const LOADING_PAGE: &str = "index.html";
const WINDOW_TITLE: &str = "TimeOps";
const DOWNLOAD_FALLBACK_NAME: &str = "download";

pub fn run() {
    let app = tauri::Builder::default()
        // A second launch focuses the running app: two Apis on one SQLite file would confuse the user.
        .plugin(tauri_plugin_single_instance::init(|app, _args, _cwd| {
            if let Some(window) = app.get_webview_window(MAIN_WINDOW) {
                let _ = window.unminimize();
                let _ = window.set_focus();
            }
        }))
        .plugin(tauri_plugin_dialog::init())
        .plugin(tauri_plugin_updater::Builder::new().build())
        .manage(Shell::default())
        .menu(build_menu)
        .on_menu_event(|app, event| {
            if event.id() == MENU_SHOW_MASTER_KEY {
                show_master_key(app);
            } else if event.id() == MENU_CHECK_UPDATES {
                updates::check(app, true);
            }
        })
        .setup(|app| {
            create_main_window(app.handle())?;
            let handle = app.handle().clone();
            std::thread::spawn(move || startup(&handle));
            Ok(())
        })
        .build(tauri::generate_context!())
        .expect("error while building the TimeOps desktop app");

    app.run(|app, event| {
        if let RunEvent::Exit = event {
            stop_sidecar(app);
        }
    });
}

/// The one window, built here (not in tauri.conf.json) to attach the navigation and download handlers.
fn create_main_window(app: &AppHandle) -> tauri::Result<()> {
    let origin = app.state::<Shell>().app_origin.clone();
    let downloads = app.path().download_dir().ok();
    let saved = app.clone();
    WebviewWindowBuilder::new(app, MAIN_WINDOW, WebviewUrl::App(LOADING_PAGE.into()))
        .title(WINDOW_TITLE)
        .inner_size(1440.0, 900.0)
        .min_inner_size(960.0, 600.0)
        // Links to other origins (docs, GitHub, dashboards) open in the system browser, never in the app window.
        .on_navigation(move |url| {
            let internal = navigation::is_internal(url, origin.lock().unwrap().as_ref());
            if !internal {
                let _ = tauri_plugin_opener::open_url(url.as_str(), None::<&str>);
            }
            internal
        })
        .on_new_window(|url, _features| {
            let _ = tauri_plugin_opener::open_url(url.as_str(), None::<&str>);
            NewWindowResponse::Deny
        })
        // The webview drops downloads (pod logs) unless told where to put them: ~/Downloads, never overwriting.
        .on_download(move |_webview, event| {
            match event {
                DownloadEvent::Requested { url, destination } => {
                    let Some(dir) = downloads.as_deref() else { return false };
                    let name = destination
                        .file_name()
                        .and_then(|n| n.to_str())
                        .filter(|n| !n.is_empty())
                        .map(str::to_owned)
                        .or_else(|| url.path_segments().and_then(|mut s| s.next_back()).map(str::to_owned))
                        .filter(|n| !n.is_empty())
                        .unwrap_or_else(|| DOWNLOAD_FALLBACK_NAME.into());
                    *destination = navigation::unique_path(dir, &name);
                }
                DownloadEvent::Finished { path: Some(path), success: true, .. } => {
                    saved.dialog().message(format!("Saved to {}", path.display())).title("Download").show(|_| {});
                }
                _ => {}
            }
            true
        })
        .build()?;
    Ok(())
}

/// The platform's default menu, plus the shell's items at the top of its first submenu (the app menu on macOS).
fn build_menu(app: &AppHandle) -> tauri::Result<Menu<tauri::Wry>> {
    let menu = Menu::default(app)?;
    let updates = MenuItem::with_id(app, MENU_CHECK_UPDATES, "Check for Updates…", true, None::<&str>)?;
    let show_key = MenuItem::with_id(app, MENU_SHOW_MASTER_KEY, "Show Master Key…", true, None::<&str>)?;
    if let Some(MenuItemKind::Submenu(first)) = menu.items()?.first() {
        first.insert_items(&[&updates, &show_key, &PredefinedMenuItem::separator(app)?], 1)?;
    }
    Ok(menu)
}

fn startup(app: &AppHandle) {
    let paths = DataPaths::current();
    if let Err(e) = paths.create_dirs() {
        return fail(app, "TimeOps could not create its data folders", &e.to_string(), None);
    }
    let state_path = app.path().app_config_dir().map(|d| d.join(STATE_FILE)).ok();
    let state = state_path.as_deref().map(ShellState::load).unwrap_or_default();

    // git comes from the system: say so now, not when the first deploy from Git fails. Never blocks the start.
    if !state.git_notice_dismissed && !git_check::git_available() {
        let (handle, path) = (app.clone(), state_path.clone());
        std::thread::spawn(move || {
            if git_check::notify(&handle) == git_check::Choice::DontShowAgain {
                if let Some(path) = path {
                    let _ = ShellState::update(&path, |s| s.git_notice_dismissed = true);
                }
            }
        });
    }

    let key = match OsKeyStore::new().and_then(|store| {
        master_key::load_or_create(&store, paths.database.exists().then(|| paths.database.clone()))
    }) {
        Ok(key) => key,
        Err(e) => {
            let (title, message) = key_error_text(&e);
            return fail(app, title, &message, None);
        }
    };
    *app.state::<Shell>().master_key.lock().unwrap() = Some(key.clone());

    let config = match sidecar_config(app, paths, key) {
        Ok(config) => config,
        Err(message) => return fail(app, "TimeOps is incomplete", &message, None),
    };

    // An update may migrate the database: copy it while the Api is not running.
    let version = app.package_info().version.to_string();
    if let Err(e) = upgrade::backup_before_upgrade(&config.paths.database, state.last_version.as_deref(), &version) {
        return fail(app, "TimeOps could not back up its database before the update", &e.to_string(), None);
    }

    match sidecar::start_with_retry(state.preferred_port, |port| Sidecar::start(&config, port)) {
        Ok(sidecar) => {
            if let Some(path) = &state_path {
                let port = sidecar.url.port();
                let _ = ShellState::update(path, |s| {
                    s.preferred_port = port;
                    s.last_version = Some(version.clone());
                });
            }
            let url = sidecar.url.clone();
            *app.state::<Shell>().app_origin.lock().unwrap() = Some(url.clone());
            *app.state::<Shell>().sidecar.lock().unwrap() = Some(sidecar);
            if let Some(window) = app.get_webview_window(MAIN_WINDOW) {
                let _ = window.navigate(url);
            }
            updates::check(app, false);
        }
        Err(e) => {
            let (message, log) = start_error_text(&e, &config);
            fail(app, "TimeOps could not start", &message, log);
        }
    }
}

fn sidecar_config(app: &AppHandle, paths: DataPaths, master_key: SecretString) -> Result<SidecarConfig, String> {
    let api_dir = app.path().resource_dir().map_err(|e| e.to_string())?.join(API_RESOURCE_DIR);
    // Tauri puts external binaries next to the shell's executable.
    let helm = std::env::current_exe()
        .map_err(|e| e.to_string())?
        .parent()
        .map(|dir| dir.join(HELM_BINARY))
        .unwrap_or_else(|| PathBuf::from(HELM_BINARY));
    Ok(SidecarConfig { api_dir, helm, paths, master_key })
}

fn key_error_text(e: &KeyError) -> (&'static str, String) {
    match e {
        KeyError::NoCredentialStore(detail) => (
            "No credential store",
            format!(
                "TimeOps keeps its master key in the system's credential store, and none answered ({detail}). \
                 On Linux, install and unlock GNOME Keyring or KWallet (package gnome-keyring or kwalletmanager), \
                 sign out and in again, then restart TimeOps."
            ),
        ),
        KeyError::MissingForExistingDatabase { database } => (
            "Master key missing",
            format!(
                "The database {} exists, but its master key is no longer in the credential store. Without that key \
                 TimeOps cannot read the stored secrets, so it does not create a new one. Restore the key as \
                 described in {USER_GUIDE_MASTER_KEY}.",
                database.display()
            ),
        ),
        KeyError::Store(detail) => ("Credential store error", detail.clone()),
    }
}

fn start_error_text(e: &StartError, config: &SidecarConfig) -> (String, Option<String>) {
    let logs = config.paths.logs.join(sidecar::LOG_FILE);
    match e {
        StartError::Exited { code, log } => {
            (format!("The TimeOps service stopped (exit code {code:?}). Full log: {}", logs.display()), Some(log.clone()))
        }
        StartError::Timeout { log } => {
            (format!("The TimeOps service did not answer in time. Full log: {}", logs.display()), Some(log.clone()))
        }
        StartError::Spawn(detail) => (format!("The TimeOps service could not be started: {detail}"), None),
    }
}

/// Shows the error view of the local loading page (no IPC: window.eval).
fn fail(app: &AppHandle, title: &str, message: &str, log: Option<String>) {
    let payload = json!({ "title": title, "message": message, "log": log });
    if let Some(window) = app.get_webview_window(MAIN_WINDOW) {
        let _ = window.eval(format!("window.timeopsStartupFailed({payload})"));
    }
}

fn show_master_key(app: &AppHandle) {
    let key = app.state::<Shell>().master_key.lock().unwrap().clone();
    let Some(key) = key else { return };
    let handle = app.clone();
    app.dialog()
        .message(
            "The master key decrypts every secret TimeOps stores. Anyone who has it and a copy of the database can \
             read them. Show it now?",
        )
        .title("Show Master Key")
        .kind(MessageDialogKind::Warning)
        .buttons(MessageDialogButtons::OkCancelCustom("Show".into(), "Cancel".into()))
        .show(move |show| {
            if show {
                handle
                    .dialog()
                    .message(format!(
                        "{}\n\nKeep a copy apart from the database (a password manager). See {USER_GUIDE_MASTER_KEY}.",
                        key.expose()
                    ))
                    .title("Master Key")
                    .show(|_| {});
            }
        });
}

fn stop_sidecar(app: &AppHandle) {
    if let Some(sidecar) = app.state::<Shell>().sidecar.lock().unwrap().take() {
        sidecar.shutdown(sidecar::SHUTDOWN_GRACE);
    }
}

#[cfg(test)]
mod tests {
    const CAPABILITY: &str = include_str!("../capabilities/default.json");

    #[test]
    fn config_grants_no_remote_ipc() {
        let capability: serde_json::Value = serde_json::from_str(CAPABILITY).unwrap();
        assert!(capability.get("remote").is_none(), "the web UI origin must never get IPC");
        assert_eq!(capability["windows"], serde_json::json!([super::MAIN_WINDOW]));
        assert_eq!(capability["permissions"], serde_json::json!([]), "the loading page needs no IPC either");
    }
}
