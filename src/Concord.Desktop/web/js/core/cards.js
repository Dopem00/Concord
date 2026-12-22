// The card registry. Each card (pages/*.js) registers:
//   id, title, icon, order       its place in the nav and on Home (Home sorts by level first, then this order)
//   load(ctx)                    reads its files through ctx.a -> a model { state: ok|empty|error|gone, ... }
//   tile(model, ctx)             the Home card (components.cardTile input)
//   page(model, ctx, sub)        the detail view HTML
//   text(model, ctx)             Copy as text: a plain summary for a forum post or a bug report
//   plan(ctx)                    what Check again runs: { title, steps: [{ id, label, args }] }
// ctx: { a: adapter, settings, setup (state\setup.json or null), status (status --json or null), now: Date }
window.Concord = window.Concord || {};
(function (C) {
  const list = [];
  const byId = {};
  function register(card) { list.push(card); byId[card.id] = card; list.sort((p, q) => p.order - q.order); }

  // a card's file: null when missing; a damaged or unreadable file becomes { error } so the card shows the error panel
  async function readOr(ctx, path) {
    try { return { data: await ctx.a.read(path) }; }
    catch (e) { return { error: Object.assign({ code: "io" }, e, { message: (e && e.message) || String(e) }) }; }
  }

  // a setup row (Preflight ids: housecarl, resaver, crash_logger, skse, ...)
  const tool = (ctx, id) => ((ctx.setup && ctx.setup.checks) || []).find((c) => c.id === id) || null;
  const has = (ctx, id) => { const r = tool(ctx, id); return !!r && r.status !== "missing" && r.status !== "info" && r.status !== "off"; };
  const houseCarlMissing = (ctx) => C.util.houseCarlGone(tool(ctx, "housecarl"));

  // levels in the order Home shows them
  const RANK = { needs: 0, error: 1, look: 2, ref: 3, ok: 4, empty: 5, gone: 6 };

  // error model for a card whose file could not be read
  const errorModel = (err, path) => ({ state: "error", level: "error", error: Object.assign({}, err, { first_line: err.message, step: null, path }) });

  C.cards = { list, byId, register, readOr, tool, has, houseCarlMissing, RANK, errorModel };
})(window.Concord);
