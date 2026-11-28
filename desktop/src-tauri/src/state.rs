//! What the shell remembers between runs (JSON in the app config dir). Never secrets.

use serde::{Deserialize, Serialize};
use std::path::Path;

pub const STATE_FILE: &str = "shell-state.json";

#[derive(Debug, Default, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct ShellState {
    /// The Api's port of the last run: a stable origin keeps the web UI's local storage.
    pub preferred_port: Option<u16>,
    /// "Don't show again" on the git notice.
    pub git_notice_dismissed: bool,
    /// The app version that last started the Api: a different one means an update, so the database is copied first.
    pub last_version: Option<String>,
}

impl ShellState {
    /// A missing or unreadable file is the default state.
    pub fn load(path: &Path) -> Self {
        std::fs::read_to_string(path).ok().and_then(|s| serde_json::from_str(&s).ok()).unwrap_or_default()
    }

    /// Load, change, save under one process-wide lock: the startup thread and the git notice both write the file.
    pub fn update(path: &Path, change: impl FnOnce(&mut ShellState)) -> std::io::Result<ShellState> {
        static LOCK: std::sync::Mutex<()> = std::sync::Mutex::new(());
        let _guard = LOCK.lock().unwrap_or_else(|e| e.into_inner());
        let mut state = Self::load(path);
        change(&mut state);
        state.save(path)?;
        Ok(state)
    }

    pub fn save(&self, path: &Path) -> std::io::Result<()> {
        if let Some(dir) = path.parent() {
            std::fs::create_dir_all(dir)?;
        }
        std::fs::write(path, serde_json::to_vec_pretty(self).expect("serializable"))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn shell_state_roundtrip_and_missing_file() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("sub").join(STATE_FILE);
        assert_eq!(ShellState::load(&path), ShellState::default());

        let state = ShellState { preferred_port: Some(53124), git_notice_dismissed: true, last_version: Some("0.2.0".into()) };
        state.save(&path).unwrap();
        assert_eq!(ShellState::load(&path), state);

        let updated = ShellState::update(&path, |s| s.preferred_port = None).unwrap();
        assert!(updated.git_notice_dismissed, "update keeps the other fields");
        assert_eq!(ShellState::load(&path), updated);

        std::fs::write(&path, b"{not json").unwrap();
        assert_eq!(ShellState::load(&path), ShellState::default());
    }
}
