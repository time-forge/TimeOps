//! What stays in the window: the shell's local page and the sidecar's origin. Everything else opens in the
//! system browser. Downloads are saved to ~/Downloads (the webview ignores them otherwise).

use std::path::{Path, PathBuf};
use url::Url;

/// True for the shell's own loading page and for URLs of the Api's origin (same scheme, host and port).
pub fn is_internal(url: &Url, app_origin: Option<&Url>) -> bool {
    // A blob: URL carries its creator's origin ("blob:http://127.0.0.1:53124/<id>").
    if url.scheme() == BLOB {
        return Url::parse(url.path()).is_ok_and(|inner| is_internal(&inner, app_origin));
    }
    if url.scheme() == TAURI_SCHEME || url.host_str() == Some(TAURI_HOST) {
        return true;
    }
    app_origin.is_some_and(|origin| url.origin() == origin.origin())
}

const BLOB: &str = "blob";
/// The local page's origin: tauri://localhost (macOS), http://tauri.localhost (Linux).
const TAURI_SCHEME: &str = "tauri";
const TAURI_HOST: &str = "tauri.localhost";

/// A path in `dir` for `name` that does not exist yet: `name`, then `stem (1).ext`, `stem (2).ext`, …
pub fn unique_path(dir: &Path, name: &str) -> PathBuf {
    let first = dir.join(name);
    if !first.exists() {
        return first;
    }
    let path = Path::new(name);
    let stem = path.file_stem().and_then(|s| s.to_str()).unwrap_or(name);
    let ext = path.extension().and_then(|e| e.to_str()).map(|e| format!(".{e}")).unwrap_or_default();
    (1..)
        .map(|n| dir.join(format!("{stem} ({n}){ext}")))
        .find(|candidate| !candidate.exists())
        .expect("an unused name")
}

#[cfg(test)]
mod tests {
    use super::*;

    fn u(s: &str) -> Url {
        Url::parse(s).unwrap()
    }

    #[test]
    fn app_origin_and_loading_page_are_internal() {
        let app = u("http://127.0.0.1:53124/");
        assert!(is_internal(&u("http://127.0.0.1:53124/apps?x=1"), Some(&app)));
        assert!(is_internal(&u("tauri://localhost/index.html"), Some(&app)));
        assert!(is_internal(&u("http://tauri.localhost/index.html"), None));
        assert!(is_internal(&u("blob:http://127.0.0.1:53124/abc"), Some(&app)));
    }

    #[test]
    fn everything_else_is_external() {
        let app = u("http://127.0.0.1:53124/");
        for url in [
            "http://127.0.0.1:9999/",
            "https://127.0.0.1:53124/",
            "http://localhost:53124/",
            "https://github.com/cloudflare/cloudflared/releases",
            "mailto:someone@example.com",
        ] {
            assert!(!is_internal(&u(url), Some(&app)), "{url}");
        }
        assert!(!is_internal(&u("http://127.0.0.1:53124/"), None), "no origin before the Api is ready");
    }

    #[test]
    fn unique_path_never_overwrites() {
        let dir = tempfile::tempdir().unwrap();
        assert_eq!(unique_path(dir.path(), "pod.log"), dir.path().join("pod.log"));
        std::fs::write(dir.path().join("pod.log"), b"").unwrap();
        assert_eq!(unique_path(dir.path(), "pod.log"), dir.path().join("pod (1).log"));
        std::fs::write(dir.path().join("pod (1).log"), b"").unwrap();
        assert_eq!(unique_path(dir.path(), "pod.log"), dir.path().join("pod (2).log"));
        assert_eq!(unique_path(dir.path(), "README"), dir.path().join("README"));
    }
}
