//! Before a new version starts the Api for the first time (it may migrate the database), the shell copies the
//! database. The Api is not running yet, so a file copy is consistent; the `-wal` / `-shm` files go along.

use std::path::{Path, PathBuf};

pub const BACKUP_SUFFIX: &str = ".bak-";
const PARTIAL_SUFFIX: &str = ".partial";
const SIDE_FILES: [&str; 2] = ["-wal", "-shm"];

/// `timeops.db.bak-<last version>` when the version changed and the database exists; None otherwise.
pub fn backup_before_upgrade(database: &Path, last_version: Option<&str>, current: &str) -> std::io::Result<Option<PathBuf>> {
    let Some(last) = last_version.filter(|v| *v != current) else { return Ok(None) };
    if !database.exists() {
        return Ok(None);
    }
    let backup = with_suffix(database, &format!("{BACKUP_SUFFIX}{last}"));
    if backup.exists() {
        return Ok(Some(backup));
    }
    // Side files first, the database last: a backup under its final name is always complete.
    for side in SIDE_FILES {
        let source = with_suffix(database, side);
        if source.exists() {
            copy_atomically(&source, &with_suffix(&backup, side))?;
        }
    }
    copy_atomically(database, &backup)?;
    Ok(Some(backup))
}

fn with_suffix(path: &Path, suffix: &str) -> PathBuf {
    let mut name = path.as_os_str().to_owned();
    name.push(suffix);
    PathBuf::from(name)
}

/// Copied under a temporary name, renamed when complete: an interrupted copy never looks like a backup.
fn copy_atomically(source: &Path, target: &Path) -> std::io::Result<()> {
    let partial = with_suffix(target, PARTIAL_SUFFIX);
    std::fs::copy(source, &partial)?;
    std::fs::rename(&partial, target)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn db(dir: &Path) -> PathBuf {
        let db = dir.join("timeops.db");
        std::fs::write(&db, b"database").unwrap();
        db
    }

    #[test]
    fn version_change_copies_database_and_wal() {
        let dir = tempfile::tempdir().unwrap();
        let db = db(dir.path());
        std::fs::write(dir.path().join("timeops.db-wal"), b"wal").unwrap();

        let backup = backup_before_upgrade(&db, Some("0.2.0"), "0.3.0").unwrap().unwrap();

        assert_eq!(backup, dir.path().join("timeops.db.bak-0.2.0"));
        assert_eq!(std::fs::read(&backup).unwrap(), b"database");
        assert_eq!(std::fs::read(dir.path().join("timeops.db.bak-0.2.0-wal")).unwrap(), b"wal");
        assert!(!dir.path().join("timeops.db.bak-0.2.0-shm").exists());
        assert!(std::fs::read_dir(dir.path()).unwrap().all(|e| !e.unwrap().file_name().to_string_lossy().ends_with(PARTIAL_SUFFIX)));
    }

    #[test]
    fn same_version_first_run_or_no_database_copies_nothing() {
        let dir = tempfile::tempdir().unwrap();
        let db = db(dir.path());
        assert_eq!(backup_before_upgrade(&db, Some("0.3.0"), "0.3.0").unwrap(), None);
        assert_eq!(backup_before_upgrade(&db, None, "0.3.0").unwrap(), None);
        assert_eq!(backup_before_upgrade(&dir.path().join("missing.db"), Some("0.2.0"), "0.3.0").unwrap(), None);
        assert_eq!(std::fs::read_dir(dir.path()).unwrap().count(), 1);
    }

    #[test]
    fn an_existing_backup_is_kept() {
        let dir = tempfile::tempdir().unwrap();
        let db = db(dir.path());
        std::fs::write(dir.path().join("timeops.db.bak-0.2.0"), b"older copy").unwrap();

        backup_before_upgrade(&db, Some("0.2.0"), "0.3.0").unwrap();

        assert_eq!(std::fs::read(dir.path().join("timeops.db.bak-0.2.0")).unwrap(), b"older copy");
    }
}
