// Prevents an extra console window on Windows in release builds (no Windows build yet; kept for later).
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

fn main() {
    timeops_desktop_lib::run()
}
