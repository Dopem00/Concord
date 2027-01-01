using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Mo2;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Deps;

/// <summary>One requirement from a Nexus page. Kind: required | optional (the notes make it conditional, recommended or one
/// of alternatives) | offsite (not a Nexus mod) | hub (a patch hub lists every mod it has a patch for) | leftout (its note
/// says it is for Skyrim VR, LE or an older game version, or named for credit only: listed, not counted as missing).
/// InstalledAs: what satisfies it here (a mod, "(by name)" for a fuzzy name match, the game folder, a system runtime, an MO2 tool).</summary>
public sealed record NexusRequirement(string ModId, string Name, string Notes, bool External, string? InstalledAs, string Kind = "required");

/// <summary>An installed file as Nexus lists it: category MAIN / UPDATE / OPTIONAL / MISCELLANEOUS (live),
/// OLD_VERSION / ARCHIVED (retired), REMOVED / DELETED; null when the page no longer lists it.</summary>
public sealed record NexusFile(string FileId, string? Name, string? Version, string? Category);

public sealed class NexusMod
{
    public string Mod { get; set; } = "";
    public string ModId { get; set; } = "";
    public string? InstalledVersion { get; set; }
    public string? PageName { get; set; }
    public string? PageVersion { get; set; }
    public string? UpdatedAt { get; set; }
    public string? Status { get; set; }
    public int Endorsements { get; set; }
    public int Downloads { get; set; }
    public List<NexusFile> Files { get; set; } = [];
    /// <summary>current | outdated (an installed file was retired) | pinned (retired, but another installed mod needs this
    /// version: PinnedBy) | removed (the author withdrew it) | gone (no longer listed) | unknown (no file id recorded) |
    /// page-missing (Nexus was asked and has no such page: hidden, deleted or not an SSE page) | not-asked (offline, and no
    /// saved answer about this page: nothing is known yet) | not-answered (Nexus was asked about this page and answered with
    /// an error: nothing is known yet, the next run asks again).</summary>
    public string Verdict { get; set; } = "unknown";
    /// <summary>The newest live file with the installed file's name (version suffix ignored), when the verdict is outdated.</summary>
    public string? Newest { get; set; }
    /// <summary>MO2's recorded file id names another version than the installed one (a stale record after a manual update).</summary>
    public string? FileIdMismatch { get; set; }
    /// <summary>The mismatch is harmless: the installed version is a live file's version (updated by hand).</summary>
    public bool UpdatedByHand { get; set; }
    /// <summary>Why a retired file stays: the installed mod whose requirement names this version ("X [id] needs v1.4.0").</summary>
    public string? PinnedBy { get; set; }
    public List<NexusRequirement> Requirements { get; set; } = [];
}

public sealed class NexusReport
{
    public string Taken { get; set; } = "";
    public int Linked { get; set; }
    public List<NexusMod> Mods { get; set; } = [];
    public List<string> Problems { get; set; } = [];
    /// <summary>Nexus was not asked (CONCORD_OFFLINE=1 or --offline): the cached answers were used however old (Taken is
    /// their date, empty when there are none).</summary>
    public bool Offline { get; set; }
    /// <summary>Linked pages with no cached answer that were not asked because of Offline (mods added since).</summary>
    public int NotAsked { get; set; }
    /// <summary>The Internet switch went to Never during the run (Offline is then true too): the answers that had come are
    /// used, NotAsked counts the pages without a whole answer.</summary>
    public bool Stopped { get; set; }
    /// <summary>When Nexus was asked last and did not answer; null once it did (the facts, if any, are Taken's).</summary>
    public string? NoAnswer { get; set; }
}

/// <summary>Nexus facts per installed mod (S1 health, S4 maintenance, S12 updates), all code, through houseCARL's keyless
/// read-only Nexus GraphQL tool (no browser, no API key; houseCARL reads no load order for it, so it runs whatever profile
/// MO2 has selected). Per mod linked in meta.ini: the page's status, last update, endorsements, its Nexus requirements
/// (installed or not), and the verdict on the exact file MO2 recorded (still live, retired, withdrawn). Results are cached
/// for a day (cache\nexus.json): Nexus is asked at a human pace, not on every run.</summary>
public static class NexusFacts
{
    private const int InfoBatch = 20, FileBatch = 6;
    public static readonly TimeSpan CacheFor = TimeSpan.FromHours(24);

    /// <summary>Nexus was asked and did not answer: the facts of the last run stay, and the report says so (Home reads it;
    /// firstday023 F6: nothing was written, so nobody was told).</summary>
    public static void NoteNoAnswer(string file)
    {
        try
        {
            var r = Json.Read<NexusReport>(file) ?? new NexusReport();
            r.NoAnswer = DateTime.Now.ToString("s");
            Json.Write(file, r);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
    }

    /// <summary>The error is a silent Nexus (or houseCARL waiting for it), not a full disk, a stop or a houseCARL that does
    /// not start.</summary>
    public static bool NoAnswerIn(Exception e) => e switch
    {
        HouseCarlFailedException h => h.Looks > 0,
        HttpRequestException or HttpIOException or TimeoutException => true,
        InvalidOperationException { InnerException: HouseCarlFailedException h } => h.Looks > 0,
        InvalidOperationException => e.Message.StartsWith("Nexus did not answer", StringComparison.Ordinal) ||
                                     e.Message.StartsWith("houseCARL housecarl_nexus_graphql failed:", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>state\nexus.json; null when it only says that Nexus did not answer and holds no facts.</summary>
    public static NexusReport? Read(string stateDir) =>
        Json.Read<NexusReport>(Path.Combine(stateDir, "nexus.json")) is { } r && (r.NoAnswer == null || r.Taken != "") ? r : null;

    public static NexusReport Collect(Workspace ws, Instance inst, InventorySnapshot inv, bool refresh, RunLog log)
    {
        var cacheFile = Path.Combine(ws.CacheDir, "nexus.json");
        List<(string Mod, ModMeta Meta)> linked;
        using (var meter = log.Part("reading the mods' Nexus ids (meta.ini)", inv.ModsByName.Count, "mods"))
            linked = inv.ModsByName.Keys.Select(m => { var meta = ModMeta.Read(Path.Combine(inst.ModsDir, m)); meter.Tick(); return (Mod: m, Meta: meta); })
                .Where(x => x.Meta.ModId != null && int.TryParse(x.Meta.ModId, out var id) && id > 0 &&
                            (x.Meta.GameName == null || x.Meta.GameName.Equals("SkyrimSE", StringComparison.OrdinalIgnoreCase) ||
                             x.Meta.GameName.Equals("SkyrimVR", StringComparison.OrdinalIgnoreCase) ||
                             x.Meta.GameName.Equals("skyrimspecialedition", StringComparison.OrdinalIgnoreCase)))
                .ToList();
        // Nexus's raw answers are cached a day; what they mean for this list (installed, missing, stale) is worked out
        // on every run, so an install or a change in MO2 shows at once. Only pages not asked yet go to Nexus.
        // offline (M17): the cache however old, its date kept, nothing asked and nothing written back
        var offline = Offline.On;
        var raw = offline ? Json.Read<NexusRaw>(cacheFile) ?? new NexusRaw { Taken = "" }
            : (refresh ? null : Json.Read<NexusRaw>(cacheFile)) is { } c && DateTime.TryParse(c.Taken, out var t) && DateTime.Now - t < CacheFor
            ? c : new NexusRaw { Taken = DateTime.Now.ToString("s") };

        var ids = linked.Select(x => x.Meta.ModId!).Distinct().ToList();
        var askInfo = ids.Where(id => !raw.Info.ContainsKey(id) && !raw.NotFound.Contains(id)).ToList();
        var askFiles = ids.Where(id => !raw.Files.ContainsKey(id) && !raw.NotFound.Contains(id) && !raw.LongFileLists.Contains(id)).ToList();
        var notAsked = 0;
        if (offline)
        {
            notAsked = askInfo.Union(askFiles).Count();
            log.Info($"Nexus not asked (offline): answers from {(raw.Taken.Length > 0 ? raw.Taken : "none yet")}" +
                     (notAsked > 0 ? $"; {notAsked} page(s) not looked up" : ""));
            (askInfo, askFiles) = ([], []);
        }
        else if (raw.Info.Count == 0) raw.Taken = DateTime.Now.ToString("s");
        if (!offline && askInfo.Count + askFiles.Count == 0) log.Info($"Nexus: answers from {raw.Taken} reused (younger than {CacheFor.TotalHours:0} h; --refresh asks again)");
        var problems = new List<string>();
        var failed = new HashSet<string>(); // the questions (m<id>, f<id>) Nexus answered with an error
        var stopped = false;
        var hc = new Asker();
        try
        {
            // each part counts its pages as the batches answer (RunLog.Meter): one line after a whole part left the window's
            // line unchanged for minutes (22 Dec)
            using (var meter = askInfo.Count > 0 ? log.Part("Nexus page facts", askInfo.Count, "pages") : null)
            {
            foreach (var batch in askInfo.Chunk(InfoBatch))
            {
                var q = new StringBuilder("query{");
                foreach (var id in batch)
                    q.Append($" m{id}: mod(modId:\"{id}\", gameId:\"1704\"){{ modId name version updatedAt status endorsements downloads " +
                             "modRequirements{ nexusRequirements{ nodes{ modId modName notes externalRequirement } } } }");
                q.Append(" }");
                // only a page Nexus says it does not have is "not found"; one it answered with an error is asked again next time
                foreach (var (alias, node) in Query(hc, q.ToString(), problems, failed))
                    if (node is JsonObject o) raw.Info[alias[1..]] = o;
                    else raw.NotFound.Add(alias[1..]);
                meter?.Tick(batch.Length);
            }
            if (askInfo.Count > 0) log.Info($"Nexus: page facts for {askInfo.Count(raw.Info.ContainsKey)}/{askInfo.Count} pages asked");
            }
            var fileAsk = askFiles.Where(id => !raw.NotFound.Contains(id)).ToList();
            using (var meter = fileAsk.Count > 0 ? log.Part("Nexus file lists", fileAsk.Count, "pages") : null)
            {
            foreach (var batch in fileAsk.Chunk(FileBatch))
            {
                var q = new StringBuilder("query{");
                foreach (var id in batch) q.Append($" f{id}: modFiles(modId: {id}, gameId: 1704){{ fileId name version category }}");
                q.Append(" }");
                foreach (var (alias, node) in Query(hc, q.ToString(), problems, failed))
                    if (node is JsonArray a) raw.Files[alias[1..]] = a;
                meter?.Tick(batch.Length);
            }
            if (askFiles.Count > 0) log.Info($"Nexus: file lists for {askFiles.Count(raw.Files.ContainsKey)}/{askFiles.Count} pages asked");
            }
            foreach (var id in askFiles.Where(id => !raw.Files.ContainsKey(id) && raw.Info.ContainsKey(id) && !failed.Contains("f" + id))) raw.LongFileLists.Add(id);
            // a file list too long for one answer (houseCARL caps it): houseCARL's file-level update check instead,
            // per exact set of installed files
            var capped = linked.Where(x => !raw.Files.ContainsKey(x.Meta.ModId!) && raw.Info.ContainsKey(x.Meta.ModId!) && (x.Meta.FileIds?.Count ?? 0) > 0)
                .Select(x => $"{x.Meta.ModId}#{string.Join("#", x.Meta.FileIds!)}").Distinct().Where(k => !offline && !raw.Checked.ContainsKey(k)).ToList();
            // houseCARL's file-level check has no keyless Nexus query behind it: without houseCARL these wait for it
            if (capped.Count > 0 && hc.Start() == null)
            {
                log.Info($"Nexus: {capped.Count} long file list(s) not checked file by file: houseCARL does that (recommended, not required)");
                capped = [];
            }
            using (var meter = capped.Count > 0 ? log.Part("Nexus file-level checks (long file lists)", capped.Count, "mods") : null)
            {
            foreach (var batch in capped.Chunk(20))
            {
                if (Offline.On) throw new WentOfflineException();
                var answer = ParseUpdateCheck(hc.HouseCarl!.CallTool("housecarl_nexus_check_updates",
                    new JsonObject { ["mods"] = string.Join(", ", batch) }, TimeSpan.FromMinutes(2)));
                foreach (var k in batch)
                    if (answer.TryGetValue(k.Split('#')[0], out var v)) raw.Checked[k] = v;
                meter!.Tick(batch.Length);
            }
            if (capped.Count > 0) log.Info($"Nexus: {capped.Count} long file lists checked file by file");
            }
        }
        catch (WentOfflineException)
        {
            // what came stays in the cache; the next run asks only for the rest
            (offline, stopped) = (true, true);
            notAsked = ids.Count(id => !raw.NotFound.Contains(id) && !(raw.Info.ContainsKey(id) && (raw.Files.ContainsKey(id) || raw.LongFileLists.Contains(id))));
            log.Info($"Nexus not asked any further: Internet was set to Never during this run; {notAsked} page(s) not fully looked up");
        }
        finally { hc.Dispose(); }
        if (hc.Asked && hc.HouseCarl == null) log.Info("Nexus: asked by Concord itself (houseCARL is not installed; it is recommended, not required)");
        raw.Problems = askInfo.Count + askFiles.Count > 0 ? problems : raw.Problems;
        var report = new NexusReport { Taken = raw.Taken, Linked = linked.Count, Problems = raw.Problems, Offline = offline, NotAsked = notAsked, Stopped = stopped };
        if (!offline || stopped) Json.Write(cacheFile, raw);
        var info = raw.Info;
        var files = raw.Files;

        // which Nexus mods are installed: by id, else by name (a manual or LoversLab install has no id in meta.ini)
        var installedById = linked.GroupBy(x => x.Meta.ModId!).ToDictionary(g => g.Key, g => g.First().Mod);
        var enabledMods = inv.ModsByName.Keys.ToList();
        var host = HostFacts.Read(inst, enabledMods);
        var skyUiVrMod = host.Vr ? enabledMods.FirstOrDefault(m =>
            File.Exists(Path.Combine(inst.ModsDir, m, "SkyUI_SE.esp")) ||
            File.Exists(Path.Combine(inst.ModsDir, m, "SKSE", "Plugins", "SkyUI-VR.dll"))) : null;
        var byName = inv.ModsByName.Keys.Select(m => (Mod: m, K: Key(m))).Where(x => x.K.Length >= 6).ToList();
        // the same mod under another name: equal, or one name inside the other with only edition words around it
        // ("RaceMenu" = "RaceMenu Anniversary Edition", "ConsoleUtilSSE" = "ConsoleUtilSSE NG"), never the asking mod itself
        string? ByName(string name, string asking)
        {
            var k = Key(System.Text.RegularExpressions.Regex.Replace(name, @"\(.*?\)|\[.*?\]|\s+v?\d+(?:\.\d+)+\s*$", ""));
            if (k.Length < 6) return null;
            var self = Key(asking);
            static bool Affix(string s) => System.Text.RegularExpressions.Regex.IsMatch(s,
                @"^(?:ng|sse|se|ae|anniversary|special|edition|plus|updated?|fixed|continued|revised|remastered|faster|skse(?:64)?|plugin|dll|the|v|\d)*$");
            static bool Around(string longer, string shorter)
            {
                var at = longer.IndexOf(shorter, StringComparison.Ordinal);
                return at >= 0 && Affix(longer[..at]) && Affix(longer[(at + shorter.Length)..]);
            }
            var hit = byName.Where(x => x.K != self && (x.K == k || Around(x.K, k) || Around(k, x.K)))
                .OrderBy(x => Math.Abs(x.K.Length - k.Length)).FirstOrDefault().Mod;
            return hit == null ? null : hit + " (by name)";
        }
        // a page that asks for a mod the list has a stand-in for (Community Shaders where Open Shaders is installed,
        // or on Skyrim VR, VR equivalents such as VR Address Library for Address Library)
        string? StandIn(string rid, string reqName)
        {
            if (host.Vr && skyUiVrMod != null && (rid == "12604" || Key(reqName) is "skyuivr" or "skyui")) return skyUiVrMod + " (VR equivalent)";
            if (host.Vr)
                foreach (var (id, name) in VrStandIns.GetValueOrDefault(rid) ?? [])
                    if (installedById.GetValueOrDefault(id) is { } by) return by + " (VR equivalent)";
                    else if (byName.FirstOrDefault(x => x.K.StartsWith(Key(name))).Mod is { } named) return named + " (VR equivalent)";
            foreach (var (id, name) in StandIns.GetValueOrDefault(rid) ?? [])
                if (installedById.GetValueOrDefault(id) is { } by) return by + " (stands in)";
                else if (byName.FirstOrDefault(x => x.K.StartsWith(Key(name))).Mod is { } named) return named + " (stands in)";
            return null;
        }
        var folders = linked.ToLookup(x => x.Meta.ModId!);
        foreach (var (mod, meta) in linked)
        {
            var m = new NexusMod { Mod = mod, ModId = meta.ModId!, InstalledVersion = meta.Version };
            if (info.TryGetValue(m.ModId, out var o))
            {
                m.PageName = Str(o, "name");
                m.PageVersion = Str(o, "version");
                m.UpdatedAt = Str(o, "updatedAt");
                m.Status = Str(o, "status");
                m.Endorsements = (int?)o["endorsements"]?.GetValue<long>() ?? 0;
                m.Downloads = (int?)o["downloads"]?.GetValue<long>() ?? 0;
                if (o["modRequirements"]?["nexusRequirements"]?["nodes"] is JsonArray reqs)
                {
                    var hub = IsHub(mod) || IsHub(m.PageName ?? "");
                    foreach (var r in reqs.OfType<JsonObject>())
                    {
                        var rid = Str(r, "modId") ?? "";
                        var name = System.Net.WebUtility.HtmlDecode(Str(r, "modName") ?? "?").Trim();
                        var notes = System.Net.WebUtility.HtmlDecode(Str(r, "notes") ?? "").Trim();
                        var leftOut = (host.Vr ? NotForVr(name, notes) : NotForSe(name, notes)) || host.OlderRuntimeOnly(rid, notes);
                        var external = r["externalRequirement"]?.GetValue<bool>() == true || rid is "" or "0";
                        var installed = installedById.GetValueOrDefault(rid) ?? host.Satisfies(name) ?? ByName(name, mod) ?? StandIn(rid, name);
                        var kind = leftOut ? "leftout" : hub ? "hub" : Optional(notes) ? "optional" : external && host.Satisfies(name) == null ? "offsite" : "required";
                        m.Requirements.Add(new NexusRequirement(rid, name, notes, external, installed, kind));
                    }
                    Sort(m);
                }
            }
            // offline and never asked about: that is no "not found" (review 22 Dec, S2)
            else m.Verdict = raw.NotFound.Contains(m.ModId) ? "page-missing" : offline ? "not-asked" : "not-answered";
            var known = files.TryGetValue(m.ModId, out var list) && (meta.FileIds?.Count ?? 0) > 0;
            var live = LiveFiles(list);
            if (known)
            {
                var all = list!.OfType<JsonObject>().Select(f => new NexusFile(Str(f, "fileId") ?? "", Str(f, "name"), Str(f, "version"), Str(f, "category"))).ToList();
                foreach (var fid in meta.FileIds!)
                    m.Files.Add(all.FirstOrDefault(f => f.FileId == fid) ?? new NexusFile(fid, null, null, null));
                m.Verdict = Verdict(m.Files);
                // 'concord updates' matches with the same rules (FileMatch): the installed variant, no sibling file
                var next = Next(live, m.Files, mod, folders[m.ModId].Where(x => x.Mod != mod).SelectMany(x => x.Meta.FileIds ?? []).Except(meta.FileIds).ToHashSet());
                if (next != null && meta.Version?.Any(char.IsDigit) == true && Update.UpdatePlan.SameVersion(next.Version, meta.Version)) m.Verdict = m.Verdict == "outdated" ? "current" : m.Verdict;
                else if (next != null && m.Verdict is "outdated" or "current")
                    (m.Verdict, m.Newest) = ("outdated", Named(next));
            }
            else if (raw.Checked.TryGetValue($"{m.ModId}#{string.Join("#", meta.FileIds ?? [])}", out var cv))
            {
                // the file categories decide when every file has one (a cache written before the header fix of 21 Oct
                // could hold a live MAIN file under "outdated")
                m.Verdict = cv.Files.Count > 0 && cv.Files.All(f => f.Category != null) ? Verdict(cv.Files) : cv.Verdict;
                m.Files = cv.Files;
                m.Newest = cv.Newest;
                known = true;
            }
            else if (failed.Contains("f" + m.ModId) && (meta.FileIds?.Count ?? 0) > 0) m.Verdict = "not-answered";
            if (known)
            {
                // MO2's record names another version than the one installed: the verdict is about the wrong file
                if (meta.Version != null && m.Files.Count == 1 && m.Files[0].Version is { } fv && !SameVersion(fv, meta.Version))
                {
                    m.FileIdMismatch = $"MO2 recorded file #{m.Files[0].FileId} (v{m.Files[0].Version}) but the mod is version {meta.Version}";
                    // updated by hand: the installed version is a live file's (or the page's) version, so it is current
                    var liveVersions = (known && list != null
                            ? list.OfType<JsonObject>().Where(f => Str(f, "category") is "MAIN" or "UPDATE" or "OPTIONAL" or "MISCELLANEOUS").Select(f => Str(f, "version"))
                            : [])
                        .Append(m.PageVersion)
                        .Append(m.Newest is { } nw && System.Text.RegularExpressions.Regex.Match(nw, @" v(\S+)") is { Success: true } nv ? nv.Groups[1].Value : null);
                    if (m.Verdict is "outdated" or "gone" && liveVersions.Any(v => SameNumericVersion(v, meta.Version)))
                    {
                        m.Verdict = "current";
                        m.Newest = null;
                        m.UpdatedByHand = true;
                    }
                }
            }
            // no usable file id: the file of the page with the installed version, where that is clear, and what follows it
            if (m.Verdict is "unknown" or "gone" && Update.FileMatch.Guess(live, meta.Version, mod, meta.InstallationFile, m.PageName) is { } guess &&
                Update.FileMatch.Successor(live, guess, mod) is { } after && Update.UpdatePlan.Compare(after.Version, meta.Version) > 0)
            {
                m.FileIdMismatch ??= $"MO2 has no usable file id; found by its version {meta.Version} ('{guess.Name}')";
                (m.Verdict, m.Newest) = ("outdated", Named(after));
            }
            // no file id, or one the page does not list (a hand-made id, a GitHub install): the installed version against
            // the page's live files before "unknown" / "gone"
            if (m.Verdict is "unknown" or "gone" && meta.Version != null && list != null &&
                list.OfType<JsonObject>().Where(f => Str(f, "category") is "MAIN" or "UPDATE" or "OPTIONAL" or "MISCELLANEOUS")
                    .Any(f => SameNumericVersion(Str(f, "version"), meta.Version)))
            {
                m.FileIdMismatch ??= m.Verdict == "gone" ? "MO2's file id is not on the page; the installed version is a live file's"
                    : "MO2 recorded no file id; the installed version is a live file's";
                m.Verdict = "current";
                m.UpdatedByHand = true;
            }
            // MO2 links this mod to another mod's page (meta.ini's mod id is wrong): no word of the mod's name is in the
            // page's name, so "gone" / "unknown" is about someone else's files (concordtest1218 #7)
            if (m.Verdict is "gone" or "unknown" && m.PageName is { Length: > 0 } pn && OtherPage(mod, pn))
                m.FileIdMismatch ??= $"MO2 links this mod to another page: page {m.ModId} is '{pn}' - fix the mod id in meta.ini (the verdict is about that page's files)";
            // a retired file whose only live successor is an OLDER version: no newer file exists
            if (m.Verdict == "outdated" && m.Newest is { } nw2 && meta.Version is { } iv &&
                System.Text.RegularExpressions.Regex.Match(nw2, @" v(\S+) \(file") is { Success: true } nm &&
                Numeric(nm.Groups[1].Value) is { } liveV && Numeric(iv) is { } instV && liveV < instV)
                m.Newest = $"none newer - the live file is the OLDER {nw2}";
            report.Mods.Add(m);
        }

        // a retired file another installed mod needs in this version (a DLL patch made for it) stays: the requirers' page
        // descriptions are read once (cached with the rest) and code finds "<name> v1.4.0" in them
        var needDesc = Requirers(report).Select(x => x.By.ModId).Distinct().Where(id => !offline && !raw.Descriptions.ContainsKey(id)).ToList();
        if (needDesc.Count > 0)
        {
            using var hd = new Asker();
            var dprob = new List<string>();
            using var meter = log.Part("Nexus page descriptions (version pins)", needDesc.Count, "pages");
            try
            {
                foreach (var batch in needDesc.Chunk(4))
                {
                    var q = new StringBuilder("query{");
                    foreach (var id in batch) q.Append($" d{id}: mod(modId:\"{id}\", gameId:\"1704\"){{ description }}");
                    q.Append(" }");
                    foreach (var (alias, node) in Query(hd, q.ToString(), dprob))
                        if (node is JsonObject o) raw.Descriptions[alias[1..]] = PlainText(Str(o, "description") ?? "");
                    foreach (var id in batch) raw.Descriptions.TryAdd(id, "");
                    meter.Tick(batch.Length);
                }
                log.Info($"Nexus: page descriptions of {needDesc.Count} mods that need a retired file read (version pins)");
            }
            catch (WentOfflineException)
            {
                (report.Offline, report.Stopped) = (true, true);
                log.Info("Nexus not asked any further: Internet was set to Never during this run; some page descriptions (version pins) are not read");
            }
            report.Problems.AddRange(dprob);
            Json.Write(cacheFile, raw);
        }
        ApplyPins(report, raw.Descriptions);
        return report;
    }

    private static string Named(Update.LiveFile f) => $"{f.Name} v{f.Version} (file #{f.FileId})";

    private static List<Update.LiveFile> LiveFiles(JsonArray? list) => (list ?? []).OfType<JsonObject>()
        .Select(f => new Update.LiveFile(long.TryParse(Str(f, "fileId"), out var id) ? id : 0, Str(f, "name") ?? "", Str(f, "version") ?? "", Str(f, "category") ?? "", 0)).ToList();

    /// <summary>The live file that follows one of the installed files; a retired file kept next to its own later version was
    /// replaced already.</summary>
    private static Update.LiveFile? Next(List<Update.LiveFile> page, List<NexusFile> installed, string folder, HashSet<string> elsewhere)
    {
        var held = page.Where(f => installed.Any(i => i.FileId == f.FileId.ToString())).ToList();
        var last = held.MaxBy(f => f.FileId);
        return held.Where(i => !(Update.UpdatePlan.Dead.Contains(i.Category) &&
                held.Any(k => k.FileId != i.FileId && Update.UpdatePlan.Live.Contains(k.Category) && Update.FileMatch.SameFile(k.Name, i.Name))))
            .Select(i => Update.FileMatch.Successor(page, i, folder, last, elsewhere)).OfType<Update.LiveFile>()
            .OrderByDescending(f => f.Category == "MAIN").ThenByDescending(f => f.FileId).FirstOrDefault();
    }

    /// <summary>Requirements another mod meets: the page's mod id -> the mods that stand in for it (id, folder name).</summary>
    private static readonly Dictionary<string, (string Id, string Name)[]> StandIns = new()
    {
        ["86492"] = [("180419", "Open Shaders")],                     // Community Shaders
        ["33746"] = [("92109", "Open Animation Replacer")],           // Dynamic Animation Replacer: OAR reads its folders
        ["60033"] = [("133232", "Pandora Behaviour Engine")],         // Nemesis
        ["3038"] = [("133232", "Pandora Behaviour Engine"), ("60033", "Nemesis")],   // FNIS
        ["29023"] = [("30174", "CBBE 3BA")],                          // CBBE SMP (3BBB), the older 3BA
        ["30872"] = [("57339", "Faster HDT-SMP")],                    // HDT-SMP
        ["18045"] = [("64442", "Heels Fix")],                         // RaceMenu High Heels
        ["64442"] = [("18045", "Heels Fix NG")],
        ["51084"] = [("77016", "OBody Next Generation")],             // OBody
    };

    /// <summary>Skyrim VR equivalents for common SE/AE Nexus requirements (used only on Skyrim VR instances).</summary>
    private static readonly Dictionary<string, (string Id, string Name)[]> VrStandIns = new()
    {
        ["32444"] = [("58101", "VR Address Library")],                // Address Library for SKSE Plugins
        ["17230"] = [("62089", "Engine Fixes VR")],                   // SSE Engine Fixes
        ["36869"] = [("59121", "Spell Perk Item Distributor")],       // SPID -> SPID VR
        ["60805"] = [("61734", "Base Object Swapper VR")],            // Base Object Swapper
        ["43532"] = [("107053", "Poached Bugs VR")],                  // Scrambled Bugs -> Poached Bugs VR
        ["22854"] = [("58296", "Papyrus Extender VR")],               // powerofthree's Papyrus Extender
        ["51073"] = [("59510", "powerofthree's Tweaks VR")],          // powerofthree's Tweaks
        ["24858"] = [("47189", "ConsoleUtilVR")],                     // ConsoleUtilSSE -> ConsoleUtilVR
        ["106441"] = [("106712", "Skyrim VR ESL Support")],           // Backported Extended ESL Support
        ["12604"] = [("91535", "SkyUI VR")],                          // SkyUI -> SkyUI VR
    };

    // body replacers: a page that lists two of them wants one
    private static readonly HashSet<string> Bodies = ["30174", "198", "31126", "62052", "1699", "29023"];

    private static bool Hard(string notes) => System.Text.RegularExpressions.Regex.IsMatch(notes, @"(?i)(?<!\b(?:not|no|n't|isnt)\b.{0,12})\b(?:hard[ -]?req\w*|mandatory)\b|^\W*required\W*$");

    /// <summary>What the requirements say together: one of two body replacers, and a page that lists every mod it has a patch
    /// or a texture for (eight or more, most of them not here) as requirements.</summary>
    private static void Sort(NexusMod m)
    {
        var open = m.Requirements.Where(q => q.Kind == "required" && q.InstalledAs == null).ToList();
        var body = m.Requirements.Any(q => Bodies.Contains(q.ModId) && q.InstalledAs != null);
        var asked = m.Requirements.Count(q => q.Kind is "required" or "optional");
        var hub = open.Count >= 8 && open.Count * 2 >= asked ||
            asked >= 4 && open.Count * 2 >= asked && System.Text.RegularExpressions.Regex.IsMatch($"{m.Mod} {m.PageName}", @"(?i)\bpatches\b");
        for (var i = 0; i < m.Requirements.Count; i++)
        {
            var q = m.Requirements[i];
            if (q.Kind != "required" || q.InstalledAs != null) continue;
            if (body && Bodies.Contains(q.ModId)) m.Requirements[i] = q with { Kind = "optional" };
            else if (hub && !Hard(q.Notes)) m.Requirements[i] = q with { Kind = "hub" };
        }
    }

    /// <summary>Category verdict on the installed files: removed before outdated before gone, else current.</summary>
    public static string Verdict(IEnumerable<NexusFile> files)
    {
        var cats = files.Select(f => f.Category).ToList();
        return cats.Any(c => c is "REMOVED" or "DELETED") ? "removed"
            : cats.Any(c => c is "OLD_VERSION" or "ARCHIVED") ? "outdated"
            : cats.Any(c => c == null) ? "gone"
            : "current";
    }

    /// <summary>Installed mods that require an outdated one, with the requirement.</summary>
    private static IEnumerable<(NexusMod Old, NexusMod By, NexusRequirement Req)> Requirers(NexusReport r) =>
        from old in r.Mods where old.Verdict == "outdated" && old.InstalledVersion != null
        from needer in r.Mods where needer != old
        from q in needer.Requirements where q.ModId == old.ModId
        select (old, needer, q);

    /// <summary>Marks an outdated mod "pinned" when an installed mod that requires it names exactly the installed version
    /// next to its name, in the requirement's notes or its page description ("The Dragonborn's Bestiary 1.4.0",
    /// "... v1.4.0"). A requirement naming another version pins nothing.</summary>
    public static void ApplyPins(NexusReport r, IReadOnlyDictionary<string, string> descriptions)
    {
        foreach (var (old, by, q) in Requirers(r).ToList())
        {
            if (old.Verdict != "outdated") continue;
            var text = Apos(q.Notes + "\n" + descriptions.GetValueOrDefault(by.ModId, ""));
            foreach (var name in new[] { q.Name, old.PageName, old.Mod }.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct())
            {
                var rx = new System.Text.RegularExpressions.Regex(
                    System.Text.RegularExpressions.Regex.Escape(Apos(name!)) + @"\s*,?\s*(?:v\.?\s*|version\s+)?(\d+(?:\.\d+)+)\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var hit = rx.Matches(text).Select(x => x.Groups[1].Value).FirstOrDefault(v => SameNumericVersion(v, old.InstalledVersion));
                if (hit == null) continue;
                old.Verdict = "pinned";
                old.PinnedBy = $"{by.Mod} [{by.ModId}] needs v{hit}";
                break;
            }
        }
    }

    private static string Apos(string s) => s.Replace('’', '\'').Replace('‘', '\'');

    /// <summary>A Nexus description (BBCode + HTML) as plain text: tags dropped, entities decoded.</summary>
    public static string PlainText(string bb)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(bb, @"<br\s*/?>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        t = System.Text.RegularExpressions.Regex.Replace(t, @"\[/?[a-z*]+(?:=[^\]]*)?\]|<[^>]+>", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return System.Net.WebUtility.HtmlDecode(t);
    }

    /// <summary>houseCARL answers a query naming one page Nexus does not know with an error for the whole query (18 Dec,
    /// a 4,000-mod list: no Nexus facts at all). That text is the answer, so it takes Query's split like any other
    /// non-JSON answer and the other pages still come back; any other failure still throws.</summary>
    public static string Answer(Func<string> call)
    {
        try { return call(); }
        catch (InvalidOperationException e) when (e.Message.Contains("Mod not found")) { return e.Message; }
    }

    /// <summary>Concord's own keyless POST to Nexus's GraphQL (the update plan's): the asker when houseCARL is not
    /// installed (houseCARL is recommended, not required; the user 21 Dec). Tests put a fake here.</summary>
    public static Func<string, string?> Direct { get; set; } = NexusLive.Http;

    /// <summary>The pause between two of Concord's own requests (the update plan's pace). Tests set it to zero.</summary>
    public static TimeSpan DirectGap { get; set; } = TimeSpan.FromMilliseconds(700);

    /// <summary>Internet = Never now: asked again before every question, so the batches still to come stop.</summary>
    private sealed class WentOfflineException : Exception;

    /// <summary>Who asks Nexus: houseCARL's keyless GraphQL tool when houseCARL is there (started at the first question),
    /// else Concord's own request to the same endpoint. A houseCARL pinned with CONCORD_HOUSECARL that names no file is
    /// still an error, as before.</summary>
    private sealed class Asker : IDisposable
    {
        private bool _started, _direct;
        private DateTime _last;
        public HouseCarlClient? HouseCarl { get; private set; }

        /// <summary>houseCARL, started once; null when it is not installed or does not start (then Concord asks Nexus itself).</summary>
        public HouseCarlClient? Start()
        {
            if (_started) return HouseCarl;
            _started = true;
            // switched off by the user, or not there, or it does not start on this PC: Concord asks Nexus itself
            var found = HouseCarlClient.Locate();
            _direct = found.Where == HouseCarlClient.SwitchedOff || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CONCORD_HOUSECARL")) &&
                      (found.Path is not { } exe || !Setup.ToolStarted.Check(Setup.ToolFinder.Get("housecarl"), exe).Ok);
            if (!_direct) HouseCarl = HouseCarlClient.Start(profileIndependent: true);
            return HouseCarl;
        }

        public bool Asked { get; private set; }

        public string GraphQl(string query)
        {
            if (Offline.On) throw new WentOfflineException();
            Asked = true;
            if (!_direct && Start() is { } hc) return hc.CallTool("housecarl_nexus_graphql", new JsonObject { ["query"] = query }, TimeSpan.FromMinutes(2));
            var wait = _last + DirectGap - DateTime.Now;
            if (wait > TimeSpan.Zero) Thread.Sleep(wait);
            var text = Direct(query);
            _last = DateTime.Now;
            if (text == null && Offline.On) throw new WentOfflineException();
            if (text == null) throw new InvalidOperationException("Nexus did not answer (Concord's own request, four tries)");
            return DirectAnswer(text);
        }

        public void Dispose() => HouseCarl?.Dispose();
    }

    /// <summary>Nexus's own answer in the shape Query reads houseCARL's: the data object; a query whose data is null
    /// (one unknown page nulls the whole batch) becomes its error text, which Query splits like houseCARL's.</summary>
    public static string DirectAnswer(string text)
    {
        JsonObject? root = null;
        try { root = JsonNode.Parse(text) as JsonObject; }
        catch (System.Text.Json.JsonException) { }
        var errors = (root?["errors"] as JsonArray)?.Select(e => e?["message"]?.GetValue<string>()).Where(m => m != null).ToList();
        // a part Nexus left empty beside an error that is not "not found" is no answer: the whole text goes back as the
        // error, and Query asks in halves
        if (root?["data"] is JsonObject data && !(errors is { Count: > 0 } && data.Any(p => p.Value == null) && !errors.Any(m => m!.Contains("not found", StringComparison.OrdinalIgnoreCase))))
            return data.ToJsonString();
        return errors is { Count: > 0 } ? string.Join("; ", errors) : text;
    }

    /// <summary>One GraphQL call; a result houseCARL cut at its size cap is retried as smaller queries. A question Nexus
    /// answers with "Mod not found" comes back with no node; one it answers with another error goes into
    /// <paramref name="failed"/> (its alias) and <paramref name="problems"/>.</summary>
    private static IEnumerable<(string Alias, JsonNode? Node)> Query(Asker hc, string query, List<string> problems, HashSet<string>? failed = null)
    {
        var text = Answer(() => hc.GraphQl(query));
        JsonObject? root = null;
        try { root = JsonNode.Parse(text) as JsonObject; }
        catch (System.Text.Json.JsonException) { }
        if (root == null)
        {
            // cut at the cap, or an error text: split the query's fields in two and ask again
            var fields = SplitFields(query);
            if (fields.Count > 1)
            {
                var half = fields.Count / 2;
                foreach (var part in new[] { fields.Take(half), fields.Skip(half) })
                    foreach (var r in Query(hc, "query{" + string.Concat(part) + " }", problems, failed)) yield return r;
                yield break;
            }
            // one field left: a page Nexus does not know is "page not found" (reported per mod), a single answer cut at
            // houseCARL's cap is a long file list (checked file by file afterwards); anything else is a problem
            var asked = fields.Count == 1 ? fields[0].Split(':')[0].Trim() : null;
            if (text.Contains("Mod not found"))
            {
                if (asked != null) yield return (asked, null);
                yield break;
            }
            if (text.TrimStart().StartsWith('{')) yield break;
            if (asked != null) failed?.Add(asked);
            problems.Add("Nexus query not answered: " + (text.Length > 200 ? text[..200] : text));
            yield break;
        }
        var data = root["data"] as JsonObject ?? root;
        foreach (var (k, v) in data) yield return (k, v);
    }

    /// <summary>Nexus's answers as they came (cache\nexus.json): page facts and file lists per mod id, file-level checks
    /// per "id#fileid#..." for pages whose file list is too long, ids Nexus does not know.</summary>
    public sealed class NexusRaw
    {
        public string Taken { get; set; } = "";
        public Dictionary<string, JsonObject> Info { get; set; } = [];
        public Dictionary<string, JsonArray> Files { get; set; } = [];
        public Dictionary<string, Checked> Checked { get; set; } = [];
        public HashSet<string> NotFound { get; set; } = [];
        /// <summary>Pages whose file list is longer than one houseCARL answer: checked file by file.</summary>
        public HashSet<string> LongFileLists { get; set; } = [];
        /// <summary>Page descriptions (plain text) of mods that require a retired file: the version pins.</summary>
        public Dictionary<string, string> Descriptions { get; set; } = [];
        public List<string> Problems { get; set; } = [];
    }

    public sealed record Checked(string Verdict, List<NexusFile> Files, string? Newest);

    /// <summary>houseCARL's housecarl_nexus_check_updates text, per mod: the section header gives the verdict
    /// ("OUTDATED — ..."), "[id] name" opens a mod, "· file #id 'name' vX [CATEGORY]" lists its files.</summary>
    public static Dictionary<string, Checked> ParseUpdateCheck(string text)
    {
        var d = new Dictionary<string, Checked>();
        string? verdict = null, id = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            // every section header, in any case ("OUTDATED — ...", "current — ..."): a header the switch does not know
            // (no-fileid, latest-only) ends the section, so its mods never take the previous section's verdict
            var head = System.Text.RegularExpressions.Regex.Match(line, @"^([A-Za-z][A-Za-z-]*) —");
            if (head.Success)
            {
                verdict = head.Groups[1].Value.ToUpperInvariant() switch
                {
                    "FILE-REMOVED" => "removed", "OUTDATED" => "outdated", "FILE-GONE" => "gone", "CURRENT" => "current",
                    "NOT-FOUND" => "page-missing", _ => null,
                };
                id = null;
                continue;
            }
            var mod = System.Text.RegularExpressions.Regex.Match(line, @"^\s+\[(\d+)\]");
            if (mod.Success && verdict != null)
            {
                id = mod.Groups[1].Value;
                d[id] = new Checked(verdict, [], null);
                continue;
            }
            var file = System.Text.RegularExpressions.Regex.Match(line, @"·\s*file #(\d+) '(.*?)' v(\S+) \[(\w+)\]");
            if (file.Success && id != null && d.TryGetValue(id, out var c))
            {
                c.Files.Add(new NexusFile(file.Groups[1].Value, file.Groups[2].Value, file.Groups[3].Value, file.Groups[4].Value));
                var newest = System.Text.RegularExpressions.Regex.Match(line, @"newest '(.*?)' v(\S+)");
                if (newest.Success) d[id] = c with { Newest = $"{newest.Groups[1].Value} v{newest.Groups[2].Value}" };
            }
        }
        return d;
    }

    /// <summary>The top-level aliased fields of a query built above ("m123: mod(...){...}").</summary>
    private static List<string> SplitFields(string query)
    {
        var body = query.Trim();
        if (body.StartsWith("query{")) body = body[6..^1];
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (var i = 0; i < body.Length; i++)
        {
            if (body[i] == '{') depth++;
            else if (body[i] == '}' && --depth == 0)
            {
                parts.Add(body[start..(i + 1)]);
                start = i + 1;
            }
        }
        return parts;
    }

    /// <summary>Notes that make a requirement optional, recommended, conditional or one of alternatives ("Choose this or
    /// FLICK", "Only required for Physics Addon", "Needed if you also use ...", "Install only one body replacer").</summary>
    public static bool Optional(string notes) => !Hard(notes) &&
        System.Text.RegularExpressions.Regex.IsMatch(notes,
            @"(?i)\b(optional|option\b|recommend\w*|choose|either|alternative|or\b(?! (?:newer|later|higher|above|greater|up)\b)|only (?:if|for|when|one)|only required|if (?:you|using)|when using|" +
            @"needed if|required if|not (?:a )?(?:hard )?requirement|not required|soft requirement|combo|for the .* version|for more|see .* (?:page|below|details)|" +
            @"\bpatch(?:es)?\b|soft req\w*|\b(?:not|no|n't|isnt)\b.{0,12}\b(?:hard[ -]?req\w*|mandatory)|(?:optimi[sz]ed|fixed) .{0,24}mesh|screen ?shots?|author'?s pick|\bsupport(?:s|ed)?\b|\blods?\b|original mod|not necessary|nice to have|for .{1,40} (?:users?|versions?)\b|" +
            @"for (?:info|credit)|not needed|no longer needed|for (?:the )?credits?)");

    /// <summary>A mod that is a patch hub or patch collection: its page lists every mod it has a patch for as a requirement.</summary>
    private static bool IsHub(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)\bpatch(?:es)?\s*(?:hub|collection|compendium|central)\b|\bpatch hub\b");

    /// <summary>A Nexus page that is clearly another mod's: no word of 4+ letters of the MO2 mod's name is in the page's
    /// name, nor the other way round (version numbers and short words do not count).</summary>
    public static bool OtherPage(string mod, string page)
    {
        static HashSet<string> Words(string s) => System.Text.RegularExpressions.Regex.Matches(s.ToLowerInvariant(), "[a-z]{4,}")
            .Select(m => m.Value).Where(w => w is not ("skyrim" or "patch" or "mod" or "edition" or "special" or "version" or "fixed" or "main")).ToHashSet();
        var a = Words(mod);
        var b = Words(page);
        return a.Count > 0 && b.Count > 0 && !a.Overlaps(b) && !Key(page).Contains(Key(mod)) && !Key(mod).Contains(Key(page));
    }

    private static string Key(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>What the machine and the MO2 instance provide outside the mod list: the game runtime, SKSE, the VC++ and
    /// .NET Desktop runtimes, ENB, and MO2's own tools (its executables list) - so requirements on them are checked by code.</summary>
    private sealed class HostFacts
    {
        public Version? Runtime;
        public string? Skse;   // where it is: "game folder", "Root folder of the mod X"
        public bool Vr, VcRedist, DotnetDesktop, Enb;
        public List<(string Title, string Key)> Tools = [];

        public static HostFacts Read(Instance inst, IReadOnlyList<string>? enabledMods = null)
        {
            var h = new HostFacts();
            var seExe = Path.Combine(inst.GamePath, "SkyrimSE.exe");
            var vrExe = Path.Combine(inst.GamePath, "SkyrimVR.exe");
            h.Vr = inst.IsVr;
            var exe = h.Vr ? vrExe : seExe;
            if (File.Exists(exe) && System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion?.Replace(", ", ".") is { } fv &&
                Version.TryParse(fv, out var rv)) h.Runtime = rv;
            var loader = h.Vr ? "sksevr_loader.exe" : "skse64_loader.exe";
            h.Skse = File.Exists(Path.Combine(inst.GamePath, loader)) ? "game folder"
                : (enabledMods ?? []).FirstOrDefault(m => File.Exists(Path.Combine(inst.ModsDir, m, "Root", loader))) is { } boot ? $"Root folder of the mod {boot}" : null;
            h.Enb = File.Exists(Path.Combine(inst.GamePath, "enbseries.ini")) || File.Exists(Path.Combine(inst.GamePath, "enblocal.ini"));
            if (OperatingSystem.IsWindows())
                foreach (var key in new[] { @"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64", @"SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\x64" })
                    if (Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key)?.GetValue("Installed") is int i && i == 1) h.VcRedist = true;
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var desktop = Path.Combine(pf, "dotnet", "shared", "Microsoft.WindowsDesktop.App");
            h.DotnetDesktop = Directory.Exists(desktop) && Directory.EnumerateDirectories(desktop).Any();
            var ini = Path.Combine(inst.Path, "ModOrganizer.ini");
            if (File.Exists(ini))
                foreach (var line in File.ReadLines(ini))
                {
                    var mt = System.Text.RegularExpressions.Regex.Match(line, @"^\d+\\(title|binary)=(.+)$");
                    if (!mt.Success) continue;
                    var v = mt.Groups[1].Value == "binary" ? Path.GetFileNameWithoutExtension(mt.Groups[2].Value.Trim()) : mt.Groups[2].Value.Trim();
                    if (Key(v).Length >= 6) h.Tools.Add((v, Key(v)));
                }
            h.Tools.Add(("Mod Organizer 2", "modorganizer"));
            return h;
        }

        /// <summary>A requirement for the runtimes before 1.6.1130 (Backported Extended ESL Support, notes that say 1.5.97 and no
        /// newer version, or "below 1.6.1130") on a game that is 1.6.1130 or newer.</summary>
        public bool OlderRuntimeOnly(string modId, string notes) =>
            Runtime != null && Runtime >= new Version(1, 6, 1130) && (modId == "106441" || OnlyOlder(notes));

        public string? Satisfies(string name)
        {
            if ((Vr || !System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)^\s*SKSE(64)?\s*VR\b")) &&
                System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)^\s*(SKSE(64|VR)?(\s*(SE|AE|SSE|VR))?(\s*\(.*\))?|Skyrim Script Extender\b.*)\s*$"))
                return Skse is { } at ? $"{(Vr ? "SKSEVR" : "SKSE")} ({at})" : null;
            if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)visual c\+\+|c\+\+ redist|vc\+\+|vcredist"))
                return VcRedist ? "Visual C++ 2015-2022 x64 runtime (installed)" : null;
            if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)\.net (desktop )?runtime|\.net framework"))
                return DotnetDesktop ? ".NET Desktop Runtime (installed)" : null;
            if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)^\s*ENB(Series)?\b"))
                return Enb ? "ENB (game folder)" : null;
            var k = Key(System.Text.RegularExpressions.Regex.Replace(name, @"\(.*?\)|\[.*?\]|(?<=^DynDOLOD) 3( Alpha)?$", ""));
            if (k.Length < 6) return null;
            var tool = Tools.FirstOrDefault(t => t.Key.Length >= 6 && (t.Key.Contains(k) || k.Contains(t.Key)));
            return tool.Title != null ? $"{tool.Title} (MO2 tool)" : null;
        }
    }

    private static string? Str(JsonObject o, string k) => o[k] switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v => v.ToString(),
        _ => null,
    };

    /// <summary>A file name without its version suffix ("BodyInFirstPersonAndBodyInThirdPersonAIO V1.15.2" -> "...AIO").</summary>
    private static string Stem(string? name) =>
        System.Text.RegularExpressions.Regex.Replace(name ?? "", @"(?i)[\s_-]*v?\d+(?:[.,]\d+)*[a-z]?\s*$", "").Trim().ToLowerInvariant();

    /// <summary>Two version strings name the same version once MO2's padding is undone: a leading f / d / v letter dropped
    /// ("f1.00"), the numbers compared without trailing zeros ("4.3.9.0c" = "4.3.9c"), the suffix compared as text.</summary>
    public static bool SameVersion(string a, string b)
    {
        static (List<long> Nums, string Suffix) Split(string v)
        {
            var s = v.Trim().ToLowerInvariant();
            if (s.Length > 1 && s[0] is 'f' or 'd' or 'v' && char.IsDigit(s[1])) s = s[1..];
            var m = System.Text.RegularExpressions.Regex.Match(s, @"^(\d{1,9}(?:\.\d{1,9})*)(.*)$");
            if (!m.Success) return ([], s);
            var nums = m.Groups[1].Value.Split('.').Select(long.Parse).ToList();
            while (nums.Count > 1 && nums[^1] == 0) nums.RemoveAt(nums.Count - 1);
            return (nums, new string(m.Groups[2].Value.Where(char.IsLetterOrDigit).ToArray()));
        }
        var (x, xs) = Split(a);
        var (y, ys) = Split(b);
        // a version that is not a number ("X.X", "VanillaDLCModesty") says nothing about the file
        if (x.Count == 0 || y.Count == 0) return true;
        // MO2 drops or mangles suffixes when it parses a version ("1.1.3HF1" -> 1.1.3.0, "5.0.0-beta" -> 5.0.0.0b-)
        return x.SequenceEqual(y) && (xs.Length == 0 || ys.Length == 0 || xs.StartsWith(ys) || ys.StartsWith(xs));
    }

    /// <summary>The leading number of a version ("v2.0.1b" -> 2.0.1) to tell older from newer; null when it has none.</summary>
    private static Version? Numeric(string v)
    {
        var m = System.Text.RegularExpressions.Regex.Match(v.Trim(), @"^[fdvFDV]?(\d{1,9}(?:\.\d{1,9}){0,3})");
        if (!m.Success) return null;
        var parts = m.Groups[1].Value.Split('.').Select(int.Parse).ToList();
        while (parts.Count < 2) parts.Add(0);
        return parts.Count switch { 2 => new Version(parts[0], parts[1]), 3 => new Version(parts[0], parts[1], parts[2]), _ => new Version(parts[0], parts[1], parts[2], parts[3]) };
    }

    /// <summary>SameVersion for two versions that both start with a number (a missing or worded version matches nothing).</summary>
    private static bool SameNumericVersion(string? a, string? b) =>
        a != null && b != null && System.Text.RegularExpressions.Regex.IsMatch(a.Trim(), @"^[fdvFDV]?\d") &&
        System.Text.RegularExpressions.Regex.IsMatch(b.Trim(), @"^[fdvFDV]?\d") && SameVersion(a, b);

    private static bool Says(string text, string pattern) => System.Text.RegularExpressions.Regex.IsMatch(text, "(?i)" + pattern);

    // a note that names VR beside SE or AE, or says what is NOT for VR, is a requirement here
    private const string ThisGame = @"\b(?:SSE|SE|AE|SKSE64|special edition|anniversary|supports|formerly)\b", Not = @"\bnot\b|n't\b",
        OtherGame = @"(?:the )?(?:skyrim )?(?:VR|LE|oldrim|legendary edition)", ForA = @"(?:for|on|in|with|if (?:you |you'?re |are |use |using |play |playing |on )+)";

    /// <summary>A requirement that is no requirement on Skyrim SE: a VR / LE-only one, or one kept "for credit". The whole
    /// note has to say so: "Required for AE and VR" is one.</summary>
    internal static bool NotForSe(string name, string notes) =>
        Says(notes, @"no files needed|\bcredits? only\b|\b(?:just|only) for (?:info|credits?)\b|^\W*(?:here )?for (?:info|credits?)\b") ||
        Says(name, @"\bVR\b|SKSEVR|\boldrim\b") && !Says(name, ThisGame) ||
        !Says(notes, Not) && !Says(notes, ThisGame) &&
        (Says(notes, @"\b(?:VR|LE|oldrim|legendary edition)[ -]only\b") ||
         Says(notes, $@"\bonly (?:needed |required |necessary )?{ForA} ?{OtherGame}\b") ||
         Says(notes, $@"^\W*(?:(?:only|needed|required|requirement|optional|hard)\W+)*(?:{ForA} ?)?{OtherGame}(?: (?:users?|players?|version))*(?: v?[\d.]+ ?\+?)?\W*$"));

    private const string VrGame = @"\b(?:VR|SKSEVR|skyrim ?vr|supports|formerly)\b",
        FlatGame = @"(?:the )?(?:skyrim )?(?:SSE|SE|AE|SE/AE|AE/SE|SSE/AE|special edition|anniversary edition|flat|LE|oldrim|legendary edition)";

    /// <summary>A requirement that is no requirement on Skyrim VR: an SE/AE/LE-only note (that does not mention VR) or one kept for credit.</summary>
    internal static bool NotForVr(string name, string notes) =>
        Says(notes, @"no files needed|\bcredits? only\b|\b(?:just|only) for (?:info|credits?)\b|^\W*(?:here )?for (?:info|credits?)\b") ||
        Says(name, @"\boldrim\b") && !Says(name, VrGame) ||
        !Says(notes, Not) && !Says(notes, VrGame) &&
        (Says(notes, @"\b(?:SE|SSE|AE|SE/AE|AE/SE|flat|LE|oldrim|legendary edition)[ -]only\b") ||
         Says(notes, $@"\bonly (?:needed |required |necessary )?{ForA} ?{FlatGame}\b") ||
         Says(notes, @"^\W*flat\s+requirement\W*$") ||
         Says(notes, $@"^\W*(?:(?:only|needed|required|requirement|optional|hard)\W+)*(?:{ForA} ?)?{FlatGame}(?: (?:users?|players?|versions?|edition))*(?: v?[\d.]+ ?\+?)?\W*$"));

    /// <summary>The note is about a game older than 1.6.1130 and no newer one: "For 1.5.97", not "SE 1.5.97 or AE 1.6.1170".</summary>
    internal static bool OnlyOlder(string notes)
    {
        if (Says(notes, Not + @"|tested|except|^\W*required[.!]")) return false;
        if (Says(notes, @"(?:below|before|under|prior to|older than|<) ?(?:skyrim |version |game version |v)*1\.6\.1130|older (?:skyrim|game|runtime) versions?|older versions? of (?:skyrim|the game)")) return true;
        if (!notes.Contains("1.5.97") || Says(notes, @"\bAE\b|anniversary|1\.5\.97 ?\+|and (?:up|above|newer|later|higher)|or (?:above|newer|later|higher)")) return false;
        return System.Text.RegularExpressions.Regex.Matches(notes, @"\b1\.([5-9])(?:\.(\d{1,5}|x))?(?![\d.]*\d)")
            .All(m => m.Groups[1].Value == "5" || m.Groups[1].Value == "6" && int.TryParse(m.Groups[2].Value, out var build) && build < 1130);
    }

    /// <summary>The date of the Nexus answers for a line ("2026-12-21"), or "Nexus never asked yet" when an offline run
    /// had no earlier answers (Taken is empty then; cutting it crashed setup after an offline first check).</summary>
    public static string Day(NexusReport r) => r.Taken.Length >= 10 ? r.Taken[..10] : r.Taken.Length > 0 ? r.Taken : "Nexus never asked yet";

    public static string Summary(NexusReport r)
    {
        int V(string v) => r.Mods.Count(m => m.Verdict == v);
        return $"Nexus ({(r.Taken.Length > 0 ? r.Taken : "never asked yet")}): {r.Linked} linked mods - {V("current")} current, {V("outdated")} with a newer file, {V("pinned")} kept for another mod, {V("removed")} withdrawn, " +
               $"{V("gone")} no longer listed, {V("page-missing")} page not found, {(V("not-answered") is > 0 and var na ? $"{na} not answered by Nexus (asked again next time), " : "")}{V("unknown")} without a file id; " +
               $"{r.Mods.Count(m => m.FileIdMismatch != null && !m.UpdatedByHand)} MO2 file records naming another version ({r.Mods.Count(m => m.UpdatedByHand)} more updated by hand); {Missing(r, "required").Select(x => x.Req.ModId).Distinct().Count()} requirements and " +
               $"{Missing(r, "offsite").Select(x => x.Req.Name).Distinct().Count()} off-site ones not found" +
               (r.Problems.Count > 0 ? $"; {r.Problems.Count} problems" : "") +
               (r.Stopped ? $"; Internet was set to Never during this run: {r.NotAsked} page(s) not fully looked up"
                   : r.Offline ? $"; offline: Nexus not asked{(r.NotAsked > 0 ? $", {r.NotAsked} page(s) not looked up" : "")}" : "");
    }

    /// <summary>Requirements of one kind that nothing here satisfies.</summary>
    public static IEnumerable<(string Mod, NexusRequirement Req)> Missing(NexusReport r, string kind) =>
        r.Mods.SelectMany(m => m.Requirements.Where(q => q.Kind == kind && q.InstalledAs == null).Select(q => (m.Mod, q)));

    public static string Render(NexusReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Nexus facts ({(r.Taken.Length > 0 ? r.Taken : "Nexus never asked yet")})").AppendLine();
        sb.AppendLine($"{r.Linked} installed mods linked to a Skyrim SE Nexus page in MO2 (meta.ini). Read through Nexus's keyless " +
                      "GraphQL (houseCARL's tool, or Concord's own request when houseCARL is not installed); cached for a day.").AppendLine();
        if (r.Stopped)
            sb.AppendLine($"Internet was set to Never during this run: Nexus was not asked any further, and {r.NotAsked} page(s) are not fully looked up.").AppendLine();
        else if (r.Offline)
            sb.AppendLine($"Offline (CONCORD_OFFLINE or --offline): Nexus was not asked; these are the answers from {(r.Taken.Length > 0 ? r.Taken : "no earlier run")}" +
                          $"{(r.NotAsked > 0 ? $", and {r.NotAsked} page(s) added since are not looked up" : "")}.").AppendLine();
        void Section(string title, IEnumerable<string> lines)
        {
            var l = lines.ToList();
            if (l.Count == 0) return;
            sb.AppendLine($"## {title} ({l.Count})").AppendLine();
            foreach (var x in l) sb.AppendLine("- " + x);
            sb.AppendLine();
        }
        Section("Installed file withdrawn by the author", r.Mods.Where(m => m.Verdict == "removed")
            .Select(m => $"{m.Mod} [{m.ModId}]: {string.Join(", ", m.Files.Select(f => $"#{f.FileId} {f.Name} v{f.Version} {f.Category}"))} - read the page before replacing it"));
        Section("Installed file retired - a newer file exists", r.Mods.Where(m => m.Verdict == "outdated")
            .Select(m => $"{m.Mod} [{m.ModId}] v{m.InstalledVersion}: newest {m.Newest ?? "(no live file with the same name - check the page)"}" +
                         (m.FileIdMismatch != null ? $" ({m.FileIdMismatch})" : "")));
        Section("Retired, but kept: another installed mod needs this version (update them together)", r.Mods.Where(m => m.Verdict == "pinned")
            .Select(m => $"{m.Mod} [{m.ModId}] v{m.InstalledVersion}: {m.PinnedBy}; newest {m.Newest ?? "(no live file with the same name)"}"));
        Section("MO2's file record does not match the installed version (the verdict above may be about another file - check which one you have)",
            r.Mods.Where(m => m.FileIdMismatch != null && !m.UpdatedByHand && m.Verdict != "outdated").Select(m => $"{m.Mod} [{m.ModId}]: {m.FileIdMismatch}"));
        var byHand = r.Mods.Where(m => m.UpdatedByHand).ToList();
        if (byHand.Count > 0)
            sb.AppendLine($"Updated by hand ({byHand.Count}): the installed version is live on Nexus, only MO2's file record names the older file - " +
                          $"{string.Join(", ", byHand.Select(m => m.Mod))}.").AppendLine();
        Section("Page not found (hidden, deleted or another game)", r.Mods.Where(m => m.Verdict == "page-missing").Select(m => $"{m.Mod} [{m.ModId}]"));
        Section("Nexus answered with an error (nothing is known about these pages; the next run asks again)",
            r.Mods.Where(m => m.Verdict == "not-answered").Select(m => $"{m.Mod} [{m.ModId}]"));
        Section("Page status not 'published'", r.Mods.Where(m => m.Status != null && m.Status != "published").Select(m => $"{m.Mod} [{m.ModId}]: {m.Status}"));
        string Notes(NexusRequirement q) => q.Notes.Length == 0 ? "" : $" - \"{(q.Notes.Length > 160 ? q.Notes[..160] + "..." : q.Notes)}\"";
        Section("Nexus requirements not installed", Missing(r, "required").GroupBy(x => x.Req.ModId).OrderByDescending(g => g.Count()).Select(g =>
            $"{g.First().Req.Name} [{g.Key}], needed by {string.Join(", ", g.Take(5).Select(x => x.Mod))}{(g.Count() > 5 ? $" and {g.Count() - 5} more" : "")}{Notes(g.First().Req)}"));
        Section("Off-site requirements not found (not Nexus mods - check them yourself)",
            Missing(r, "offsite").Select(x => $"{x.Mod}: {x.Req.Name}{Notes(x.Req)}").Distinct());
        Section("Optional, conditional or alternative requirements not installed (the notes say so - check the alternatives)",
            Missing(r, "optional").Select(x => $"{x.Mod}: {x.Req.Name}{(x.Req.External ? "" : $" [{x.Req.ModId}]")}{Notes(x.Req)}"));
        Section("Left out, because the note says it is for Skyrim VR, LE or an older game version, or is there for credit (have a look if you are not sure)",
            Missing(r, "leftout").Select(x => $"{x.Mod}: {x.Req.Name}{(x.Req.External ? "" : $" [{x.Req.ModId}]")}{Notes(x.Req)}"));
        Section("Matched by name only (no Nexus id in meta.ini - confirm it is the same mod)", r.Mods.SelectMany(m => m.Requirements
            .Where(q => q.InstalledAs?.EndsWith("(by name)") == true && q.Kind is not ("hub" or "leftout")).Select(q => $"{m.Mod}: {q.Name} -> {q.InstalledAs}")).Distinct());
        var hubs = r.Mods.Where(m => m.Requirements.Any(q => q.Kind == "hub")).ToList();
        if (hubs.Count > 0)
            sb.AppendLine($"Patch hubs ({string.Join(", ", hubs.Select(m => m.Mod))}): their pages list every mod they have a patch or a texture for as a requirement; " +
                          $"{hubs.Sum(m => m.Requirements.Count(q => q.Kind == "hub" && q.InstalledAs == null))} of those are not installed and not reported.").AppendLine();
        Section("Problems reading Nexus", r.Problems);
        sb.AppendLine($"Current: {r.Mods.Count(m => m.Verdict == "current")}, no file id recorded: {r.Mods.Count(m => m.Verdict == "unknown")}.");
        return sb.ToString();
    }
}
