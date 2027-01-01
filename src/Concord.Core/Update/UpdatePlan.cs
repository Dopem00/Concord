using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Core.Update;

/// <summary>One file on a Nexus page as the keyless v2 GraphQL API lists it. Date: unix seconds. Description: the author's
/// text under the file (null: not asked for, or an answer kept by an older Concord).</summary>
public sealed record LiveFile(long FileId, string Name, string Version, string Category, long Date, long Size = 0, List<string>? Changelog = null, string? Description = null);

/// <summary>A Nexus page: its facts and every file. Page null = Nexus does not know the id (hidden, removed, not SSE).</summary>
public sealed class LivePage
{
    public string ModId { get; set; } = "";
    public string? Name { get; set; }
    public string? Version { get; set; }
    public string? UpdatedAt { get; set; }
    public string? Status { get; set; }
    public string? Author { get; set; }
    public bool Missing { get; set; }
    public List<LiveFile> Files { get; set; } = [];
    public List<string> Errors { get; set; } = [];
}

/// <summary>The keyless Nexus v2 GraphQL endpoint (api.nexusmods.com/v2/graphql, no API key): page facts and file lists in
/// batches of aliased fields; one unknown id nulls a whole batch, so a failed batch is asked again id by id. The
/// transport is a function (query -> JSON text or null) so tests run without the network.</summary>
public static class NexusLive
{
    public const string Endpoint = "https://api.nexusmods.com/v2/graphql";
    public const int Batch = 15;

    internal static HttpClient Client() => NexusClient.New("updates", TimeSpan.FromSeconds(90));

    /// <summary>POST one query; null after four failed tries. Offline (CONCORD_OFFLINE=1 / --offline, M17): null at once,
    /// no request.</summary>
    public static string? Http(string query) => Http(query, Client, Thread.Sleep);

    internal static string? Http(string query, Func<HttpClient> make, Action<TimeSpan> wait)
    {
        using var client = make();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            // before every try: Internet can be set to Never while this one waits
            if (Offline.On) return null;
            try
            {
                var body = new StringContent(new JsonObject { ["query"] = query }.ToJsonString(), Encoding.UTF8, "application/json");
                var r = client.PostAsync(Endpoint, body).GetAwaiter().GetResult();
                var text = r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                if (text.TrimStart().StartsWith('{')) return text;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
            if (attempt < 3) wait(TimeSpan.FromSeconds(5 * (attempt + 1)));
        }
        return null;
    }

    private static string ModField(string id) =>
        $"m{id}:mod(modId:\"{id}\", gameId:\"1704\"){{name version updatedAt status author}}";

    private static string FilesField(string id, bool changelog) =>
        $"f{id}:modFiles(modId:{id}, gameId:1704){{fileId name version category date size{(changelog ? " changelogText description" : "")}}}";

    /// <summary>Pages for the ids (each id once). changelog: the files' changelogText too (asked for candidates only - it is
    /// the long part of an answer). A page Nexus gives no answer for (no network, an error page) is left out, never marked
    /// missing, and once Nexus is silent the rest is not asked (review S5: with the network down every mod read "Page gone"
    /// for a day, after hours of tries). counted: the pages answered so far, after each batch and each page asked on its own (a
    /// RunLog.Meter's Set).</summary>
    public static Dictionary<string, LivePage> Fetch(IEnumerable<string> ids, Func<string, string?> graph, bool changelog, Action<string>? progress = null,
        int pauseMs = 700, Action<long>? counted = null)
    {
        var all = ids.Distinct().ToList();
        var pages = new Dictionary<string, LivePage>();
        // offline: nothing asked, and no page marked missing for want of an answer
        if (Offline.On && graph.Method == ((Func<string, string?>)Http).Method)
        {
            if (all.Count > 0) progress?.Invoke($"Nexus not asked (offline): {all.Count} page(s) left out");
            return pages;
        }
        var silent = 0;   // pages in a row with no answer
        for (var i = 0; i < all.Count; i += Batch)
        {
            var chunk = all.Skip(i).Take(Batch).ToList();
            var root = Parse(graph("query{ " + string.Join(" ", chunk.Select(id => ModField(id) + " " + FilesField(id, changelog))) + " }"));
            // no answer after Http's four tries: the next batch would wait as long for nothing
            if (root == null) return pages;
            var data = root["data"] as JsonObject;
            if (data == null || root["errors"] is JsonArray { Count: > 0 })
            {
                // one missing page nulls the whole reply: each page (and its files) on its own
                foreach (var id in chunk)
                {
                    var page = new LivePage { ModId = id };
                    var m = Parse(graph("query{ " + ModField(id) + " }"));
                    var f = m == null ? null : Parse(graph("query{ " + FilesField(id, changelog) + " }"));
                    // an answer with another error than "Mod not found" (Nexus is down or busy) says nothing about the page
                    if (m == null || f == null || !Told(m, $"m{id}") || m["data"]?[$"m{id}"] != null && !Told(f, $"f{id}"))
                    {
                        if (++silent >= 2) return pages;
                        continue;
                    }
                    silent = 0;
                    foreach (var r in new[] { m, f })
                        foreach (var e in r?["errors"] as JsonArray ?? [])
                            if (e?["message"]?.GetValue<string>() is { } msg) page.Errors.Add(msg);
                    Fill(page, m?["data"]?[$"m{id}"] as JsonObject, f?["data"]?[$"f{id}"] as JsonArray);
                    pages[id] = page;
                    counted?.Invoke(i + chunk.IndexOf(id) + 1);
                }
            }
            else
                foreach (var id in chunk)
                {
                    var page = new LivePage { ModId = id };
                    Fill(page, data[$"m{id}"] as JsonObject, data[$"f{id}"] as JsonArray);
                    pages[id] = page;
                }
            progress?.Invoke($"Nexus: {Math.Min(i + Batch, all.Count)} / {all.Count} pages");
            counted?.Invoke(Math.Min(i + Batch, all.Count));
            if (pauseMs > 0 && i + Batch < all.Count) Thread.Sleep(pauseMs);
        }
        return pages;
    }

    private static bool Told(JsonObject answer, string part) => answer["data"]?[part] != null || answer["errors"] is not JsonArray { Count: > 0 } errors ||
        errors.Any(e => e?["message"]?.ToString().Contains("not found", StringComparison.OrdinalIgnoreCase) == true);

    private static JsonObject? Parse(string? text)
    {
        if (text == null) return null;
        // a reply with neither data nor errors is no GraphQL answer (a proxy's or an outage's own JSON)
        try { return JsonNode.Parse(text) is JsonObject o && (o.ContainsKey("data") || o.ContainsKey("errors")) ? o : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static void Fill(LivePage page, JsonObject? mod, JsonArray? files)
    {
        if (mod == null) { page.Missing = true; return; }
        page.Name = Str(mod["name"]);
        page.Version = Str(mod["version"]);
        page.UpdatedAt = Str(mod["updatedAt"]);
        page.Status = Str(mod["status"]);
        page.Author = Str(mod["author"]);
        foreach (var f in files ?? [])
        {
            if (f is not JsonObject o) continue;
            List<string>? cl = null;
            if (o["changelogText"] is JsonArray a) cl = a.Select(Str).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList();
            else if (Str(o["changelogText"]) is { Length: > 0 } one) cl = [one];
            page.Files.Add(new LiveFile(Long(o["fileId"]), Str(o["name"]) ?? "", Str(o["version"]) ?? "", Str(o["category"]) ?? "", Long(o["date"]),
                Long(o["size"]), cl, Str(o["description"])));
        }
    }

    private static string? Str(JsonNode? n) => n is JsonValue v ? v.ToString() : null;

    private static long Long(JsonNode? n) =>
        n is JsonValue v && long.TryParse(v.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : 0;
}

/// <summary>One installed mod as MO2 recorded it.</summary>
public sealed record InstalledMod(string Folder, string ModId, string? Version, List<string> FileIds, string? InstallationFile, long MetaTime);

/// <summary>A REDO_AFTER_UPDATE.md section or a patch-registry row that names a mod: the step an update of it wipes.</summary>
public sealed record RedoHit(string Source, string Title, string Text, string Kind);

/// <summary>A held update: why, and since when. ByName: the key is a mod's name as a plan's heading writes it ("USSEP"),
/// no id and no folder. Verdict (from a held plan): GO | GO-BUILD | END SWEEP | WAIT | DONE | HOLD.</summary>
public sealed record HeldItem(string Key, string Reason, string Verdict = "HOLD", string? Since = null, bool ByName = false);

/// <summary>One row of the plan: a mod, its verdict against the live page, the successor file, the tier and why.</summary>
public sealed class PlanRow
{
    public string Folder { get; set; } = "";
    public string ModId { get; set; } = "";
    public string? Page { get; set; }
    /// <summary>MO2 has no usable file id: the installed file was found by its version.</summary>
    public bool ByVersion { get; set; }
    /// <summary>Active plugins of other mods that have a plugin of this folder as a master.</summary>
    public int Dependents { get; set; }
    public string? Installed { get; set; }
    /// <summary>The installed version as Nexus spells it: the installed file's own version when meta.ini holds that
    /// version in MO2's spelling (MO2 writes 5.0.0-beta as 5.0.0.0b-, 1.03 as f1.03), else meta.ini's.</summary>
    public string? Have { get; set; }
    /// <summary>The page's version on Nexus (the newest the author lists; M10); null when the page was not fetched.</summary>
    public string? Latest { get; set; }
    public List<string> InstalledFiles { get; set; } = [];
    /// <summary>CURRENT | OUTDATED (an installed file was retired) | FILE-REMOVED | FILE-GONE (the page no longer lists it) |
    /// NEWER-SAME-NAME | NEWER-OTHER-FILE (only other newer files) | NO-FILEID | PAGE-GONE | PAGE-&lt;status&gt;.</summary>
    public string Verdict { get; set; } = "";
    /// <summary>Why a same-name newer file is no update (the verdict is then CURRENT): META-SAYS-UPDATED (meta.ini's version
    /// already is the successor's: the file id is stale) or SAME-VERSION (a re-upload of the installed version); why it
    /// needs a look by hand: REPLACED (the author took the installed file away and put a newer one with the same name and number in
    /// its place), OLDER-VERSION, NOT-COMPARABLE.</summary>
    public string? Verdict2 { get; set; }
    public LiveFile? Successor { get; set; }
    public string? SuccessorDate { get; set; }
    /// <summary>1 safe | 2 safe + config redo | 3 update + redo step (patch, port, rebuild, generator) | H held | Q by hand | ! page gone | - nothing to do.</summary>
    public string Tier { get; set; } = "-";
    public List<string> Why { get; set; } = [];
    public string Changelog { get; set; } = "";
    public List<string> ChangelogFlags { get; set; } = [];
    /// <summary>The author's sentence behind each flag that the short Changelog line does not show.</summary>
    public Dictionary<string, string> AuthorSays { get; set; } = [];
    /// <summary>The game versions the author names for the new file, when the player's is none of them.</summary>
    public string? OtherGame { get; set; }
    internal Version? Game { get; set; }
    public bool HasDll { get; set; }
    public List<RedoHit> Redo { get; set; } = [];
    public string? HeldReason { get; set; }
    public List<LiveFile> NewerSideFiles { get; set; } = [];
    /// <summary>NEWER-OTHER-FILE: the other files that made it ("name version [category]"): a newer UPDATE file, or a main
    /// file above the installed version on a page whose version is above it too.</summary>
    public List<string> OtherFiles { get; set; } = [];
}

public sealed class UpdatePlanReport
{
    public string Taken { get; set; } = "";
    public int Enabled { get; set; }
    public int Linked { get; set; }
    public int Pages { get; set; }
    public Dictionary<string, int> Verdicts { get; set; } = [];
    public List<PlanRow> Rows { get; set; } = [];
    public List<string> Sources { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    /// <summary>When the Nexus answers the plan used were taken (the cache's date; empty when none were cached).</summary>
    public string? NexusTaken { get; set; }
    /// <summary>Nexus was not asked (--offline or CONCORD_OFFLINE=1): the cached pages however old (NexusTaken is their date).</summary>
    public bool Offline { get; set; }
    /// <summary>Pages not in the cache that were not looked up, because of Offline or NoAnswer (their rows say NOT-FETCHED).</summary>
    public int NotAsked { get; set; }
    /// <summary>Nexus was asked and did not answer (no network, an outage): NotAsked pages have no answer.</summary>
    public bool NoAnswer { get; set; }
    /// <summary>The mods asked for with --mod: the plan is only for these. Null: the whole list.</summary>
    public List<string>? Only { get; set; }
}

/// <summary>`concord updates plan`: the update sweep as code (method of the 18 Dec updsweep / updheld lanes). Every enabled
/// mod's meta.ini (Nexus id, version, installed file ids) against its live page; the installed file retired, gone or
/// followed by a newer file of the same name; that file's changelog between the installed date and now; the redo steps
/// an update wipes (REDO_AFTER_UPDATE.md sections by MO2 folder name, patch-registry CSV rows by Nexus id or folder
/// name); a safety tier with its reasons; held items with their reasons (a held list and/or a held plan); the download
/// list safest first (the nxm list format: [modid, fileid, label]). Reads only; writes state files.</summary>
public static class UpdatePlan
{
    public static readonly HashSet<string> Live = new(StringComparer.OrdinalIgnoreCase) { "MAIN", "UPDATE", "OPTIONAL", "MISCELLANEOUS" };
    public static readonly HashSet<string> Dead = new(StringComparer.OrdinalIgnoreCase) { "OLD_VERSION", "ARCHIVED", "REMOVED", "DELETED" };

    // ---- installed ----

    public static List<InstalledMod> Installed(IEnumerable<string> enabledMods, string modsDir)
    {
        var list = new List<InstalledMod>();
        foreach (var folder in enabledMods)
        {
            var dir = Path.Combine(modsDir, folder);
            var meta = ModMeta.Read(dir);
            if (meta.ModId == null || !long.TryParse(meta.ModId, out var id) || id <= 0) continue;
            if (meta.GameName != null && !meta.GameName.Equals("SkyrimSE", StringComparison.OrdinalIgnoreCase) &&
                !meta.GameName.Equals("SkyrimVR", StringComparison.OrdinalIgnoreCase) &&
                !meta.GameName.Equals("skyrimspecialedition", StringComparison.OrdinalIgnoreCase)) continue;
            var metaFile = Path.Combine(dir, "meta.ini");
            var t = File.Exists(metaFile) ? new DateTimeOffset(File.GetLastWriteTimeUtc(metaFile)).ToUnixTimeSeconds() : 0;
            list.Add(new InstalledMod(folder, meta.ModId, meta.Version, meta.FileIds ?? [], meta.InstallationFile, t));
        }
        return list;
    }

    // ---- redo sources ----

    /// <summary>REDO_AFTER_UPDATE.md: "## &lt;MO2 folder&gt;" or "## &lt;folder&gt; (&lt;date&gt;)" sections -> their text, by folder name
    /// (lowercase). The standing-rule and topic sections are kept too (they just never match a folder).</summary>
    public static Dictionary<string, List<(string Title, string Text)>> RedoSections(string? path)
    {
        var d = new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);
        if (path == null || !File.Exists(path)) return d;
        string? title = null;
        var body = new StringBuilder();
        void Flush()
        {
            if (title == null) return;
            var key = Regex.Replace(title, @"\s*\((?:\d{1,2} \w+|\w+ \d{1,2}|\d{4}-\d\d-\d\d)[^)]*\)\s*$", "").Trim();
            if (!d.TryGetValue(key, out var l)) d[key] = l = [];
            l.Add((title, body.ToString().Trim()));
        }
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith("## "))
            {
                Flush();
                title = line[3..].Trim();
                body.Clear();
            }
            else if (title != null) body.AppendLine(line);
        }
        Flush();
        return d;
    }

    /// <summary>What a redo list names outside its section titles: "Nexus 201745" on a line or in a title (key "#201745"),
    /// and the first cell of a table row or the label of a bullet ("- AJO - Real Work: ...", key "row:AJO - Real Work").</summary>
    public static Dictionary<string, List<(string Title, string Text)>> RedoNames(string? path)
    {
        var d = new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);
        if (path == null || !File.Exists(path)) return d;
        var title = "";
        foreach (var line in File.ReadLines(path))
        {
            void Add(string key)
            {
                if (!d.TryGetValue(key, out var l)) d[key] = l = [];
                l.Add((title, line.Trim()));
            }
            if (line.StartsWith("## ")) title = line[3..].Trim();
            foreach (var id in Regex.Matches(line, @"(?i)\bnexus\s*(?:id\s*)?#?(\d{2,7})\b").Select(m => m.Groups[1].Value).Distinct()) Add("#" + id);
            var label = Regex.Match(line, @"^\s*(?:\|\s*(?<n>[^|]+?)\s*\||[-*]\s+(?<n>[^:]{3,90}?)\s*:)");
            if (!label.Success) continue;
            var name = Regex.Replace(label.Groups["n"].Value.Replace("*", "").Replace("`", ""), @"\s*\([^)]*\)?\s*$", "").Trim();
            if (name.Length >= 3 && !name.StartsWith("--")) Add("row:" + name);
        }
        return d;
    }

    /// <summary>The short name a mod goes by: the first letters of its folder's or its page's name (3 or more), as "AJO" for
    /// "Andrealphus Job Overhaul", or the part before " - ". Letters in brackets do not count: a patch "(USSEP)" is not
    /// USSEP.</summary>
    private static bool ShortNameOf(string name, params string?[] of) =>
        Regex.IsMatch(name, "^[A-Z]{3,8}$") && of.OfType<string>().Any(o =>
        {
            var main = Regex.Replace(o, @"\([^)]*\)| - .*$", "").Trim();
            return main == name || string.Concat(Regex.Matches(main, @"\b[A-Za-z]").Select(m => m.Value)).Equals(name, StringComparison.OrdinalIgnoreCase);
        });

    /// <summary>A patch registry CSV (columns patch, for_mods, patch_type, nexus_id, ..., status, notes): its rows.</summary>
    public static List<Dictionary<string, string>> Registry(string? path)
    {
        var rows = new List<Dictionary<string, string>>();
        if (path == null || !File.Exists(path)) return rows;
        var text = File.ReadAllText(path).TrimStart('\uFEFF');
        var records = Csv.Parse(text);
        if (records.Count == 0) return rows;
        var head = records[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        foreach (var r in records.Skip(1))
        {
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < head.Count && i < r.Count; i++) row[head[i]] = r[i];
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>Redo hits for one mod: REDO sections titled with its folder name, rows and lines naming it (RedoNames), registry rows with its Nexus id or naming
    /// the folder in for_mods / patch. Kind: config | rebuild | note (from the text: what an update wipes).</summary>
    public static List<RedoHit> RedoFor(string folder, string modId, Dictionary<string, List<(string Title, string Text)>> sections,
        List<Dictionary<string, string>> registry, string? page = null)
    {
        var hits = new List<RedoHit>();
        if (sections.TryGetValue(folder, out var secs))
            foreach (var (t, text) in secs) hits.Add(new RedoHit("REDO", t, Flat(text, 400), KindOf(text)));
        foreach (var key in new[] { "#" + modId, "row:" + folder, "row:" + page }.Distinct(StringComparer.OrdinalIgnoreCase))
            if (sections.TryGetValue(key, out var named))
                foreach (var (_, text) in named.Where(n => hits.All(h => h.Title != n.Title)).Take(4).ToList())
                    hits.Add(new RedoHit("REDO", Flat(text.TrimStart('-', '*', '|', '#', ' '), 90), Flat(text, 400), KindOf(text)));
        // "Nature of the Wild Lands - PBR": the section of the mod it is made for is a note for it too
        for (var cut = folder.LastIndexOf(" - ", StringComparison.Ordinal); cut > 0 && hits.Count == 0; cut = folder.LastIndexOf(" - ", cut - 1, StringComparison.Ordinal))
            if (folder[..cut].Contains(' ') && sections.TryGetValue(folder[..cut], out var of))
                hits.AddRange(of.Take(2).Select(x => new RedoHit("REDO", x.Title, Flat(x.Text, 400), "note")));
        foreach (var row in registry)
        {
            var id = row.GetValueOrDefault("nexus_id")?.Trim();
            var forMods = row.GetValueOrDefault("for_mods") ?? "";
            var name = row.GetValueOrDefault("patch") ?? "";
            var byId = id == modId && !string.IsNullOrEmpty(id);
            var byName = folder.Length >= 6 && (forMods.Contains(folder, StringComparison.OrdinalIgnoreCase) || name.Contains(folder, StringComparison.OrdinalIgnoreCase))
                || Regex.Split(forMods, "[;,+]").Select(f => f.Trim()).Any(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase) || ShortNameOf(f, folder, page));
            if (!byId && !byName) continue;
            var status = row.GetValueOrDefault("status") ?? "";
            // a dropped / not installed row is no step to redo
            if (Regex.IsMatch(status, @"(?i)\b(dropped|not installed|retired|superseded|removed)\b")) continue;
            var kind = (row.GetValueOrDefault("patch_type") ?? "") + " " + (row.GetValueOrDefault("notes") ?? "");
            hits.Add(new RedoHit("registry", name, Flat($"{row.GetValueOrDefault("patch_type")} | {status} | {row.GetValueOrDefault("notes")}", 300), KindOf(kind)));
        }
        return hits;
    }

    // every form of the word: "rebuilt", "recompiled", "regenerated", "re-running" (a trailing \b alone missed them)
    private static readonly Regex Rebuild = new(@"(?i)\b(re-?compil(?:e|ed|es|ing)|re-?buil(?:d|ds|ding|t)|re-?merg(?:e|ed|es|ing)|repoint(?:s|ed|ing)?|compact(?:s|ed|ing)?|esl|re-?flag(?:s|ged|ging)?|pandora|nemesis|facegen|re-?bak(?:e|ed|es|ing)|bodyslide|dyndolod|xlodgen|synthesis|patcher|pgpatcher|regenerat(?:e|ed|es|ing|ion)|re-?run(?:s|ning)?|psc|pex|esp patch|plugin patch|houseCARL)\b");
    // words that are a rebuild only when the note is not about settings: "merge the new .ini settings", "port your MCM preset"
    private static readonly Regex RebuildWeak = new(@"(?i)\b(merg(?:e|ed|es|ing)|port(?:s|ed|ing)?|forward(?:s|ed|ing)?|lod|trim(?:s|med|ming)?|cut(?:s|ting)?|seq)\b");
    // an INI-style key (bFoo=, fBar =, iX=) or key=, not any "x = 5" (versions and counts)
    private static readonly Regex Config = new(@"(?i)(\.ini\b|\.toml\b|\.json\b|\bmcm\b|config|settings|fomod|preset|hotkey|key\s*=)|(?-i:\b[bfisu][A-Z]\w*\s*=)");

    public static string KindOf(string text) =>
        Rebuild.IsMatch(text) ? "rebuild"
        : Config.IsMatch(text) ? "config"
        : RebuildWeak.IsMatch(text) ? "rebuild" : "note";

    private static string Flat(string s, int max)
    {
        var f = Regex.Replace(s, @"\s+", " ").Trim();
        return f.Length > max ? f[..max] + "..." : f;
    }

    // ---- held ----

    /// <summary>A held list: JSON [{"key": modid or folder, "reason": "...", "since": "..."}] or lines "key&lt;TAB&gt;reason".</summary>
    public static List<HeldItem> HeldList(string? path)
    {
        if (path == null || !File.Exists(path)) return [];
        var text = File.ReadAllText(path).Trim();
        if (text.StartsWith('['))
            return (JsonNode.Parse(text) as JsonArray ?? []).OfType<JsonObject>()
                .Select(o => new HeldItem(o["key"]?.ToString() ?? o["modid"]?.ToString() ?? o["folder"]?.ToString() ?? "",
                    o["reason"]?.ToString() ?? "held", o["verdict"]?.ToString() ?? "HOLD", o["since"]?.ToString()))
                .Where(h => h.Key.Length > 0).ToList();
        return text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split('\t', 2)).Select(p => new HeldItem(p[0].Trim(), p.Length > 1 ? p[1].Trim() : "held")).ToList();
    }

    private static readonly Regex PlanNames = new(@"^##\s+(?:\d+\.\s*)?(?<name>[^(*]*?\d[^(*]*?)\s*:\s*\*\*(?<v>[A-Z][A-Z -]*[A-Z])\b");
    private static readonly Regex PlanHead = new(@"^##\s+(?:\d+\.\s*)?(?<name>.+?)\s*\((?:Nexus\s+)?(?<ids>\d[\d ,/+]*)\)\s*:\s*\*\*(?<v>[A-Z][A-Z -]*[A-Z])\b");

    /// <summary>A held plan (HELD_PLAN.md of the updheld lane): "## N. Name (Nexus 151138): **GO**" sections; the verdict
    /// and the section's first bullet as the reason. Several ids in the parentheses share the verdict.</summary>
    public static List<HeldItem> HeldPlan(string? path)
    {
        var list = new List<HeldItem>();
        if (path == null || !File.Exists(path)) return list;
        var lines = File.ReadAllLines(path);
        for (var i = 0; i < lines.Length; i++)
        {
            var m = PlanHead.Match(lines[i]);
            // "## 7. Adamant 6.0.9, USSEP 4.4.0: **WAIT (...": names and versions, no ids
            var byName = !m.Success;
            if (byName) m = PlanNames.Match(lines[i]);
            if (!m.Success) continue;
            var reason = lines.Skip(i + 1).TakeWhile(l => !l.StartsWith("## ")).FirstOrDefault(l => l.TrimStart().StartsWith("- "))?.Trim()[2..] ?? m.Groups["name"].Value;
            if (byName)
            {
                foreach (var n in Regex.Split(m.Groups["name"].Value, @",\s*|\s+\+\s+").Select(n => Regex.Replace(n, @"\s+v?\d[\w.]*$", "").Trim()).Where(n => n.Length >= 3))
                    list.Add(new HeldItem(n, Flat(reason, 300), m.Groups["v"].Value.Trim(), ByName: true));
                continue;
            }
            foreach (var id in Regex.Matches(m.Groups["ids"].Value, @"\d{2,}").Select(x => x.Value))
                list.Add(new HeldItem(id, Flat(reason, 300), m.Groups["v"].Value.Trim()));
        }
        return list;
    }

    // ---- analysis ----

    /// <summary>A file name's stem without versions and edition words, for matching a successor to an installed file.</summary>
    public static string Stem(string? n)
    {
        var s = (n ?? "").ToLowerInvariant();
        s = Regex.Replace(s, @"[\s_\-\.]*v?\d+(\.\d+)*[a-z]?\b", " ");
        s = Regex.Replace(s, @"\b(se|ae|sse|1\.7|ng)\b", " ");
        return Regex.Replace(s, @"[^\p{L}\p{M}]+", " ").Trim();   // any script: a Russian or Japanese name has words too
    }

    private static readonly HashSet<string> NameNoise = new(StringComparer.Ordinal)
    {
        "beta", "alpha", "preview", "test", "testing", "version", "ver", "update", "updated", "hotfix", "fix", "fixed", "fixes",
        "main", "file", "files", "full", "new", "the", "a", "of", "for", "and", "by", "edition", "release", "final", "latest", "v",
    };

    /// <summary>Two file names name the same file once versions, edition words (SE, AE) and words like "beta", "update",
    /// "hotfix" are left out: the same words in any order. "Sherwood Huntress 3BA" and "Sherwood Huntress BHUNP V4", or
    /// "THTE - USSEP Patch" and "THTE - CRF Patch", are other files of one page, however alike they look.</summary>
    public static bool SameName(string? a, string? b) =>
        NameWords(a).SetEquals(NameWords(b)) || Stem(a).Replace(" ", "") is { Length: > 0 } x && x == Stem(b).Replace(" ", "");

    /// <summary>The words that name a file; "FollowerTents" and "Follower Tents" have the same ones.</summary>
    internal static HashSet<string> NameWords(string? n) =>
        Stem(Regex.Replace(n ?? "", @"(?<=[a-z])(?=[A-Z][a-z])", " ")).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !NameNoise.Contains(w)).ToHashSet(StringComparer.Ordinal);

    /// <summary>Similarity 0..1 of two stems (Ratcliff/Obershelp, the measure of Python's difflib the method used).</summary>
    public static double Similar(string a, string b)
    {
        if (a.Length + b.Length == 0) return 1;
        return 2.0 * Matches(a, b) / (a.Length + b.Length);
    }

    private static int Matches(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        int bi = 0, bj = 0, best = 0;
        var prev = new int[b.Length + 1];
        for (var i = 1; i <= a.Length; i++)
        {
            var cur = new int[b.Length + 1];
            for (var j = 1; j <= b.Length; j++)
                if (a[i - 1] == b[j - 1] && (cur[j] = prev[j - 1] + 1) > best) { best = cur[j]; bi = i - best; bj = j - best; }
            prev = cur;
        }
        if (best == 0) return 0;
        return best + Matches(a[..bi], b[..bj]) + Matches(a[(bi + best)..], b[(bj + best)..]);
    }

    /// <summary>The same version once MO2's padding is undone ("1.0.0.0" = "1.0.0", "f1.00" = "1.0") or once both are
    /// spelled as MO2 spells them ("5.0.0.0b-" = "5.0.0-beta"); otherwise a suffix ("2.1fix", "1.1b") makes a version of its
    /// own.</summary>
    public static bool SameVersion(string? a, string? b) =>
        Numbers(a) is { } x && Numbers(b) is { } y && x.Nums.SequenceEqual(y.Nums) && x.Suffix == y.Suffix
        || Mo2Canonical(a) is { Length: > 0 } ca && ca == Mo2Canonical(b);

    /// <summary>a against b by their leading numbers, then the suffix: a pre-release word (alpha, beta, rc, preview; MO2's
    /// a / b / rc after its four numbers) ranks below none, any other suffix above none ("2.1fix" > "2.1"); null when either
    /// has no leading number ("gdpr-1.0.0"). Versions that are the same (SameVersion) compare 0.</summary>
    public static int? Compare(string? a, string? b)
    {
        if (Numbers(a) is not { } x || Numbers(b) is not { } y) return null;
        if (SameVersion(a, b)) return 0;
        for (var i = 0; i < Math.Max(x.Nums.Count, y.Nums.Count); i++)
        {
            var p = i < x.Nums.Count ? x.Nums[i] : 0;
            var q = i < y.Nums.Count ? y.Nums[i] : 0;
            if (p != q) return p.CompareTo(q);
        }
        if (x.Pre != y.Pre) return x.Pre ? -1 : 1;
        return string.CompareOrdinal(x.Suffix, y.Suffix) switch { 0 => 0, _ when x.Suffix.Length == 0 => -1, _ when y.Suffix.Length == 0 => 1, var c => Math.Sign(c) };
    }

    private static readonly Regex PreWord = new(@"^(?:pre|alpha|beta|rc|preview|dev|test|nightly)");
    private static readonly Regex Mo2Release = new(@"^\d+\.\d+\.\d+\.\d+(?:a|b|rc)(?![a-z])");

    private static (List<long> Nums, string Suffix, bool Pre)? Numbers(string? v)
    {
        var s = (v ?? "").Trim().ToLowerInvariant();
        if (s.Length > 1 && s[0] is 'v' or 'f' or 'd' && char.IsDigit(s[1])) s = s[1..];
        var m = Regex.Match(s, @"^(\d{1,9}(?:\.\d{1,9})*)(.*)$");
        if (!m.Success) return null;
        var nums = m.Groups[1].Value.Split('.').Select(long.Parse).ToList();
        while (nums.Count > 1 && nums[^1] == 0) nums.RemoveAt(nums.Count - 1);
        // MO2 writes a missing suffix as "-" or keeps a trailing letter: letters and digits only
        var suffix = new string(m.Groups[2].Value.Where(char.IsLetterOrDigit).ToArray());
        return (nums, suffix, suffix.Length > 0 && (PreWord.IsMatch(suffix) || Mo2Release.IsMatch(s)));
    }

    private static readonly Regex Mo2Numbers = new(@"^(\d+)(\.(\d+))?(\.(\d+))?(\.(\d+))?");

    /// <summary>The version as MO2 writes it into meta.ini: uibase VersionInfo::parse, then canonicalString
    /// (modorganizer-uibase src/versioninfo.cpp). Four numbers ("1.2" -> "1.2.0.0"); a release word found anywhere after
    /// them becomes a / b / rc and leaves the rest ("5.0.0-beta" -> "5.0.0.0b-"), as does an a or b right after the numbers
    /// ("1.5b" -> "1.5.0.0b"); one number after a leading-zero dot is a decimal ("1.03" -> "f1.03"); "d" dates from 1900 on
    /// keep their d; text with no leading number is kept as it is. Null for an empty version.</summary>
    public static string? Mo2Canonical(string? version)
    {
        var s = (version ?? "").Trim();
        if (s.Length == 0) return null;
        if (s.Equals("final", StringComparison.OrdinalIgnoreCase)) return "1.0.0.0";
        var scheme = 'r';
        if (s[0] is 'f' or 'n' or 'd') { scheme = s[0]; s = s[1..]; }
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        var m = Mo2Numbers.Match(s);
        if (!m.Success) return s.Trim();
        static int N(Group g) => int.TryParse(g.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : 0;
        int major = N(m.Groups[1]), minor = N(m.Groups[3]), sub = 0, subSub = 0, decimals = 0;
        if (m.Groups[5].Success && scheme == 'f') scheme = 'r';
        if (scheme != 'f') { sub = N(m.Groups[5]); subSub = N(m.Groups[7]); }
        if (!m.Groups[5].Success && m.Groups[3].Value.Length > 1 && m.Groups[3].Value.StartsWith('0')) { scheme = 'f'; decimals = m.Groups[3].Value.Length; }
        s = s[m.Length..];
        var release = "";
        if (scheme == 'r')
        {
            // MO2's std::map order: alpha, beta, prealpha, rc; the first found anywhere wins, else an a / b right after
            foreach (var (word, code) in new[] { ("alpha", "a"), ("beta", "b"), ("prealpha", " pre-alpha"), ("rc", "rc") })
            {
                var at = s.IndexOf(word, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                release = code;
                s = s.Remove(at, word.Length);
                break;
            }
            if (release.Length == 0 && s.Length > 0 && s[0] is 'a' or 'b') { release = s[0].ToString(); s = s[1..]; }
        }
        if (scheme == 'd' && major < 1900) scheme = 'r';
        var head = scheme switch
        {
            'f' => $"f{major}.{minor.ToString(CultureInfo.InvariantCulture).PadLeft(decimals, '0')}",
            'n' or 'd' => $"{scheme}{major}.{minor}.{sub}.{subSub}",
            _ => $"{major}.{minor}.{sub}.{subSub}",
        };
        return head + release + s.Trim();
    }

    /// <summary>Whether a newer file can follow an installed one: MAIN and UPDATE files are the mod itself, OPTIONAL files
    /// options and patches, MISCELLANEOUS files extras, each its own line. A retired installed file (OLD_VERSION, ARCHIVED,
    /// REMOVED) lost its category, so any live file may follow it.</summary>
    internal static bool SameLine(string installed, string newer) =>
        Dead.Contains(installed) || Line(installed) == Line(newer);

    private static string Line(string category) => category.ToUpperInvariant() switch
    {
        "MAIN" or "UPDATE" => "MAIN",
        var c => c,
    };

    /// <summary>One mod against its live page. <paramref name="elsewhere"/>: the file ids other folders of the list hold
    /// from the same page (those files are no update of this folder). <paramref name="game"/>: the player's game version, null when it is
    /// not known or on Skyrim VR.</summary>
    public static PlanRow Analyze(InstalledMod mod, LivePage? page, IReadOnlyCollection<string>? elsewhere = null, Version? game = null)
    {
        var row = new PlanRow { Folder = mod.Folder, ModId = mod.ModId, Installed = mod.Version, Have = mod.Version };
        if (page == null) { row.Verdict = "NOT-FETCHED"; return row; }
        if (page.Missing) { row.Verdict = "PAGE-GONE"; row.Tier = "!"; row.Why.Add("page gone on Nexus (hidden, removed or deleted): keep the local copy"); return row; }
        row.Page = page.Name;
        row.Latest = page.Version;
        var byId = page.Files.GroupBy(f => f.FileId.ToString(CultureInfo.InvariantCulture)).ToDictionary(g => g.Key, g => g.First());
        var inst = mod.FileIds.Where(byId.ContainsKey).Select(f => byId[f]).ToList();
        row.InstalledFiles = inst.Select(f => $"{f.Name} {f.Version} [{f.Category}] #{f.FileId}").ToList();
        // what the installed copy is: the newest installed file's own version, else meta.ini's
        var have = inst.OrderByDescending(i => i.Date).FirstOrDefault()?.Version is { Length: > 0 } fv ? fv : mod.Version;
        if (have != null && SameVersion(have, mod.Version)) row.Have = have;
        var missing = mod.FileIds.Where(f => !byId.ContainsKey(f)).ToList();
        // no usable file id: the file of the page with the installed version, where the name or the only main file is clear
        var guess = inst.Count == 0 ? FileMatch.Guess(page.Files, mod.Version, mod.Folder, mod.InstallationFile, page.Name) : null;
        var known = guess != null ? [guess] : inst;
        var last = known.OrderByDescending(f => f.Date).ThenByDescending(f => f.FileId).FirstOrDefault();
        var refDate = last?.Date ?? mod.MetaTime;
        var newer = page.Files.Where(f => f.Date > refDate + 600 && Live.Contains(f.Category)).OrderByDescending(f => f.Date).ToList();
        // a retired file the folder holds next to its own later version (MO2 keeps both ids after an update) was replaced
        var held = known.Where(i => !(Dead.Contains(i.Category) && known.Any(k => k.FileId != i.FileId && Live.Contains(k.Category) && FileMatch.SameFile(k.Name, i.Name)))).ToList();
        var next = held.Select(i => (Of: i, File: FileMatch.Successor(page.Files, i, mod.Folder, last, elsewhere))).Where(x => x.File != null)
            .OrderByDescending(x => SameName(x.File!.Name, x.Of.Name)).ThenByDescending(x => Line(x.File!.Category) == "MAIN").ThenByDescending(x => x.File!.Date).FirstOrDefault();
        // another newer file the author marks as an update (UPDATE), or a main file above the installed main file's version
        // while the page's own version is above it too (a page at the installed version says it is current)
        // (against the higher of the file's and meta.ini's version: a meta.ini above its file id was updated by hand);
        // never a sibling: another add-on, another texture size, a file another folder holds
        var top = Compare(mod.Version, have) > 0 ? mod.Version : have;
        bool UpdateLike(LiveFile f) =>
            (f.Category.Equals("UPDATE", StringComparison.OrdinalIgnoreCase) ? Compare(f.Version, top) is not <= 0
            : f.Category.Equals("MAIN", StringComparison.OrdinalIgnoreCase) && inst.Any(i => Line(i.Category) == "MAIN") && Compare(f.Version, top) > 0
              && Compare(page.Version, top) is not <= 0)
            && inst.Any(i => FileMatch.Lead(page.Files, i, f, elsewhere));
        var status = (page.Status ?? "").ToLowerInvariant();
        if (status.Length > 0 && status != "published") row.Verdict = "PAGE-" + status.ToUpperInvariant();
        else if (inst.Count > 0 && held.Any(i => Dead.Contains(i.Category)))
            row.Verdict = held.Any(i => i.Category is "OLD_VERSION" or "ARCHIVED") ? "OUTDATED" : "FILE-REMOVED";
        // no usable file id, but the installed version is a file of the page and its line goes on
        else if (guess != null && next.File is { } nf && Compare(nf.Version, mod.Version) > 0)
        {
            row.Verdict = "OUTDATED";
            row.ByVersion = true;
            row.Why.Add($"no usable file id in meta.ini: found by its version {mod.Version} ('{guess.Name}')");
        }
        // gone only when the page does not offer the installed version any more
        else if (missing.Count > 0 && inst.Count == 0)
            row.Verdict = page.Files.Any(f => Live.Contains(f.Category) && SameVersion(f.Version, mod.Version)) ? "CURRENT" : "FILE-GONE";
        // no file id and no clear file: no newer file is its update (meta.ini's date said so before)
        else if (mod.FileIds.Count == 0)
        {
            row.Verdict = "NO-FILEID";
            if (Compare(page.Version, mod.Version) > 0) row.Why.Add($"meta.ini says {mod.Version}, the page says {page.Version}; with no file id Concord can't tell which file you have");
        }
        else if (next.File != null) row.Verdict = "NEWER-SAME-NAME";
        else if (newer.Any(UpdateLike)) row.Verdict = "NEWER-OTHER-FILE";
        else row.Verdict = "CURRENT";
        if (row.Verdict == "NEWER-OTHER-FILE")
            row.OtherFiles = newer.Where(UpdateLike).Select(f => $"{f.Name} {f.Version} [{f.Category}]").Take(3).ToList();

        if (row.Verdict is "OUTDATED" or "NEWER-SAME-NAME" or "FILE-REMOVED")
        {
            if (next.File is { } best)
            {
                row.Successor = best;
                row.SuccessorDate = DateTimeOffset.FromUnixTimeSeconds(best.Date).ToString("yyyy-MM-dd");
                var same = known.Where(i => SameVersion(i.Version, best.Version)).ToList();
                // a changed file under the old number: nothing on the page says so, only that the installed one was retired for it
                if (same.Count > 0 && same.All(i => Dead.Contains(i.Category) && SameName(i.Name, best.Name) && best.Date > i.Date + 600))
                    row.Verdict2 = "REPLACED";
                else if (same.Count > 0)
                    row.Verdict2 = "SAME-VERSION";
                else if (SameVersion(best.Version, mod.Version))
                    row.Verdict2 = "META-SAYS-UPDATED";
                else if (Compare(best.Version, have) is < 0)
                    row.Verdict2 = "OLDER-VERSION";
                else if (Compare(best.Version, have) == null && have != null)
                    row.Verdict2 = "NOT-COMPARABLE";
            }
            // a re-upload of the installed version, or an update already installed: nothing newer
            if (row.Verdict2 is "SAME-VERSION" or "META-SAYS-UPDATED") row.Verdict = "CURRENT";
        }
        if (row.Verdict == "CURRENT" && !known.Any(i => FileMatch.PreRelease(i.Name, i.Version)) &&
            newer.FirstOrDefault(f => FileMatch.PreRelease(f.Name, f.Version)) is { } pre)
            row.Why.Add($"a pre-release is out ({pre.Name} {pre.Version}); you have a stable file");
        row.NewerSideFiles = newer.Where(f => f != row.Successor).Take(10).ToList();
        // the changelog of the successor and the earlier versions of its file since the installed date, oldest first; of an
        // other-file row, its update-like files' (a patch uploaded later is not this mod's changelog)
        var stem = row.Successor != null ? Stem(row.Successor.Name) : "";
        var logged = row.Successor != null
            ? page.Files.Where(f => f.Date > refDate + 600 && f.Date <= row.Successor.Date && (f == row.Successor || Similar(Stem(f.Name), stem) >= 0.6))
            : row.Verdict == "NEWER-OTHER-FILE" ? newer.Where(UpdateLike) : [];
        // the whole notes and the text under the files: a "requires a new game" often stands far down, or only there
        foreach (var (flag, says) in Update.AuthorSays.Risks(Update.AuthorSays.News(logged, known)))
            row.AuthorSays.TryAdd(flag, Flat(says, 160));
        if (row.Successor is { } file) (row.OtherGame, row.Game) = (Update.AuthorSays.OtherGame(file, game), game);
        var lines = logged.Where(f => f.Changelog is { Count: > 0 })
            .OrderBy(f => f.Date).Select(f => $"{f.Version}: {Flat(string.Join(" / ", f.Changelog!), 240)}").Distinct().ToList();
        row.Changelog = lines.Count > 0 ? string.Join(" | ", lines) : row.Successor != null ? $"{row.Successor.Version} (no changelog text)" : "";
        return row;
    }

    /// <summary>A held item for this mod: by id or folder first, else a name from a plan's heading that the folder or the page
    /// starts with, or its short name.</summary>
    private static HeldItem? HeldFor(PlanRow row, IReadOnlyList<HeldItem> held) =>
        held.LastOrDefault(x => !x.ByName && (x.Key == row.ModId || x.Key.Equals(row.Folder, StringComparison.OrdinalIgnoreCase)))
        ?? held.LastOrDefault(x => x.ByName && (Starts(row.Folder, x.Key) || Starts(row.Page, x.Key) || ShortNameOf(x.Key, row.Folder, row.Page)));

    private static bool Starts(string? s, string name) =>
        s != null && s.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (s.Length == name.Length || !char.IsLetterOrDigit(s[name.Length]));

    // a sentence that says the build itself is a beta or broken: "Beta of the upcoming v4.2", "this is an untested version";
    // not "added experimental VR support", "no longer experimental", "fixed since the beta build"
    private const string Early = "(?:beta|alpha|preview|pre-?release|nightly|experimental|untested|unstable)";
    private static readonly Regex PreSentence = new($@"(?i)^(?:this|it)(?: is|'s) (?:\w+ ){{0,3}}{Early}\b(?! (?:support|feature|option|setting|patch))" +
        $@"|^(?:(?:an?|the|first|new|public|v?\d[\w.]*) ){{0,3}}{Early}\s*(?:(?:of|release|build|version)\b|[:!.\-]|$)" +
        $@"|\b(?:{Early}|test|dev|broken)\s+(?:build|release|version|upload|file|update)\b" +
        $@"|\b(?:this|the)\s+(?:build|release|version|file|update|upload)\s+(?:is|may be|might be)\s+(?:\w+\s+){{0,3}}(?:{Early}|broken|unfinished)\b" +
        $@"|\bstill (?:in )?{Early}\b");
    private static readonly Regex PreNot = new(@"(?i)\b(?:no longer|not (?:an? )?|out of|left|fix(?:ed|es)?|since|from the|instead of|replaces?|previous|old|earlier)\b");
    private static readonly Regex Negated = new(@"(?i)(?:\b(?:no|not|never|without|nothing)\b|n't\b)[^.,;:/|]{0,25}$");

    /// <summary>The risk flags of a successor: its name and version, then its changelog sentence by sentence ("no new game
    /// needed" is no risk, "added experimental VR support" is no beta).</summary>
    private static IEnumerable<string> Risks(PlanRow row)
    {
        static List<string> Sentences(string t) => Regex.Split(t, @"(?<=[.!?])\s+|\s*[/|;\n]\s*|(?:^|(?<=\| ))[^\s:]{1,20}:\s")
            .Select(x => x.Trim(' ', '-', '*', '\t')).Where(x => x.Length > 0).ToList();
        // whether it is a beta is said by its own notes; those of the versions between are about older files
        var own = row.Successor?.Changelog is { Count: > 0 } c ? string.Join(" / ", c) : row.Changelog.Split(" | ")[^1];
        if (FileMatch.PreRelease(row.Successor?.Name, row.Successor?.Version) ||
            Sentences(own).Any(x => PreSentence.Matches(x).Any(m => !PreNot.IsMatch(x[..(m.Index + m.Length)])))) yield return "pre-release";
        var all = Sentences(row.Changelog);
        foreach (var (flag, rx) in RiskWords)
            if (row.AuthorSays.ContainsKey(flag) || all.Any(x => rx.Matches(x).Any(m => !Negated.IsMatch(x[..m.Index])))) yield return flag;
    }

    private static readonly (string Flag, Regex Rx)[] RiskWords =
    [
        ("new game", new(@"(?i)\b(new game|clean save|not save[- ]safe|start a new)\b")),
        ("removes files", new(@"(?i)\b(removed|deleted|delete the folder|no longer (?:needed|required|included)|dropped|retired)\b")),
        ("new requirement", new(@"(?i)\b(now requires?|requires? (?:the )?(?:latest|new)|new requirement|needs? .{0,30}\b\d+\.\d+)")),
        ("runtime", new(@"(?i)\b(1\.6\.\d{3,4}|1\.5\.97|1\.7\.\d+|(?:AE|SE|SSE|skyrim|runtime|game(?: version)?) v?1\.7(?![.\d])|address library|vr only|gog)\b")),
        ("install rule", new(@"(?i)\b(replace,? not merge|uninstall (?:the )?old|install fresh|clean install)\b")),
    ];

    /// <summary>Whether a mod gives PGPatcher PBR files to work with: its folder has PBRNifPatcher rules or PBR textures.</summary>
    public static bool HasPbrFiles(string modDir) =>
        Directory.Exists(Path.Combine(modDir, "PBRNifPatcher")) || Directory.Exists(Path.Combine(modDir, "textures", "pbr"));

    /// <summary>Whether a mod folder is PGPatcher's output (the tool and mods that only name it are not).</summary>
    public static bool IsPgPatcherOutput(string modDir) => File.Exists(Path.Combine(modDir, "ParallaxGen_Diff.json"));

    /// <summary>From this many plugins of other mods on, an update is never "safe".</summary>
    public const int ManyDependents = 10;

    private static readonly Regex VrMention = new(@"(?i)\b(?:vr|sksevr|skyrimvr)\b(?! (?:is |are )?un)(?![^.,;!?\n]{0,25}(?:\bnot\b|n't\b|\bunsupported\b|\bremoved\b|\bdropped\b))");

    /// <summary>Whether a text speaks for Skyrim VR ("no VR support" and "VR is not supported" do not).</summary>
    private static bool NamesVr(string text) => VrMention.Matches(text).Any(m => !Negated.IsMatch(text[..m.Index]));

    /// <summary>The tier and its reasons, from code: held first, then pre-release words (a held entry the plan cleared as GO /
    /// GO-BUILD wins over them: they become a reason), the redo hits' kinds, what the changelog says. A DLL in the folder
    /// adds a reason only on SE/AE; on Skyrim VR (1.4.15), a flat-game SKSE DLL update without a VR mention is never Tier 1.</summary>
    public static void Tier(PlanRow row, IReadOnlyList<HeldItem> held, bool hasDll, int dependents = 0, bool feedsPgPatcher = false, bool vr = false)
    {
        row.HasDll = hasDll;
        row.Dependents = dependents;
        row.ChangelogFlags.AddRange(Risks(row));
        if (row.Verdict is "PAGE-GONE") return;
        var actionable = row.Successor != null && row.Verdict2 == null;
        var h = HeldFor(row, held);
        if (h != null && h.Verdict == "DONE") { row.Tier = "-"; row.Why.Add("held plan: DONE (" + h.Reason + ")"); return; }
        if (!actionable)
        {
            row.Tier = row.Verdict switch
            {
                "NEWER-OTHER-FILE" => "Q",
                "FILE-GONE" or "OUTDATED" or "FILE-REMOVED" => "Q",
                _ when row.Verdict.StartsWith("PAGE-") => "!",
                _ => "-",
            };
            if (row.Verdict2 is "META-SAYS-UPDATED") { row.Tier = "-"; row.Why.Add("already updated: meta.ini's file id is stale"); }
            else if (row.Verdict2 is "SAME-VERSION") { row.Tier = "-"; row.Why.Add($"{row.Successor?.Version} is the installed version (a re-upload or a variant): nothing to update"); }
            else if (row.Verdict2 is "REPLACED") { row.Tier = "Q"; row.Why.Add($"the author replaced your file on {row.SuccessorDate} with one of the same name and number ({row.Successor?.Version}). Concord can't see what changed in it: look at the page, or get it again"); }
            else if (row.Verdict2 is "OLDER-VERSION") { row.Tier = "Q"; row.Why.Add($"the newest same-name file says {row.Successor?.Version}, older than the installed {row.Installed}: another file line, check by hand"); }
            else if (row.Verdict2 is "NOT-COMPARABLE") { row.Tier = "Q"; row.Why.Add($"versions not comparable ({row.Installed} vs {row.Successor?.Version}): check by hand"); }
            else if (row.Tier == "Q") row.Why.Add(row.Verdict == "NEWER-OTHER-FILE"
                ? $"a differently named newer file{(row.OtherFiles.Count > 0 ? ": " + string.Join("; ", row.OtherFiles) : "")}; maybe an update, maybe another option: check by hand"
                : "installed file retired or gone and no successor by name: check by hand");
            if (h != null && row.Tier != "-") { row.Tier = "H"; row.HeldReason = h.Reason; row.Why.Insert(0, $"held ({h.Verdict}): {h.Reason}"); }
            return;
        }
        if (h != null && h.Verdict is not ("GO" or "GO-BUILD"))
        {
            row.Tier = "H"; row.HeldReason = h.Reason;
            row.Why.Add($"held ({h.Verdict}): {h.Reason}");
            return;
        }
        if (row.ChangelogFlags.Contains("pre-release") && h?.Verdict is "GO" or "GO-BUILD")
            row.Why.Add("pre-release words in the file or changelog, but the held plan cleared it as " + h.Verdict);
        else if (row.ChangelogFlags.Contains("pre-release"))
        {
            row.Tier = "H"; row.HeldReason = "pre-release / broken build named in the file or changelog";
            row.Why.Add(row.HeldReason);
            return;
        }
        var tier = 1;
        if (row.Redo.Any(r => r.Kind == "rebuild")) { tier = 3; row.Why.Add("redo step: " + string.Join("; ", row.Redo.Where(r => r.Kind == "rebuild").Select(r => r.Title).Distinct().Take(3))); }
        else if (row.Redo.Any(r => r.Kind == "config")) { tier = 2; row.Why.Add("config redo: " + string.Join("; ", row.Redo.Where(r => r.Kind == "config").Select(r => r.Title).Distinct().Take(3))); }
        else if (row.Redo.Count > 0) { tier = 2; row.Why.Add("redo note: " + string.Join("; ", row.Redo.Select(r => r.Title).Distinct().Take(3))); }
        if (h?.Verdict == "GO-BUILD") { tier = 3; row.Why.Add("held plan GO-BUILD: " + h.Reason); }
        else if (h?.Verdict == "GO") row.Why.Add("held plan GO: " + h.Reason);
        // "safe" is a promise: not for a mod much of the list is built on, nor for a file known by its version only
        if (dependents >= ManyDependents) { tier = Math.Max(tier, 2); row.Why.Add($"{dependents} active plugins of other mods build on it: check their patches"); }
        // PGPatcher works PBR files into its output, and that output wins over the mod: until it runs again the list shows the old ones
        if (feedsPgPatcher) { tier = 3; row.Why.Add("PBR files that PGPatcher reads: run PGPatcher again after the update"); }
        if (row.ByVersion) tier = Math.Max(tier, 2);
        if (row.OtherGame != null) { tier = Math.Max(tier, 2); row.Why.Add($"the page says this file is for {row.OtherGame}; your game is {row.Game}"); }
        if (hasDll)
        {
            if (vr && !NamesVr($"{row.Folder} | {row.Page} | {row.Successor?.Name} | {row.Changelog}"))
            {
                tier = Math.Max(tier, 2);
                row.Why.Add(row.ChangelogFlags.Contains("runtime")
                    ? "Skyrim VR 1.4.15: update names SE/AE versions without mentioning VR - verify VR 1.4.15 support before installing"
                    : "Skyrim VR 1.4.15: SKSE DLL update does not mention VR - verify VR 1.4.15 support before installing");
            }
            else row.Why.Add("SKSE DLL in the folder: check the new DLL loads on this runtime");
        }
        string Says(params string[] flags) => flags.Select(f => row.AuthorSays.GetValueOrDefault(f)).FirstOrDefault(s => s != null) is { } s ? $" (\"{s}\")" : "";
        if (row.ChangelogFlags.Contains("removes files") || row.ChangelogFlags.Contains("install rule")) { tier = Math.Max(tier, 2); row.Why.Add("changelog: files removed / install rule" + Says("removes files", "install rule")); }
        if (row.ChangelogFlags.Contains("new requirement") || row.ChangelogFlags.Contains("new game")) { tier = Math.Max(tier, 3); row.Why.Add("changelog: " + string.Join(", ", row.ChangelogFlags.Where(f => f is "new requirement" or "new game")) + Says("new game", "new requirement")); }
        // a file built for other game versions than the user's does not load, or crashes: never "safe" by itself
        if (row.ChangelogFlags.Contains("runtime")) { tier = Math.Max(tier, 2); row.Why.Add("changelog names game versions or Address Library: check that this file fits your game"); }
        if (row.Why.Count == 0) row.Why.Add(row.Changelog.Length == 0 ? "no redo step; no changelog to check" : "no redo step, no risk words");
        row.Tier = tier.ToString(CultureInfo.InvariantCulture);
    }

    public static UpdatePlanReport Build(IReadOnlyList<InstalledMod> mods, IReadOnlyDictionary<string, LivePage> pages,
        Dictionary<string, List<(string Title, string Text)>> redo, List<Dictionary<string, string>> registry, IReadOnlyList<HeldItem> held,
        Func<string, bool> hasDll, Func<string, int>? dependents = null, Func<string, bool>? feedsPgPatcher = null, bool vr = false, string? game = null)
    {
        // what is said about the flat game's versions says nothing about VR
        var version = !vr && Version.TryParse(game, out var v) && v.Build >= 0 ? new Version(v.Major, v.Minor, v.Build) : null;
        var r = new UpdatePlanReport { Taken = DateTime.Now.ToString("s"), Linked = mods.Count, Pages = pages.Count };
        var byPage = mods.ToLookup(m => m.ModId);
        foreach (var m in mods)
        {
            var row = Analyze(m, pages.GetValueOrDefault(m.ModId), byPage[m.ModId].Where(o => o != m).SelectMany(o => o.FileIds).Except(m.FileIds).ToHashSet(), version);
            if (row.Successor != null || row.Verdict is "FILE-GONE" or "OUTDATED" or "FILE-REMOVED" or "NEWER-OTHER-FILE")
                row.Redo = RedoFor(m.Folder, m.ModId, redo, registry, row.Page);
            Tier(row, held, hasDll(m.Folder), row.Successor != null && dependents != null ? dependents(m.Folder) : 0,
                row.Successor != null && feedsPgPatcher != null && feedsPgPatcher(m.Folder), vr);
            r.Rows.Add(row);
        }
        r.Verdicts = r.Rows.GroupBy(x => x.Verdict).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count());
        return r;
    }

    private static int TierOrder(string t) => t switch { "1" => 0, "2" => 1, "3" => 2, _ => 9 };

    /// <summary>The nxm download list (review/tools/nxm_send.py format): [modid, fileid, "label [tier N]"], safest first, one
    /// per file. held: the held list instead, the reason in the label.</summary>
    public static JsonArray DownloadList(UpdatePlanReport r, bool held)
    {
        var a = new JsonArray();
        var rows = r.Rows.Where(x => x.Successor != null && x.Verdict2 == null && (held ? x.Tier == "H" : TierOrder(x.Tier) < 9))
            .OrderBy(x => TierOrder(x.Tier)).ThenBy(x => x.Folder, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<long>();
        foreach (var x in rows)
        {
            if (!seen.Add(x.Successor!.FileId)) continue;
            var label = $"{x.Successor.Name} {x.Successor.Version} [{(held ? "held: " + x.HeldReason : "tier " + x.Tier)}]";
            a.Add(new JsonArray(long.Parse(x.ModId, CultureInfo.InvariantCulture), x.Successor.FileId, label));
        }
        return a;
    }

    public static string Tsv(UpdatePlanReport r)
    {
        var sb = new StringBuilder("modid\tpage\tfolder\tinstalled\tlatest\ttier\tverdict\twhy\tredo\tchangelog\n");
        static string C(string? s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
        foreach (var x in r.Rows.Where(x => x.Tier != "-").OrderBy(x => x.Tier == "!" ? 8 : TierOrder(x.Tier)).ThenBy(x => x.Folder, StringComparer.OrdinalIgnoreCase))
            sb.Append(CultureInfo.InvariantCulture, $"{x.ModId}\t{C(x.Page)}\t{C(x.Folder)}\t{C(x.Installed)}\t{C(x.Successor is { } s ? $"{s.Name} {s.Version} ({x.SuccessorDate}) #{s.FileId}" : "")}\t{x.Tier}\t{x.Verdict}{(x.Verdict2 != null ? "/" + x.Verdict2 : "")}\t{C(string.Join("; ", x.Why))}\t{C(string.Join(" || ", x.Redo.Select(h => $"{h.Source}[{h.Kind}] {h.Title}: {h.Text}")))}\t{C(x.Changelog)}\n");
        return sb.ToString();
    }

    public static string Summary(UpdatePlanReport r)
    {
        int T(string t) => r.Rows.Count(x => x.Tier == t);
        return $"updates plan ({r.Taken}{(r.Only != null ? ", only the mods you named" : "")}): {r.Linked} Nexus-linked mods, {r.Pages} pages - tier 1: {T("1")}, tier 2: {T("2")}, tier 3: {T("3")}, " +
               $"held: {T("H")}, by hand: {T("Q")}, page gone: {T("!")}; {r.Rows.Count(x => x.Verdict2 == "META-SAYS-UPDATED")} already updated (stale file id), " +
               $"{r.Rows.Count(x => x.Verdict2 == "SAME-VERSION")} re-uploads of the installed version" +
               (r.Rows.Count(x => x.Verdict == "NO-FILEID") is > 0 and var noFile ? $"; {noFile} not compared for certain (Mod Organizer does not know which file of the page is installed)" : "") +
               (r.NoAnswer ? $"; Nexus did not answer: {r.NotAsked} page(s) not looked up" : "");
    }

    public static string Render(UpdatePlanReport r)
    {
        var sb = new StringBuilder("# Update plan\n\n");
        sb.AppendLine(Summary(r)).AppendLine();
        sb.AppendLine("Tiers: 1 safe, 2 safe + config redo, 3 update + redo step (patch, port, rebuild, generator), H held, Q check by hand, ! page gone.");
        sb.AppendLine("Every tier comes from code: held list / held plan, pre-release words, redo sections and registry rows (config vs rebuild), a DLL in the folder, changelog words. Read the changelog column before queueing.").AppendLine();
        foreach (var s in r.Sources) sb.AppendLine("- source: " + s);
        foreach (var n in r.Notes) sb.AppendLine("- NOTE: " + n);
        sb.AppendLine().AppendLine("## Verdicts against the live pages").AppendLine();
        foreach (var (k, v) in r.Verdicts) sb.AppendLine($"- {k}: {v}");
        foreach (var (title, tiers) in new[] { ("Queue (safest first)", new[] { "1", "2", "3" }), ("Held", new[] { "H" }), ("Check by hand", new[] { "Q" }), ("Page gone", new[] { "!" }) })
        {
            var rows = r.Rows.Where(x => tiers.Contains(x.Tier)).OrderBy(x => TierOrder(x.Tier)).ThenBy(x => x.Folder, StringComparer.OrdinalIgnoreCase).ToList();
            sb.AppendLine().AppendLine($"## {title} ({rows.Count})").AppendLine();
            if (rows.Count == 0) continue;
            sb.AppendLine("| tier | mod | installed | latest | why | redo | changelog |").AppendLine("|---|---|---|---|---|---|---|");
            static string Md(string? s) => (s ?? "").Replace("|", "\\|").Replace("\n", " ");
            foreach (var x in rows)
                sb.AppendLine($"| {x.Tier} | {Md(x.Folder)} ({x.ModId}) | {Md(x.Installed)} | {Md(x.Successor is { } s ? $"{s.Name} {s.Version} ({x.SuccessorDate})" : x.Verdict)} | " +
                              $"{Md(string.Join("; ", x.Why))}{(x.ChangelogFlags.Count > 0 ? " [" + string.Join(", ", x.ChangelogFlags) + "]" : "")} | " +
                              $"{Md(string.Join(" / ", x.Redo.Select(h => $"{h.Source}: {h.Title}").Distinct().Take(4)))} | {Md(x.Changelog.Length > 300 ? x.Changelog[..300] + "..." : x.Changelog)} |");
        }
        return sb.ToString();
    }
}

/// <summary>RFC 4180 CSV: quoted fields with doubled quotes and line breaks inside.</summary>
public static class Csv
{
    public static List<List<string>> Parse(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
                continue;
            }
            switch (c)
            {
                case '"' when field.Length == 0: quoted = true; break;
                case ',': row.Add(field.ToString()); field.Clear(); break;
                case '\r': break;
                case '\n': row.Add(field.ToString()); field.Clear(); rows.Add(row); row = []; break;
                default: field.Append(c); break;
            }
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows;
    }
}
