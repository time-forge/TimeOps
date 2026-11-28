//! Where the app keeps its data (spec "Data locations"). Absolute paths, nothing next to the binary.

use std::path::{Path, PathBuf};

pub const APP_DIR: &str = "TimeOps";
pub const DATABASE_FILE: &str = "timeops.db";
pub const SOURCES_DIR: &str = "sources";

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct DataPaths {
    pub database: PathBuf,
    pub sources_cache: PathBuf,
    pub logs: PathBuf,
}

/// The operating systems this shell supports today.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Os {
    MacOs,
    Linux,
}

impl DataPaths {
    /// `env` reads an environment variable (XDG_* on Linux); empty values count as unset.
    pub fn for_platform(os: Os, home: &Path, env: impl Fn(&str) -> Option<String>) -> Self {
        match os {
            Os::MacOs => {
                let library = home.join("Library");
                Self {
                    database: library.join("Application Support").join(APP_DIR).join(DATABASE_FILE),
                    sources_cache: library.join("Caches").join(APP_DIR).join(SOURCES_DIR),
                    logs: library.join("Logs").join(APP_DIR),
                }
            }
            Os::Linux => {
                let xdg = |name: &str, fallback: &str| {
                    env(name).filter(|v| !v.is_empty()).map(PathBuf::from).unwrap_or_else(|| home.join(fallback))
                };
                Self {
                    database: xdg("XDG_DATA_HOME", ".local/share").join(APP_DIR).join(DATABASE_FILE),
                    sources_cache: xdg("XDG_CACHE_HOME", ".cache").join(APP_DIR).join(SOURCES_DIR),
                    logs: xdg("XDG_STATE_HOME", ".local/state").join(APP_DIR).join("logs"),
                }
            }
        }
    }

    pub fn current() -> Self {
        let home = std::env::home_dir().expect("a home directory");
        let os = if cfg!(target_os = "macos") { Os::MacOs } else { Os::Linux };
        Self::for_platform(os, &home, |name| std::env::var(name).ok())
    }

    pub fn create_dirs(&self) -> std::io::Result<()> {
        for dir in [self.database.parent().expect("a parent"), &self.sources_cache, &self.logs] {
            std::fs::create_dir_all(dir)?;
        }
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn macos_paths() {
        let p = DataPaths::for_platform(Os::MacOs, Path::new("/Users/a"), |_| None);
        assert_eq!(p.database, PathBuf::from("/Users/a/Library/Application Support/TimeOps/timeops.db"));
        assert_eq!(p.sources_cache, PathBuf::from("/Users/a/Library/Caches/TimeOps/sources"));
        assert_eq!(p.logs, PathBuf::from("/Users/a/Library/Logs/TimeOps"));
    }

    #[test]
    fn linux_paths_follow_xdg_with_defaults() {
        let p = DataPaths::for_platform(Os::Linux, Path::new("/home/a"), |_| None);
        assert_eq!(p.database, PathBuf::from("/home/a/.local/share/TimeOps/timeops.db"));
        assert_eq!(p.sources_cache, PathBuf::from("/home/a/.cache/TimeOps/sources"));
        assert_eq!(p.logs, PathBuf::from("/home/a/.local/state/TimeOps/logs"));

        let p = DataPaths::for_platform(Os::Linux, Path::new("/home/a"), |n| match n {
            "XDG_DATA_HOME" => Some("/data".into()),
            "XDG_CACHE_HOME" => Some(String::new()),
            _ => None,
        });
        assert_eq!(p.database, PathBuf::from("/data/TimeOps/timeops.db"));
        assert_eq!(p.sources_cache, PathBuf::from("/home/a/.cache/TimeOps/sources"));
    }
}
