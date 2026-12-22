// LOCAL STAND-IN: replace with web A's on merge (web A's app start picks the adapter). The preview always uses the fake
// adapter: ?scenario=normal|nohc|empty|old|override.
window.Concord = window.Concord || {};
(function (C) {
  const q = new URLSearchParams(location.search);
  C.full.start(new C.FullFakeAdapter({ scenario: q.get("scenario") || "normal" }));
})(window.Concord);
