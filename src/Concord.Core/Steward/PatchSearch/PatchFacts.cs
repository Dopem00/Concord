// Part of Concord. Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Core.Steward.PatchSearch;

/// <summary>A Nexus page that may hold a patch. Needs: the mods its author lists as needed. Gone: hidden or removed.</summary>
public sealed class PatchPage
{
    public long ModId { get; set; }
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public bool Gone { get; set; }
    public List<long> Needs { get; set; } = [];
    public List<PageFile> Files { get; set; } = [];
}

/// <summary>A plugin inside an uploaded file, as Nexus lists its contents.</summary>
public sealed record PatchHit(long ModId, long FileId, string Path);

/// <summary>What Nexus' public lookup (no key, no account) said about one choice of mods, kept for a day. One search asks at
/// most <see cref="MaxRequests"/> questions, <see cref="Gap"/> apart, and stops at the first one without an answer.</summary>
public sealed class PatchFacts
{
    public const int MaxRequests = 24;
    /// <summary>The pause between two questions.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(3);
    private const string GameText = "1704";
    private const int RowsAPage = 80, PagesAQuestion = 10, MaxPages = 40;

    public string Asked { get; set; } = "";
    /// <summary>Nexus stopped answering: what is here is shown, and the next search asks again.</summary>
    public bool Partial { get; set; }
    public int Requests { get; set; }
    public Dictionary<long, PatchPage> Pages { get; set; } = [];
    public List<PatchHit> Hits { get; set; } = [];
    /// <summary>Other mods whose names start like a picked one.</summary>
    public List<string> Others { get; set; } = [];
    public List<string> Searched { get; set; } = [];
    public List<string> NotSearched { get; set; } = [];

    // ---------- saved answers ----------

    public static string CacheFor(Work.Workspace ws, IEnumerable<PickedMod> mods)
    {
        var key = string.Join("\n", mods.Select(m => $"{m.ModId}|{m.Name.ToLowerInvariant()}").Order(StringComparer.Ordinal));
        return Path.Combine(ws.CacheDir, "find-patches", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant() + ".json");
    }

    public static PatchFacts? Load(string file)
    {
        try { return File.Exists(file) ? Json.Read<PatchFacts>(file) : null; }
        catch (Exception e) when (e is InvalidDataException or JsonException or IOException) { return null; }
    }

    public bool Fresh(DateTime now) => !Partial && DateTime.TryParse(Asked, CultureInfo.InvariantCulture, out var at) && at <= now && now - at < TimeSpan.FromDays(1);

    // ---------- the questions ----------

    /// <summary>Null: Nexus answered nothing at all.</summary>
    /// <param name="graph">one question to Nexus (null = no answer); tests: made-up answers</param>
    /// <param name="wait">spends the pause between two questions; tests: none</param>
    public static PatchFacts? Ask(IReadOnlyList<PickedMod> mods, IEnumerable<string> list, Func<string, string?> graph, Action<TimeSpan> wait, DateTime now,
        Action<string>? say = null)
    {
        var f = new PatchFacts { Asked = now.ToString("s", CultureInfo.InvariantCulture) };
        var stopped = false;
        // refused: Nexus answered with an error, and these are the page numbers it does not know
        List<long>? refused = null;
        JsonObject? One(string what, IEnumerable<string> fields)
        {
            refused = null;
            if (stopped) return null;
            // the switch can be turned to Never while a search runs
            if (Offline.On || f.Requests >= MaxRequests) { Stop(what, Offline.On ? "the Internet setting was turned to Never" : "the limit of questions for one search was reached"); return null; }
            if (f.Requests > 0) wait(Gap);
            f.Requests++;
            say?.Invoke(what);
            var text = graph("query{ " + string.Join(" ", fields) + " }");
            try
            {
                if (text != null && JsonNode.Parse(text, null, new JsonDocumentOptions { AllowDuplicateProperties = false }) is JsonObject o)
                {
                    if (o["data"] is JsonObject data) return data;
                    if (o["errors"] is JsonArray { Count: > 0 } errors)
                    {
                        refused = errors.OfType<JsonObject>().Where(e => Text(e["message"]).Contains("not found", StringComparison.OrdinalIgnoreCase))
                            .Select(e => Text((e["path"] as JsonArray)?.FirstOrDefault())).Where(p => p.Length > 1).Select(p => long.TryParse(p[1..].Split('_')[0], out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();
                        return null;
                    }
                }
            }
            catch (JsonException) { }
            Stop(what, "Nexus did not answer");
            return null;
        }
        void Refused(string what)
        {
            f.Partial = true;
            f.NotSearched.Add($"{what}: Nexus answered with an error");
        }
        void Stop(string what, string why)
        {
            (stopped, f.Partial) = (true, true);
            f.NotSearched.Add($"{char.ToUpperInvariant(what[0])}{what[1..]} and what comes after it: {why}");
        }

        // one page Nexus does not know spoils the answer for the pages beside it: they are asked again without it
        JsonObject? Pages(string what, List<long> ids, Func<long, IEnumerable<string>> fields)
        {
            while (ids.Count > 0)
            {
                if (One(what, ids.SelectMany(fields)) is { } data) return data;
                if (refused == null) return null;
                if (ids.RemoveAll(refused.Contains) == 0) break;
            }
            if (ids.Count > 0) Refused($"{char.ToUpperInvariant(what[0])}{what[1..]}");
            return null;
        }

        // 1. the picked mods' own pages, and who needs them
        var known = mods.Where(m => m.ModId > 0).ToList();
        var needers = new Dictionary<long, (int Total, Dictionary<long, string> Rows)>();
        void Rows(JsonObject? data, long id)
        {
            foreach (var (key, v) in data ?? [])
            {
                if (!key.StartsWith($"d{id}_", StringComparison.Ordinal) || v?["modRequirements"]?["modsRequiringThisMod"] is not JsonObject page) continue;
                var rows = needers.TryGetValue(id, out var had) ? had.Rows : [];
                foreach (var n in (page["nodes"] as JsonArray ?? []).OfType<JsonObject>().Where(n => Text(n["gameId"]) == GameText)) rows[Number(n["modId"])] = Text(n["modName"]);
                needers[id] = ((int)Number(page["totalCount"]), rows);
            }
        }
        if (known.Count > 0)
        {
            var data = Pages("the pages of the mods you picked", known.Select(m => m.ModId).Distinct().ToList(), id => [PageField(id), NeedersField(id, 0)]);
            foreach (var m in known) { f.Read(data, m.ModId); Rows(data, m.ModId); }
            if (stopped) return null;
            foreach (var m in known.Where(m => !f.Pages.ContainsKey(m.ModId))) f.NotSearched.Add($"The page of {m.Name}: Nexus does not have it any more");
            if (f.Pages.Count > 0) f.Searched.Add("The files on the Nexus pages of the mods you picked");
        }
        foreach (var m in mods) m.Title = f.Pages.GetValueOrDefault(m.ModId)?.Name is { Length: > 0 } t ? t : null;
        var plain = mods.Select(m => new PatchNames(m.Title ?? m.Name)).ToList();

        // 2. other mods with a longer name of the same start, and pages named after two of the mods
        var pairs = (from a in Enumerable.Range(0, mods.Count) from b in Enumerable.Range(a + 1, mods.Count - a - 1) select (a, b)).ToList();
        var candidates = new Dictionary<long, int>();   // page -> how much speaks for it
        void Add(long id, int points) { if (id > 0) candidates[id] = candidates.GetValueOrDefault(id) + points; }
        // a name without a word would ask with an empty filter: Nexus then answers with any page
        var byName = plain.Select((n, i) => (n, i)).Where(x => x.n.HasWords).Select(x => $"o{x.i}:{ModsField(NameFilter(x.n, false), RowsAPage)}")
            .Concat(pairs.Where(p => plain[p.a].HasWords && plain[p.b].HasWords).Select(p => $"n{p.a}_{p.b}:{ModsField(NameFilter(plain[p.a], true) + "," + NameFilter(plain[p.b], true), 40)}")).ToList();
        var named = byName.Count == 0 ? new JsonObject() : One("the names of pages on Nexus", byName);
        if (named != null)
        {
            f.Others = plain.SelectMany((_, i) => Nodes(named[$"o{i}"])).Select(n => Text(n["name"])).Distinct().ToList();
            foreach (var n in pairs.SelectMany(p => Nodes(named[$"n{p.a}_{p.b}"]))) Add(Number(n["modId"]), 4);
            if (byName.Any(q => q[0] == 'n')) f.Searched.Add("Nexus pages with two of the mods in their name");
        }
        else if (stopped && f.Requests == 1) return null;
        else if (!stopped) Refused("Nexus pages with two of the mods in their name");
        var names = FindPatches.Names(mods, f, list);

        // 3. plugins inside uploaded files: named after two of the mods, or after one on the page of the other
        var inside = pairs.Where(p => names[p.a].HasWords && names[p.b].HasWords).Select(p => $"c{p.a}_{p.b}:{ContentsField(null, WordFilter(names[p.a]) + "," + WordFilter(names[p.b]))}").ToList();
        foreach (var a in known)
            for (var b = 0; b < mods.Count; b++)
                if (mods[b] != a && names[b].HasWords) inside.Add($"i{a.ModId}_{b}:{ContentsField(a.ModId, WordFilter(names[b]))}");
        var whole = true;
        var cut = false;
        foreach (var part in inside.Chunk(6))
        {
            var data = One("the plugins inside files on Nexus", part);
            whole &= data != null;
            foreach (var v in (data ?? []).Select(x => x.Value).OfType<JsonObject>())
            {
                cut |= Number(v["totalCount"]) > RowsAPage;
                foreach (var n in Nodes(v)) f.Hits.Add(new PatchHit(Number(n["modId"]), Number(n["fileId"]), Text(n["filePath"])));
            }
        }
        f.Hits = f.Hits.Distinct().Where(h => known.Any(m => m.ModId == h.ModId) || names.Count(n => n.In(Path.GetFileNameWithoutExtension(h.Path)) == Named.Full) >= 2).ToList();
        foreach (var id in f.Hits.Select(h => h.ModId).Distinct()) Add(id, 3);
        if (!whole && !stopped) Refused("Plugins inside files on Nexus");
        if (whole && inside.Count > 0) f.Searched.Add("Plugins inside files on Nexus" + (cut ? $" (the newest {RowsAPage} of each question)" : ""));

        // 4. the rest of the lists of who needs them: the newest pages when a list is too long to read
        foreach (var m in known)
        {
            if (!needers.TryGetValue(m.ModId, out var n)) { if (!stopped && f.Pages.ContainsKey(m.ModId)) f.NotSearched.Add($"The list of mods that need {m.Name}: Nexus gave none"); continue; }
            var last = Enumerable.Range(1, 200).Select(i => i * RowsAPage).TakeWhile(o => o < n.Total).TakeLast(known.Count > 2 ? 1 : 3).ToList();
            foreach (var at in last) Rows(One($"the mods that need {m.Name}", [NeedersField(m.ModId, at)]), m.ModId);
            n = needers[m.ModId];
            f.Searched.Add($"The mods that need {m.Name}" + (n.Rows.Count < n.Total ? $" ({n.Rows.Count} of {n.Total}, the newest and the oldest)" : $" ({n.Total})"));
        }
        foreach (var (id, n) in needers)
            foreach (var (page, name) in n.Rows)
            {
                if (needers.Any(o => o.Key != id && o.Value.Rows.ContainsKey(page))) Add(page, 2);
                else if (names.Where((_, i) => mods[i].ModId != id).Any(x => x.In(name) != Named.No)) Add(page, 3);
            }

        // 5. the pages that are left, with all their files
        foreach (var m in known) candidates.Remove(m.ModId);
        var take = candidates.OrderByDescending(c => c.Value).ThenByDescending(c => c.Key).Select(c => c.Key).ToList();
        foreach (var chunk in take.Take(MaxPages).Chunk(PagesAQuestion))
        {
            var data = Pages("the files of the pages that fit", [.. chunk], id => [PageField(id)]);
            foreach (var id in chunk) f.Read(data, id);
        }
        if (take.Count > MaxPages) f.NotSearched.Add($"{take.Count - MaxPages} more pages that fit less");
        return f;
    }

    private void Read(JsonObject? data, long id)
    {
        if (data?[$"m{id}"] is not JsonObject mod) return;
        var p = new PatchPage { ModId = id, Name = Line(mod["name"]), Author = Line(mod["author"]) is { Length: > 0 } a ? a : Line(mod["uploader"]?["name"]) };
        p.Gone = Text(mod["status"]) is { Length: > 0 } s && s != "published";
        p.Needs = (mod["modRequirements"]?["nexusRequirements"]?["nodes"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(n => Text(n["gameId"]) is "" or GameText).Select(n => Number(n["modId"])).Where(n => n > 0).Distinct().ToList();
        p.Files = (data[$"f{id}"] as JsonArray ?? []).OfType<JsonObject>().Select(x => new PageFile(Number(x["fileId"]), Line(x["name"]), Line(x["version"]), Text(x["category"]),
            Number(x["date"]), Number(x["size"]), Text(x["description"]))).ToList();
        Pages[id] = p;
    }

    // ---------- how the questions are written ----------
    // Nexus refuses a question of more than 10,000 points (24 Dec 2026): a page about 200, a list of 80 about 400, names 4 a row

    private static string PageField(long id) =>
        $"m{id}:mod(modId:\"{id}\",gameId:\"{GameText}\"){{name author status uploader{{name}} modRequirements{{nexusRequirements(offset:0,count:80){{nodes{{modId gameId}}}}}}}} " +
        $"f{id}:modFiles(modId:{id},gameId:{GameText}){{fileId name version category date size description}}";

    private static string NeedersField(long id, int offset) =>
        $"d{id}_{offset}:mod(modId:\"{id}\",gameId:\"{GameText}\"){{modRequirements{{modsRequiringThisMod(offset:{offset},count:{RowsAPage}){{totalCount nodes{{modId modName gameId}}}}}}}}";

    private static string ModsField(string filters, int count) =>
        $"mods(filter:{{op:AND,gameId:[{{value:\"{GameText}\",op:EQUALS}}],filter:[{filters}]}},count:{count},sort:{{downloads:{{direction:DESC}}}}){{totalCount nodes{{modId name}}}}";

    private static string ContentsField(long? modId, string filters) =>
        $"modFileContents(filter:{{op:AND,gameId:[{{value:{GameText},op:EQUALS}}]{(modId is { } id ? $",modId:[{{value:{id},op:EQUALS}}]" : "")},filter:[" +
        "{op:OR,fileExtensionExact:[{value:\".esp\",op:EQUALS},{value:\".esl\",op:EQUALS},{value:\".esm\",op:EQUALS}]}," +
        $"{filters}]}},count:{RowsAPage},sort:{{fileId:{{direction:DESC}}}}){{totalCount nodes{{modId fileId filePath}}}}";

    // Nexus looks for whole words: every spelling of the name is asked for
    private static string NameFilter(PatchNames n, bool initials) => AnyOf(Spellings(n).Select(w => string.Join(" ", w))
        .Concat(initials ? n.Initials : []).Distinct(StringComparer.OrdinalIgnoreCase).Select(w => $"{{nameStemmed:[{{value:{Quote(w)},op:MATCHES}}]}}"));

    private static string WordFilter(PatchNames n) => AnyOf(Spellings(n).Select(w => w.Select(x => x.ToLowerInvariant()).ToList())
        .Concat(n.Words.Count > 1 ? [[string.Concat(n.Words.SelectMany(PatchNames.Tokens))]] : []).DistinctBy(w => string.Join(" ", w))
        .Select(w => $"{{op:AND,filter:[{string.Join(",", w.Select(x => $"{{fileNameWildcard:[{{value:{Quote(x)},op:WILDCARD}}]}}"))}]}}"));

    private static string AnyOf(IEnumerable<string> filters) => $"{{op:OR,filter:[{string.Join(",", filters)}]}}";

    // "JK's" is written JK's, JKs and JK
    private static IEnumerable<List<string>> Spellings(PatchNames n)
    {
        static string Bare(string w) => new(w.Where(c => char.IsLetterOrDigit(c) || c is '\'' or '’' or '-').ToArray());
        var words = n.Words.Select(w => Bare(w).Trim('-', '\'', '’')).Where(w => w.Length > 0).ToList();
        var forms = new List<List<string>> { words };
        if (words.Any(w => w.Contains('\'') || w.Contains('’')))
        {
            forms.Add(words.Select(w => w.Replace("'", "").Replace("’", "")).ToList());
            forms.Add(words.Select(w => w.Split('\'', '’')[0]).ToList());
        }
        return forms.Where(w => w.Count > 0).DistinctBy(w => string.Join(" ", w).ToLowerInvariant());
    }

    // a GraphQL string is written like a JSON one
    private static string Quote(string s) => JsonSerializer.Serialize(s);

    private static IEnumerable<JsonObject> Nodes(JsonNode? page) => ((page as JsonObject)?["nodes"] as JsonArray ?? []).OfType<JsonObject>();

    private static string Text(JsonNode? n) => n is JsonValue v ? v.ToString() : "";

    /// <summary>A text that is shown: a control sign in a name would move the cursor of the console or clear it.</summary>
    private static string Line(JsonNode? n) => string.Concat(Text(n).Select(c => char.IsControl(c) ? ' ' : c)).Trim();

    private static long Number(JsonNode? n) => long.TryParse(Text(n), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : 0;
}
