// Loads the scripts named in this tag's data-load only when the page is opened from disk (page tests, screenshots: the
// fake adapter and its sample answers). Inside the window (https://app.concord.local/) it does nothing: those files are
// not in the exe (Concord.Desktop.csproj, WebDevOnly), so the window always runs on the real concord.exe.
(function () {
  if (location.protocol !== "file:") return;
  const me = document.currentScript;
  for (const src of ((me && me.dataset.load) || "").split(/\s+/).filter(Boolean)) document.write(`<script src="${src}"></script>`);
})();
