// The shell's local page: "starting" until the sidecar is ready. On failure the shell calls
// window.timeopsStartupFailed({ title, message, log }) through window.eval (desktop/src-tauri/src/lib.rs): no IPC.
window.timeopsStartupFailed = function (p) {
  p = p || {};
  document.getElementById("starting").hidden = true;
  document.getElementById("failed").hidden = false;
  if (p.title) document.getElementById("failed-title").textContent = p.title;
  document.getElementById("failed-message").textContent = p.message || "";
  var log = document.getElementById("failed-log");
  if (p.log) { log.textContent = p.log; log.hidden = false; }
};
