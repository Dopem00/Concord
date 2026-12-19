using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Core.Update;

/// <summary>One file on a Nexus page as the keyless v2 GraphQL API lists it. Date: unix seconds.</summary>
public sealed record LiveFile(long FileId, string Name, string Version, string Category, long Date, long Size = 0, List<string>? Changelog = null);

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

    /// <summary>POST one query; null after four failed tries.</summary>
    public static string? Http(string query)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Concord-updates/1.0");
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                var body = new StringContent(new JsonObject { ["query"] = query }.ToJsonString(), Encoding.UTF8, "application/json");
                var r = client.PostAsync(Endpoint, body).GetAwaiter().GetResult();
                var text = r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                if (text.TrimStart().StartsWith('{')) return text;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
            Thread.Sleep(TimeSpan.FromSeconds(5 * (attempt + 1)));
        }
        return null;
    }

    private static string ModField(string id) =>
        $"m{id}:mod(modId:\"{id}\", gameId:\"1704\"){{name version updatedAt status author}}";

    private static string FilesField(string id, bool changelog) =>
        $"f{id}:modFiles(modId:{id}, gameId:1704){{fileId name version category date size{(changelog ? " changelogText" : "")}}}";

    /// <summary>Pages for the ids (each id once). changelog: the files' changelogText too (asked for candidates only - it is
    /// the long part of an answer).</summary>
    public static Dictionary<string, LivePage> Fetch(IEnumerable<string> ids, Func<string, string?> graph, bool changelog, Action<string>? progress = null,
        int pauseMs = 700)
    {
        var all = ids.Distinct().ToList();
        var pages = new Dictionary<string, LivePage>();
        for (var i = 0; i < all.Count; i += Batch)
        {
            var chunk = all.Skip(i).Take(Batch).ToList();
            var root = Parse(graph("query{ " + string.Join(" ", chunk.Select(id => ModField(id) + " " + FilesField(id, changelog))) + " }"));
            var data = root?["data"] as JsonObject;
            if (root == null || data == null || root["errors"] is JsonArray { Count: > 0 })
            {
                // one missing page nulls the whole reply: each page (and its files) on its own
                foreach (var id in chunk)
                {
                    var page = new LivePage { ModId = id };
                    var m = Parse(graph("query{ " + ModField(id) + " }"));
                    var f = Parse(graph("query{ " + FilesField(id, changelog) + " }"));
                    foreach (var r in new[] { m, f })
                        foreach (var e in r?["errors"] as JsonArray ?? [])
                            if (e?["message"]?.GetValue<string>() is { } msg) page.Errors.Add(msg);
                    Fill(page, m?["data"]?[$"m{id}"] as JsonObject, f?["data"]?[$"f{id}"] as JsonArray);
                    pages[id] = page;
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
            if (pauseMs > 0 && i + Batch < all.Count) Thread.Sleep(pauseMs);
        }
        return pages;
    }

    private static JsonObject? Parse(string? text)
    {
        if (text == null) return null;
        try { return JsonNode.Parse(text) as JsonObject; }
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
                Long(o["size"]), cl));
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

/// <summary>A held update: why, and since when. Verdict (from a held plan): GO | GO-BUILD | END SWEEP | WAIT | DONE | HOLD.</summary>
public sealed record HeldItem(string Key, string Reason, string Verdict = "HOLD", string? Since = null);

/// <summary>One row of the plan: a mod, its verdict against the live page, the successor file, the tier and why.</summary>
public sealed class PlanRow
{
    public string Folder { get; set; } = "";
    public string ModId { get; set; } = "";
    public string? Page { get; set; }
    public string? Installed { get; set; }
    public List<string> InstalledFiles { get; set; } = [];
    /// <summary>CURRENT | OUTDATED (an installed file was retired) | FILE-REMOVED | FILE-GONE (the page no longer lists it) |
    /// NEWER-SAME-NAME | NEWER-OTHER-FILE (only other newer files) | NO-FILEID | PAGE-GONE | PAGE-&lt;status&gt;.</summary>
    public string Verdict { get; set; } = "";
    /// <summary>META-SAYS-UPDATED: meta.ini's version already is the successor's (the file id is stale).</summary>
    public string? Verdict2 { get; set; }
    public LiveFile? Successor { get; set; }
    public string? SuccessorDate { get; set; }
    /// <summary>1 safe | 2 safe + config redo | 3 update + redo step (patch, port, rebuild, generator) | H held | Q by hand | ! page gone | - nothing to do.</summary>
    public string Tier { get; set; } = "-";
    public List<string> Why { get; set; } = [];
    public string Changelog { get; set; } = "";
    public List<string> ChangelogFlags { get; set; } = [];
    public bool HasDll { get; set; }
    public List<RedoHit> Redo { get; set; } = [];
    public string? HeldReason { get; set; }
    public List<LiveFile> NewerSideFiles { get; set; } = [];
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

    /// <summary>Redo hits for one mod: REDO sections titled with its folder name, registry rows with its Nexus id or naming
    /// the folder in for_mods / patch. Kind: config | rebuild | note (from the text: what an update wipes).</summary>
    public static List<RedoHit> RedoFor(string folder, string modId, Dictionary<string, List<(string Title, string Text)>> sections,
        List<Dictionary<string, string>> registry)
    {
        var hits = new List<RedoHit>();
        if (sections.TryGetValue(folder, out var secs))
            foreach (var (t, text) in secs) hits.Add(new RedoHit("REDO", t, Flat(text, 400), KindOf(text)));
        foreach (var row in registry)
        {
            var id = row.GetValueOrDefault("nexus_id")?.Trim();
            var forMods = row.GetValueOrDefault("for_mods") ?? "";
            var name = row.GetValueOrDefault("patch") ?? "";
            var byId = id == modId && !string.IsNullOrEmpty(id);
            var byName = folder.Length >= 6 && (forMods.Contains(folder, StringComparison.OrdinalIgnoreCase) || name.Contains(folder, StringComparison.OrdinalIgnoreCase));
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
            if (!m.Success) continue;
            var reason = lines.Skip(i + 1).TakeWhile(l => !l.StartsWith("## ")).FirstOrDefault(l => l.TrimStart().StartsWith("- "))?.Trim()[2..] ?? m.Groups["name"].Value;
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
        return Regex.Replace(s, "[^a-z]+", " ").Trim();
    }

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

    /// <summary>The same version once MO2's padding is undone ("1.0.0.0" = "1.0.0", "f1.00" = "1.0"); numbers only - a
    /// suffix ("2.1fix", "1.1b") makes a version of its own.</summary>
    public static bool SameVersion(string? a, string? b) =>
        Numbers(a) is { } x && Numbers(b) is { } y && x.Nums.SequenceEqual(y.Nums) && x.Suffix == y.Suffix;

    /// <summary>a against b by their leading numbers (then a suffix ranks above none: "2.1fix" > "2.1"); null when either
    /// has no leading number ("gdpr-1.0.0").</summary>
    public static int? Compare(string? a, string? b)
    {
        if (Numbers(a) is not { } x || Numbers(b) is not { } y) return null;
        for (var i = 0; i < Math.Max(x.Nums.Count, y.Nums.Count); i++)
        {
            var p = i < x.Nums.Count ? x.Nums[i] : 0;
            var q = i < y.Nums.Count ? y.Nums[i] : 0;
            if (p != q) return p.CompareTo(q);
        }
        return string.CompareOrdinal(x.Suffix, y.Suffix) switch { 0 => 0, _ when x.Suffix.Length == 0 => -1, _ when y.Suffix.Length == 0 => 1, var c => Math.Sign(c) };
    }

    private static (List<long> Nums, string Suffix)? Numbers(string? v)
    {
        var s = (v ?? "").Trim().ToLowerInvariant();
        if (s.Length > 1 && s[0] is 'v' or 'f' or 'd' && char.IsDigit(s[1])) s = s[1..];
        var m = Regex.Match(s, @"^(\d{1,9}(?:\.\d{1,9})*)(.*)$");
        if (!m.Success) return null;
        var nums = m.Groups[1].Value.Split('.').Select(long.Parse).ToList();
        while (nums.Count > 1 && nums[^1] == 0) nums.RemoveAt(nums.Count - 1);
        // MO2 writes a missing suffix as "-" or keeps a trailing letter: letters and digits only
        return (nums, new string(m.Groups[2].Value.Where(char.IsLetterOrDigit).ToArray()));
    }

    public static PlanRow Analyze(InstalledMod mod, LivePage? page)
    {
        var row = new PlanRow { Folder = mod.Folder, ModId = mod.ModId, Installed = mod.Version };
        if (page == null) { row.Verdict = "NOT-FETCHED"; return row; }
        if (page.Missing) { row.Verdict = "PAGE-GONE"; row.Tier = "!"; row.Why.Add("page gone on Nexus (hidden, removed or deleted): keep the local copy"); return row; }
        row.Page = page.Name;
        var byId = page.Files.GroupBy(f => f.FileId.ToString(CultureInfo.InvariantCulture)).ToDictionary(g => g.Key, g => g.First());
        var inst = mod.FileIds.Where(byId.ContainsKey).Select(f => byId[f]).ToList();
        row.InstalledFiles = inst.Select(f => $"{f.Name} {f.Version} [{f.Category}] #{f.FileId}").ToList();
        var missing = mod.FileIds.Where(f => !byId.ContainsKey(f)).ToList();
        var refDate = inst.Count > 0 ? inst.Max(f => f.Date) : mod.MetaTime;
        var newer = page.Files.Where(f => f.Date > refDate + 600 && Live.Contains(f.Category))
            .Select(f => (File: f, Match: inst.Count == 0 ? 0 : inst.Max(i => Similar(Stem(f.Name), Stem(i.Name)))))
            .OrderByDescending(x => x.File.Date).ToList();
        var status = (page.Status ?? "").ToLowerInvariant();
        if (status.Length > 0 && status != "published") row.Verdict = "PAGE-" + status.ToUpperInvariant();
        else if (inst.Any(i => Dead.Contains(i.Category)))
            row.Verdict = inst.Any(i => i.Category is "OLD_VERSION" or "ARCHIVED") ? "OUTDATED" : "FILE-REMOVED";
        else if (missing.Count > 0 && inst.Count == 0) row.Verdict = "FILE-GONE";
        else if (newer.Any(x => x.Match >= 0.6)) row.Verdict = "NEWER-SAME-NAME";
        else if (newer.Count > 0) row.Verdict = "NEWER-OTHER-FILE";
        else if (mod.FileIds.Count == 0) row.Verdict = "NO-FILEID";
        else row.Verdict = "CURRENT";

        if (row.Verdict is "OUTDATED" or "NEWER-SAME-NAME" or "FILE-REMOVED")
        {
            var cands = newer.Where(x => x.Match >= 0.6 && !x.File.Category.Equals("MISCELLANEOUS", StringComparison.OrdinalIgnoreCase) || x.Match >= 0.95).ToList();
            if (cands.Count > 0)
            {
                var best = cands.OrderByDescending(x => x.Match >= 0.9).ThenByDescending(x => x.File.Date).First().File;
                row.Successor = best;
                row.SuccessorDate = DateTimeOffset.FromUnixTimeSeconds(best.Date).ToString("yyyy-MM-dd");
                // what the installed copy is: the newest installed file's own version, else meta.ini's
                var have = inst.OrderByDescending(i => i.Date).FirstOrDefault()?.Version is { Length: > 0 } fv ? fv : mod.Version;
                if (inst.Any(i => SameVersion(i.Version, best.Version)))
                    row.Verdict2 = "SAME-VERSION";
                else if (SameVersion(best.Version, mod.Version))
                    row.Verdict2 = "META-SAYS-UPDATED";
                else if (Compare(best.Version, have) is < 0)
                    row.Verdict2 = "OLDER-VERSION";
                else if (Compare(best.Version, have) == null && have != null)
                    row.Verdict2 = "NOT-COMPARABLE";
            }
        }
        row.NewerSideFiles = newer.Where(x => x.File != row.Successor).Select(x => x.File).Take(10).ToList();
        // the changelog of every live file between the installed date and the successor, oldest first
        var upto = row.Successor?.Date ?? long.MaxValue;
        var lines = page.Files.Where(f => f.Date > refDate + 600 && f.Date <= upto && f.Changelog is { Count: > 0 })
            .OrderBy(f => f.Date).Select(f => $"{f.Version}: {Flat(string.Join(" / ", f.Changelog!), 240)}").Distinct().ToList();
        row.Changelog = lines.Count > 0 ? string.Join(" | ", lines) : row.Successor != null ? $"{row.Successor.Version} (no changelog text)" : "";
        return row;
    }

    private static readonly (string Flag, Regex Rx)[] RiskWords =
    [
        // "broken" only as a build that is broken, not "fixed broken X" in a changelog
        ("pre-release", new(@"(?i)\b(beta|alpha|experimental|untested|test build|prerelease|pre-release|preview|nightly|dev build|rc\d*|(?<!\bfix(?:ed|es)?\s+(?:a\s+|the\s+)?)broken\s+(?:build|release|version|upload|file|update))\b")),
        ("new game", new(@"(?i)\b(new game|clean save|not save[- ]safe|start a new)\b")),
        ("removes files", new(@"(?i)\b(removed|deleted|delete the folder|no longer (?:needed|required|included)|dropped|retired)\b")),
        ("new requirement", new(@"(?i)\b(now requires?|requires? (?:the )?(?:latest|new)|new requirement|needs? .{0,30}\b\d+\.\d+)")),
        ("runtime", new(@"(?i)\b(1\.6\.\d{3,4}|1\.5\.97|1\.7\.\d+|address library|vr only|gog)\b")),
        ("install rule", new(@"(?i)\b(replace,? not merge|uninstall (?:the )?old|install fresh|clean install)\b")),
    ];

    /// <summary>The tier and its reasons, from code: held first, then pre-release words (a held entry the plan cleared as GO /
    /// GO-BUILD wins over them: they become a reason), the redo hits' kinds, what the changelog says. A DLL in the folder
    /// adds a reason only (check the new DLL loads on this runtime); it does not change the tier.</summary>
    public static void Tier(PlanRow row, IReadOnlyList<HeldItem> held, bool hasDll)
    {
        row.HasDll = hasDll;
        var text = $"{row.Successor?.Name} {row.Successor?.Version} {row.Changelog}";
        foreach (var (flag, rx) in RiskWords) if (rx.IsMatch(text)) row.ChangelogFlags.Add(flag);
        if (row.Verdict is "PAGE-GONE") return;
        var actionable = row.Successor != null && row.Verdict2 == null;
        var h = held.LastOrDefault(x => x.Key == row.ModId || x.Key.Equals(row.Folder, StringComparison.OrdinalIgnoreCase));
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
            else if (row.Verdict2 is "OLDER-VERSION") { row.Tier = "Q"; row.Why.Add($"the newest same-name file says {row.Successor?.Version}, older than the installed {row.Installed}: another file line, check by hand"); }
            else if (row.Verdict2 is "NOT-COMPARABLE") { row.Tier = "Q"; row.Why.Add($"versions not comparable ({row.Installed} vs {row.Successor?.Version}): check by hand"); }
            else if (row.Tier == "Q") row.Why.Add(row.Verdict == "NEWER-OTHER-FILE" ? "only differently named newer files: check by hand" : "installed file retired or gone and no successor by name: check by hand");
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
        if (hasDll) row.Why.Add("SKSE DLL in the folder: check the new DLL loads on this runtime");
        if (row.ChangelogFlags.Contains("removes files") || row.ChangelogFlags.Contains("install rule")) { tier = Math.Max(tier, 2); row.Why.Add("changelog: files removed / install rule"); }
        if (row.ChangelogFlags.Contains("new requirement") || row.ChangelogFlags.Contains("new game")) { tier = Math.Max(tier, 3); row.Why.Add("changelog: " + string.Join(", ", row.ChangelogFlags.Where(f => f is "new requirement" or "new game"))); }
        if (row.Why.Count == 0) row.Why.Add("no redo step, no risk words");
        row.Tier = tier.ToString(CultureInfo.InvariantCulture);
    }

    public static UpdatePlanReport Build(IReadOnlyList<InstalledMod> mods, IReadOnlyDictionary<string, LivePage> pages,
        Dictionary<string, List<(string Title, string Text)>> redo, List<Dictionary<string, string>> registry, IReadOnlyList<HeldItem> held,
        Func<string, bool> hasDll)
    {
        var r = new UpdatePlanReport { Taken = DateTime.Now.ToString("s"), Linked = mods.Count, Pages = pages.Count };
        foreach (var m in mods)
        {
            var row = Analyze(m, pages.GetValueOrDefault(m.ModId));
            if (row.Successor != null || row.Verdict is "FILE-GONE" or "OUTDATED" or "FILE-REMOVED" or "NEWER-OTHER-FILE")
                row.Redo = RedoFor(m.Folder, m.ModId, redo, registry);
            Tier(row, held, hasDll(m.Folder));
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
        return $"updates plan ({r.Taken}): {r.Linked} Nexus-linked mods, {r.Pages} pages - tier 1: {T("1")}, tier 2: {T("2")}, tier 3: {T("3")}, " +
               $"held: {T("H")}, by hand: {T("Q")}, page gone: {T("!")}; {r.Rows.Count(x => x.Verdict2 == "META-SAYS-UPDATED")} already updated (stale file id), " +
               $"{r.Rows.Count(x => x.Verdict2 == "SAME-VERSION")} re-uploads of the installed version";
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
