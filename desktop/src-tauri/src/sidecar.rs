//! The TimeOps Api as the shell's sidecar, unchanged: configured through ASP.NET Core's own settings only
//! (`ASPNETCORE_URLS`, `AllowedHosts`, the app's sections as environment variables). The shell picks the port, waits
//! for `/healthz`, writes the log file and stops the Api with SIGTERM.

use crate::paths::DataPaths;
use crate::secret::SecretString;
use std::collections::VecDeque;
use std::fs::{File, OpenOptions};
use std::io::{BufRead, BufReader, Read, Write};
use std::net::{TcpListener, TcpStream};
use std::path::{Path, PathBuf};
use std::process::{Child, Command, Stdio};
use std::sync::{Arc, Mutex};
use std::thread;
use std::time::{Duration, Instant};
use url::Url;

/// What the Api needs from the shell.
#[derive(Debug, Clone)]
pub struct SidecarConfig {
    pub api_dir: PathBuf,
    pub helm: PathBuf,
    pub paths: DataPaths,
    pub master_key: SecretString,
}

#[derive(Debug, PartialEq, Eq)]
pub enum StartError {
    Exited { code: Option<i32>, log: String },
    Timeout { log: String },
    Spawn(String),
}

/// Lines the error view shows when the Api fails to start.
pub const LOG_TAIL_LINES: usize = 50;
/// Long on purpose: the first start after an update may migrate a large database. The process exiting ends the wait
/// at once; only a hung Api waits this long.
pub const STARTUP_TIMEOUT: Duration = Duration::from_secs(10 * 60);
pub const SHUTDOWN_GRACE: Duration = Duration::from_secs(15);
pub const LOG_FILE: &str = "api.log";
pub const PID_FILE: &str = "api.pid";
const LOG_ROTATE_BYTES: u64 = 10 * 1024 * 1024;
const LOG_KEEP: u32 = 3;
pub const API_EXECUTABLE: &str = "TimeOps.Api";
const LOOPBACK: &str = "127.0.0.1";
const LOCALHOST: &str = "localhost";
/// The Api's liveness probe (backend ApiRoutes.Liveness).
const HEALTH_PATH: &str = "/healthz";
const HTTP_OK_PREFIXES: [&str; 2] = ["HTTP/1.1 200", "HTTP/1.0 200"];
const POLL: Duration = Duration::from_millis(250);
const PROBE_TIMEOUT: Duration = Duration::from_secs(2);

/// The preferred port when it is free on loopback, else one the OS hands out. The port is released again before the
/// Api binds it; a program grabbing it in between makes that start fail, and `start_with_retry` tries a fresh one.
pub fn pick_port(preferred: Option<u16>) -> std::io::Result<u16> {
    if let Some(port) = preferred.filter(|p| *p != 0) {
        if TcpListener::bind((LOOPBACK, port)).is_ok() {
            return Ok(port);
        }
    }
    Ok(TcpListener::bind((LOOPBACK, 0))?.local_addr()?.port())
}

/// The Api's environment, on top of the shell's own. Only settings the Api already reads.
pub fn environment(config: &SidecarConfig, port: u16) -> Vec<(String, String)> {
    vec![
        ("ASPNETCORE_ENVIRONMENT".into(), "Production".into()),
        // Workstation GC: one user on a desktop does not need a heap per core (server GC, ASP.NET's default).
        // Measured on the bundled Api: footprint 227 MB → 160 MB, no visible cost.
        ("DOTNET_gcServer".into(), "0".into()),
        // Loopback only, on the port the shell picked; overrides the image's 8080 default.
        ("ASPNETCORE_URLS".into(), format!("http://{LOOPBACK}:{port}")),
        // ASP.NET Core's host filtering: a web page that rebinds its own name to 127.0.0.1 (DNS rebinding) gets 400.
        ("AllowedHosts".into(), format!("{LOOPBACK};{LOCALHOST}")),
        ("Database__Provider".into(), "sqlite".into()),
        ("ConnectionStrings__TimeOps".into(), format!("Data Source={};Default Timeout=30", config.paths.database.display())),
        ("Sources__CacheDirectory".into(), config.paths.sources_cache.display().to_string()),
        ("Sources__GitPath".into(), "git".into()),
        ("Kubernetes__HelmPath".into(), config.helm.display().to_string()),
        // The Api removes Encryption__* from its own environment once read (helm and git never see it).
        ("Encryption__MasterKey".into(), config.master_key.expose().to_string()),
    ]
}

/// True for an HTTP response whose status line is 200.
pub fn is_ok_response(head: &str) -> bool {
    HTTP_OK_PREFIXES.iter().any(|p| head.starts_with(p))
}

/// One attempt on the preferred port; if the Api exits before answering, one more on a fresh port.
pub fn start_with_retry<T>(
    preferred: Option<u16>,
    mut attempt: impl FnMut(Option<u16>) -> Result<T, StartError>,
) -> Result<T, StartError> {
    match attempt(preferred) {
        Err(StartError::Exited { .. }) if preferred.is_some() => attempt(None),
        other => other,
    }
}

/// True when `command` (from `ps -o comm=`) is our Api: a stale one may be stopped, any other process never.
pub fn is_timeops_api(command: &str) -> bool {
    Path::new(command.trim()).file_name().is_some_and(|name| name == API_EXECUTABLE)
}

/// A running Api.
pub struct Sidecar {
    child: Child,
    pid_file: PathBuf,
    pub url: Url,
}

impl Sidecar {
    /// Starts the Api on `pick_port(preferred)` and waits until `/healthz` answers 200 (`STARTUP_TIMEOUT`).
    pub fn start(config: &SidecarConfig, preferred: Option<u16>) -> Result<Self, StartError> {
        let pid_file = config.paths.logs.join(PID_FILE);
        stop_stale(&pid_file);
        let port = pick_port(preferred).map_err(|e| StartError::Spawn(e.to_string()))?;
        let log = LogSink::open(&config.paths.logs).map_err(|e| StartError::Spawn(e.to_string()))?;

        let mut command = Command::new(config.api_dir.join(API_EXECUTABLE));
        command
            .current_dir(&config.api_dir) // content root: appsettings.json next to the Api
            .envs(environment(config, port))
            .stdin(Stdio::null())
            .stdout(Stdio::piped())
            .stderr(Stdio::piped());
        die_with_parent(&mut command);
        let mut child = command.spawn().map_err(|e| StartError::Spawn(e.to_string()))?;
        let _ = std::fs::write(&pid_file, child.id().to_string());
        log.pump(child.stdout.take().expect("piped"));
        log.pump(child.stderr.take().expect("piped"));

        let deadline = Instant::now() + STARTUP_TIMEOUT;
        loop {
            if healthy(port) {
                let url = Url::parse(&format!("http://{LOOPBACK}:{port}/")).expect("valid url");
                return Ok(Self { child, pid_file, url });
            }
            if let Ok(Some(status)) = child.try_wait() {
                let _ = std::fs::remove_file(&pid_file);
                return Err(StartError::Exited { code: status.code(), log: log.tail() });
            }
            if Instant::now() >= deadline {
                let _ = child.kill();
                let _ = child.wait();
                let _ = std::fs::remove_file(&pid_file);
                return Err(StartError::Timeout { log: log.tail() });
            }
            thread::sleep(POLL);
        }
    }

    /// SIGTERM (ASP.NET Core stops gracefully: runs release their leases), up to `grace`, then kill.
    pub fn shutdown(mut self, grace: Duration) {
        terminate(self.child.id());
        let deadline = Instant::now() + grace;
        while Instant::now() < deadline {
            if let Ok(Some(_)) = self.child.try_wait() {
                let _ = std::fs::remove_file(&self.pid_file);
                return;
            }
            thread::sleep(POLL);
        }
        let _ = self.child.kill();
        let _ = self.child.wait();
        let _ = std::fs::remove_file(&self.pid_file);
    }
}

/// GET /healthz on loopback; true on 200.
fn healthy(port: u16) -> bool {
    let Ok(mut stream) = TcpStream::connect_timeout(&(std::net::Ipv4Addr::LOCALHOST, port).into(), PROBE_TIMEOUT) else {
        return false;
    };
    let _ = stream.set_read_timeout(Some(PROBE_TIMEOUT));
    let request = format!("GET {HEALTH_PATH} HTTP/1.1\r\nHost: {LOOPBACK}:{port}\r\nConnection: close\r\n\r\n");
    if stream.write_all(request.as_bytes()).is_err() {
        return false;
    }
    let mut head = [0u8; 64];
    let n = stream.read(&mut head).unwrap_or(0);
    is_ok_response(&String::from_utf8_lossy(&head[..n]))
}

/// The shell was killed last time (crash, kill -9) and its Api kept running: stop it, but only if that pid is still
/// our Api (a pid can be reused by another program).
fn stop_stale(pid_file: &Path) {
    let Some(pid) = std::fs::read_to_string(pid_file).ok().and_then(|s| s.trim().parse::<u32>().ok()) else {
        return;
    };
    let command = Command::new("ps").args(["-p", &pid.to_string(), "-o", "comm="]).output();
    if command.is_ok_and(|o| is_timeops_api(&String::from_utf8_lossy(&o.stdout))) {
        terminate(pid);
        let deadline = Instant::now() + SHUTDOWN_GRACE;
        while Instant::now() < deadline && process_alive(pid) {
            thread::sleep(POLL);
        }
        if process_alive(pid) {
            // SAFETY: plain syscall on a pid we just checked is our Api.
            unsafe { libc::kill(pid as libc::pid_t, libc::SIGKILL) };
        }
    }
    let _ = std::fs::remove_file(pid_file);
}

fn terminate(pid: u32) {
    // SAFETY: plain syscall; the pid is our own child or a checked stale Api.
    unsafe { libc::kill(pid as libc::pid_t, libc::SIGTERM) };
}

/// Running, not a zombie (an exited process its parent has not reaped yet counts as gone).
fn process_alive(pid: u32) -> bool {
    Command::new("ps")
        .args(["-p", &pid.to_string(), "-o", "stat="])
        .output()
        .is_ok_and(|o| is_running_state(&String::from_utf8_lossy(&o.stdout)))
}

/// `ps -o stat=` output → running? Empty (no such process) or `Z…` (zombie) → false.
fn is_running_state(stat: &str) -> bool {
    let stat = stat.trim();
    !stat.is_empty() && !stat.starts_with('Z')
}

/// Linux: the kernel sends SIGTERM to the Api when the shell dies, even on kill -9. macOS has no such call; there the
/// pid file lets the next start stop a leftover Api.
#[cfg(target_os = "linux")]
fn die_with_parent(command: &mut Command) {
    use std::os::unix::process::CommandExt;
    // SAFETY: prctl is async-signal-safe; nothing else runs between fork and exec.
    unsafe {
        command.pre_exec(|| {
            libc::prctl(libc::PR_SET_PDEATHSIG, libc::SIGTERM);
            Ok(())
        });
    }
}

#[cfg(not(target_os = "linux"))]
fn die_with_parent(_command: &mut Command) {}

/// The Api's output: appended to `logs/api.log` (rotated at start) and kept as a short tail for the error view.
#[derive(Clone)]
struct LogSink {
    file: Arc<Mutex<File>>,
    tail: Arc<Mutex<VecDeque<String>>>,
}

impl LogSink {
    fn open(dir: &Path) -> std::io::Result<Self> {
        std::fs::create_dir_all(dir)?;
        let path = dir.join(LOG_FILE);
        if std::fs::metadata(&path).map(|m| m.len() > LOG_ROTATE_BYTES).unwrap_or(false) {
            for n in (1..LOG_KEEP).rev() {
                let _ = std::fs::rename(dir.join(format!("{LOG_FILE}.{n}")), dir.join(format!("{LOG_FILE}.{}", n + 1)));
            }
            let _ = std::fs::rename(&path, dir.join(format!("{LOG_FILE}.1")));
        }
        let file = OpenOptions::new().create(true).append(true).open(path)?;
        Ok(Self { file: Arc::new(Mutex::new(file)), tail: Arc::new(Mutex::new(VecDeque::with_capacity(LOG_TAIL_LINES))) })
    }

    fn pump(&self, stream: impl Read + Send + 'static) {
        let sink = self.clone();
        thread::spawn(move || {
            for line in BufReader::new(stream).lines().map_while(Result::ok) {
                sink.write(&line);
            }
        });
    }

    fn write(&self, line: &str) {
        if let Ok(mut file) = self.file.lock() {
            let _ = writeln!(file, "{line}");
        }
        if let Ok(mut tail) = self.tail.lock() {
            if tail.len() == LOG_TAIL_LINES {
                tail.pop_front();
            }
            tail.push_back(line.to_string());
        }
    }

    fn tail(&self) -> String {
        // Give the reader threads a moment to drain what the process wrote before it exited.
        thread::sleep(POLL);
        self.tail.lock().map(|t| t.iter().cloned().collect::<Vec<_>>().join("\n")).unwrap_or_default()
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashMap;

    fn config() -> SidecarConfig {
        SidecarConfig {
            api_dir: PathBuf::from("/app/api"),
            helm: PathBuf::from("/app/helm"),
            paths: DataPaths::for_platform(crate::paths::Os::MacOs, Path::new("/Users/a"), |_| None),
            master_key: SecretString::new("c2VjcmV0LWtleS0zMi1ieXRlcy1sb25nLi4uLi4uLi4=".into()),
        }
    }

    #[test]
    fn pick_port_uses_the_preferred_port_when_free() {
        let free = TcpListener::bind((LOOPBACK, 0)).unwrap().local_addr().unwrap().port();
        assert_eq!(pick_port(Some(free)).unwrap(), free);
        assert_ne!(pick_port(None).unwrap(), 0);
    }

    #[test]
    fn pick_port_falls_back_when_the_preferred_port_is_taken() {
        let held = TcpListener::bind((LOOPBACK, 0)).unwrap();
        let port = held.local_addr().unwrap().port();
        let picked = pick_port(Some(port)).unwrap();
        assert_ne!(picked, port);
        assert_ne!(picked, 0);
    }

    #[test]
    fn env_uses_only_settings_the_api_already_reads() {
        let config = config();
        let env: HashMap<_, _> = environment(&config, 50000).into_iter().collect();
        assert_eq!(env["ASPNETCORE_URLS"], "http://127.0.0.1:50000");
        assert_eq!(env["AllowedHosts"], "127.0.0.1;localhost");
        assert_eq!(env["ASPNETCORE_ENVIRONMENT"], "Production");
        assert_eq!(
            env["ConnectionStrings__TimeOps"],
            "Data Source=/Users/a/Library/Application Support/TimeOps/timeops.db;Default Timeout=30"
        );
        assert_eq!(env["Database__Provider"], "sqlite");
        assert_eq!(env["Sources__CacheDirectory"], "/Users/a/Library/Caches/TimeOps/sources");
        assert_eq!(env["Sources__GitPath"], "git");
        assert_eq!(env["Kubernetes__HelmPath"], "/app/helm");
        assert_eq!(env["Encryption__MasterKey"], config.master_key.expose());
        assert_eq!(env["DOTNET_gcServer"], "0");
        assert_eq!(env.len(), 10);
        assert!(!format!("{config:?}").contains(config.master_key.expose()));
    }

    #[test]
    fn ok_response_is_status_200_only() {
        assert!(is_ok_response("HTTP/1.1 200 OK\r\nContent-Length: 7"));
        assert!(!is_ok_response("HTTP/1.1 503 Service Unavailable"));
        assert!(!is_ok_response("HTTP/1.1 400 Bad Request"));
        assert!(!is_ok_response(""));
    }

    #[test]
    fn retries_once_on_a_fresh_port_when_the_api_exits() {
        let mut seen = Vec::new();
        let result = start_with_retry(Some(50000), |port| {
            seen.push(port);
            if port.is_some() { Err(StartError::Exited { code: Some(1), log: String::new() }) } else { Ok(42) }
        });
        assert_eq!(result, Ok(42));
        assert_eq!(seen, vec![Some(50000), None]);
    }

    #[test]
    fn no_retry_after_a_timeout_or_without_a_preferred_port() {
        let mut calls = 0;
        let result: Result<(), _> = start_with_retry(Some(50000), |_| {
            calls += 1;
            Err(StartError::Timeout { log: String::new() })
        });
        assert_eq!(calls, 1);
        assert!(matches!(result, Err(StartError::Timeout { .. })));

        let mut seen = Vec::new();
        let _ = start_with_retry::<()>(None, |port| {
            seen.push(port);
            Err(StartError::Exited { code: Some(1), log: String::new() })
        });
        assert_eq!(seen, vec![None]);
    }

    #[test]
    fn zombies_and_missing_processes_are_not_running() {
        assert!(is_running_state("S"));
        assert!(is_running_state("Ss+\n"));
        assert!(!is_running_state("Z"));
        assert!(!is_running_state("Z+"));
        assert!(!is_running_state(""));
    }

    #[test]
    fn only_our_api_counts_as_stale() {
        assert!(is_timeops_api("/Applications/TimeOps.app/Contents/Resources/api/TimeOps.Api"));
        assert!(is_timeops_api("TimeOps.Api"));
        assert!(!is_timeops_api("/usr/bin/ssh"));
        assert!(!is_timeops_api("TimeOps.Api.Other"));
        assert!(!is_timeops_api(""));
    }

    /// Against the unchanged Api built by deploy/desktop/build-sidecar.sh: `cargo test -- --ignored real_api`.
    #[test]
    #[ignore]
    fn real_api_starts_reuses_port_rejects_foreign_hosts_and_stops() {
        let root = tempfile::tempdir().unwrap();
        let mut config = config();
        config.api_dir = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("binaries/api");
        config.paths = DataPaths::for_platform(crate::paths::Os::Linux, root.path(), |_| None);
        config.paths.create_dirs().unwrap();
        config.master_key = SecretString::new("VGltZU9wcyB0ZXN0IG1hc3RlciBrZXkgLSAzMiBieXQ=".into());

        let first = start_with_retry(None, |p| Sidecar::start(&config, p)).unwrap();
        let port = first.url.port().unwrap();
        assert_eq!(first.url.host_str(), Some(LOOPBACK));
        assert!(config.paths.logs.join(PID_FILE).exists());

        // DNS rebinding: a foreign Host header is refused by host filtering.
        let mut stream = TcpStream::connect((LOOPBACK, port)).unwrap();
        stream.write_all(b"GET /healthz HTTP/1.1\r\nHost: evil.example\r\nConnection: close\r\n\r\n").unwrap();
        let mut head = String::new();
        let _ = stream.read_to_string(&mut head);
        assert!(head.starts_with("HTTP/1.1 400"), "{head}");

        first.shutdown(SHUTDOWN_GRACE);
        assert!(!config.paths.logs.join(PID_FILE).exists());

        // Port free again → reused; held by another program → another one.
        let again = start_with_retry(Some(port), |p| Sidecar::start(&config, p)).unwrap();
        assert_eq!(again.url.port(), Some(port));
        again.shutdown(SHUTDOWN_GRACE);
        let hold = TcpListener::bind((LOOPBACK, port)).unwrap();
        let other = start_with_retry(Some(port), |p| Sidecar::start(&config, p)).unwrap();
        assert_ne!(other.url.port(), Some(port));
        drop(hold);

        // A leftover Api (the shell was killed): the next start stops it first.
        let leftover_pid = other.child.id();
        std::mem::forget(other);
        let next = start_with_retry(None, |p| Sidecar::start(&config, p)).unwrap();
        assert!(!process_alive(leftover_pid), "the leftover Api was not stopped");
        next.shutdown(SHUTDOWN_GRACE);
    }
}
