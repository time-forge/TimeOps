// Theme before first paint (no light flash): same key and default as src/lib/theme.ts.
// A file, not an inline script: the Api's Content-Security-Policy allows scripts from this origin only.
;(function () {
  var choice = "dark"
  try {
    choice = localStorage.getItem("timeops.theme") || "dark"
  } catch (e) {}
  var dark =
    choice === "dark" ||
    (choice === "system" && window.matchMedia("(prefers-color-scheme: dark)").matches)
  document.documentElement.classList.toggle("dark", dark)
})()
