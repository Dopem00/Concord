using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Decide;

namespace Concord.Core.Live;

/// <summary>One page with every setting of every mod menu, made from a dump: a single HTML file that needs neither the game
/// nor the internet, with a search box (concord live page).</summary>
public static class McmPage
{
    /// <param name="made">when the dump was made, as the page says it</param>
    /// <param name="game">the mod list's translation files, see McmWords</param>
    /// <returns>the page, and how many menus and settings it shows</returns>
    public static (string Html, int Menus, int Settings) Build(JsonObject dump, IEnumerable<SettingRow> settings, string made,
        IReadOnlyDictionary<string, string>? game = null)
    {
        var words = new McmWords(settings, game);
        var body = new StringBuilder();
        var (menus, count) = (0, 0);
        var empty = new List<string>();
        var byMenu = McmDumps.Options(dump).Where(d => d.Type is "toggle" or "slider" or "menu" or "keymap" or "color" or "input" or "text").ToLookup(d => d.Menu);
        foreach (var menu in (dump["mods"] as JsonArray ?? []).OfType<JsonObject>()
                     .Select(m => (Menu: m, Script: McmDumps.Text(m["script"]), Name: words.Of(McmDumps.Text(m["script"]), McmDumps.Text(m["name"]))))
                     .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
        {
            var name = menu.Name.Length > 0 ? menu.Name : menu.Script;
            var options = byMenu[menu.Menu].Where(d => d.Label.Length > 0 || d.State.Length > 0).ToList();
            if (options.Count == 0) { empty.Add(name); continue; }
            menus++;
            count += options.Count;
            body.Append($"<details class=menu><summary><b>{E(name)}</b> <span class=n>{options.Count}</span></summary>\n");
            // the menu's own page order
            foreach (var page in options.GroupBy(d => d.Page))
            {
                body.Append("<section>");
                if (page.Key.Length > 0) body.Append($"<h3>{E(words.Of(menu.Script, page.Key))}</h3>");
                body.Append("<table>\n");
                foreach (var d in page) Row(body, d, words);
                body.Append("</table></section>\n");
            }
            body.Append("</details>\n");
        }
        if (empty.Count > 0) body.Append($"<p class=q>No settings read: {E(string.Join(", ", empty))}</p>\n");
        var note = dump["stopped"] != null || dump["error"] != null
            ? "<p class=q>This dump was cut short: some menus are missing.</p>" : "";
        var html = Head + $"<p class=q>{menus} menus, {count} settings, read from the game {E(made)}. The page does not follow later changes.</p>{note}\n" + Search + body + Script;
        return (html, menus, count);
    }

    private static void Row(StringBuilder sb, DumpOption d, McmWords words)
    {
        var (value, more, changed) = Value(d, raw => words.Of(d.Script, raw));
        var label = d.Label.Length > 0 ? words.Of(d.Script, d.Label) : d.State;
        sb.Append($"<tr data-t={d.Type}{(changed ? " data-c" : "")}><td>{E(label)}</td><td>{value}</td><td class=q>{E(more)}</td></tr>\n");
    }

    /// <summary>The value as the player reads it (HTML), what else the dump knows about it, and whether it is off the mod's
    /// default (false when the dump has no default).</summary>
    private static (string Value, string More, bool Changed) Value(DumpOption d, Func<string, string> words)
    {
        var o = d.Option;
        double? number = Number(o["value"]);
        var state = o["disabled"]?.GetValueKind() == JsonValueKind.True ? "greyed out" : "";
        switch (d.Type)
        {
            case "toggle":
                return (o["value"]?.GetValueKind() switch { JsonValueKind.True => "On", JsonValueKind.False => "Off", _ => "?" }, state, false);
            case "slider" when o["slider"] is JsonObject s:
                var def = Number(s["default"]);
                return (Num(number), Join($"{Num(Number(s["min"]))} to {Num(Number(s["max"]))}, default {Num(def)}", state), Off(number, def));
            case "menu":
                var items = (o["menu"]?["items"] as JsonArray)?.Select(i => words(McmDumps.Text(i))).ToList() ?? [];
                var at = number is { } n && n >= 0 && n < items.Count ? items[(int)n] : null;
                var text = McmDumps.Text(o["value_text"]) is { Length: > 0 } v ? v : McmDumps.Text(o["shown"]);
                var first = Number(o["menu"]?["default"]);
                return (E(at ?? (text.Length > 0 ? words(text) : "?")),
                    Join(items.Count > 1 ? "of: " + string.Join(", ", items.Take(30)) + (items.Count > 30 ? $", {items.Count - 30} more" : "") : "",
                        first is { } f && f >= 0 && f < items.Count ? "default " + items[(int)f] : "", state), Off(number, first));
            case "keymap":
                return (E(LiveKeys.KeyName(number is > 0 ? (int)number : null)), state, false);
            case "color" when number is { } c:
                var hex = "#" + ((int)c & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
                return ($"<i style=\"background:{hex}\"></i>{hex}", state, Off(number, Number(o["color"]?["default"])));
            case "slider":
                return (Num(number), state, false);
            default:
                return (E(words(McmDumps.Text(o["value"]))), state, false);
        }
    }

    private static bool Off(double? value, double? def) => value is { } v && def is { } d && Math.Abs(v - d) > 1e-4 * Math.Max(1, Math.Abs(d));
    private static double? Number(JsonNode? n) => n?.GetValueKind() == JsonValueKind.Number ? n.GetValue<double>() : null;
    // a float from the game: 0.30000001 is 0.3
    private static string Num(double? n) => n is { } v ? v.ToString("0.####", CultureInfo.InvariantCulture) : "?";
    private static string Join(params string[] parts) => string.Join("; ", parts.Where(p => p.Length > 0));
    private static string E(string s) => WebUtility.HtmlEncode(s);

    private const string Head = """
        <!doctype html>
        <html lang=en><head><meta charset=utf-8><meta name=viewport content="width=device-width">
        <title>Mod settings</title>
        <style>
        :root{color-scheme:light dark;--line:light-dark(#d8d8d4,#3a3a38);--quiet:light-dark(#66645f,#a3a19b);--bg:light-dark(#fff,#1c1c1b)}
        body{font:15px/1.45 "Segoe UI",sans-serif;max-width:1000px;margin:0 auto;padding:20px;background:var(--bg)}
        h1{font-size:22px;margin:0 0 4px}h3{font-size:14px;margin:12px 0 4px}
        .q,.n{color:var(--quiet)}.q{font-size:13px}
        .bar{position:sticky;top:0;background:var(--bg);padding:10px 0;display:flex;gap:12px;flex-wrap:wrap;align-items:center;border-bottom:1px solid var(--line)}
        .bar input[type=search]{flex:1 1 260px;font:inherit;padding:7px 10px}select{font:inherit;padding:6px}
        details{border-bottom:1px solid var(--line)}summary{padding:8px 0;cursor:pointer}section{padding:0 0 10px 16px}
        table{border-collapse:collapse;width:100%;table-layout:fixed}td{padding:4px 10px 4px 0;border-top:1px solid var(--line);vertical-align:top;overflow-wrap:anywhere}
        td:nth-child(1){width:42%}td:nth-child(2){width:22%;font-weight:600}
        td i{display:inline-block;width:12px;height:12px;border:1px solid var(--line);margin-right:6px}
        [hidden]{display:none}
        </style></head><body>
        <h1>Mod settings</h1>

        """;

    private const string Search = """
        <div class=bar><input type=search id=s placeholder="Search mods, pages, settings, values" aria-label="Search" autofocus>
        <select id=t aria-label="Kind"><option value="">All kinds</option><option value=toggle>Switches</option><option value=slider>Sliders</option><option value=menu>Choices</option><option value=keymap>Keys</option><option value=color>Colors</option><option value=input>Text fields</option><option value=text>Text lines and buttons</option></select>
        <label title="Only sliders, choices and colors carry a default"><input type=checkbox id=c> Not at the default</label>
        <span id=n class=q role=status></span></div>

        """;

    private const string Script = """
        <script>
        const $=i=>document.getElementById(i),menus=[...document.querySelectorAll('details.menu')].map(m=>({m,name:m.querySelector('b').textContent.toLowerCase(),
        pages:[...m.querySelectorAll('section')].map(p=>({p,name:(p.querySelector('h3')?.textContent??'').toLowerCase(),
        rows:[...p.querySelectorAll('tr')].map(r=>({r,text:r.textContent.toLowerCase()}))}))}));
        function show(){
        const words=$('s').value.toLowerCase().split(/\s+/).filter(Boolean),t=$('t').value,c=$('c').checked,any=words.length||t||c;let n=0;
        for(const {m,name,pages} of menus){let inMenu=0;
        for(const {p,name:page,rows} of pages){let inPage=0;
        for(const {r,text} of rows){const all=name+' '+page+' '+text;
        const ok=(!t||r.dataset.t===t)&&(!c||'c' in r.dataset)&&words.every(w=>all.includes(w));r.hidden=!ok;if(ok)inPage++}
        p.hidden=!inPage;inMenu+=inPage}
        m.hidden=!inMenu;m.open=any?inMenu>0:false;m.querySelector('.n').textContent=inMenu;n+=inMenu}
        $('n').textContent=any?n+' found':''}
        let wait;$('s').addEventListener('input',()=>{clearTimeout(wait);wait=setTimeout(show,150)});$('t').addEventListener('change',show);$('c').addEventListener('change',show);
        if($('s').value||$('t').value||$('c').checked)show();
        </script></body></html>
        """;
}
