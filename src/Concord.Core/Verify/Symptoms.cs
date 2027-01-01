using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Vfs;
using Concord.Core.Xfix;

namespace Concord.Core.Verify;

/// <summary>One symptom of rules\symptoms.json: what a player sees, the words they search with, its rules in the order of the
/// steps to take, and what no file can show. Group is the heading it stands under.</summary>
public sealed record Symptom(string Id, string Group, string Title, string Describe, List<string> Words, List<JsonObject> Rules, List<(string Text, string Do)> Unseen);

/// <summary>Where a rule saw something: the mod, the file in it, and what Concord read there.</summary>
public sealed record SymptomProof(string Mod, string File, string Proof);

/// <summary>What one rule says about this list.</summary>
public sealed record SymptomFinding(string Rule, string Title, string Say, string Do, string Source, List<SymptomProof> Evidence, int Total);

/// <summary>The answer: Found = the file itself proves a fault that fits; Possible = worth a try, easiest first; Fine = looked
/// at, nothing there; Unseen = what no file shows; Unchecked = what Concord could not look at in this list, and why.</summary>
public sealed record SymptomReport(Symptom Symptom, string Profile, DateTime Taken, List<SymptomFinding> Found, List<SymptomFinding> Possible,
    List<(string Rule, string Text)> Fine, List<(string Rule, string Text)> Unchecked);

/// <summary>'What do you see in the game?' answered from the files of a list, without an AI (rules\symptoms.json). A symptom is
/// an entry in that table: each rule names one of the checks here and gives it its words and numbers. Reads only.</summary>
public static partial class Symptoms
{
    public const string Schema = "concord-symptom/1";
    /// <summary>Lines of proof a finding carries; Total says how many there are.</summary>
    private const int Shown = 20, ShownInText = 5;

    /// <summary>How long one check may read files. A big list on a slow disk would keep the player waiting without end.</summary>
    public static TimeSpan Limit { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Tests stop a check at a step of their own.</summary>
    internal static Func<TimeSpan, bool> Over { get; set; } = t => t > Limit;

    /// <summary>A check that has read for longer than Limit.</summary>
    private sealed class TooLongException : Exception;

    /// <summary>Tests point this at their own file (null = rules\symptoms.json beside concord.exe).</summary>
    public static string? FileOverride { get; set; }

    public static List<Symptom> Load()
    {
        var file = FileOverride ?? Path.Combine(Rules.Dir(), "symptoms.json");
        try
        {
            var root = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) : null;
            return (root?["symptoms"] as JsonArray ?? []).OfType<JsonObject>().Select(s => new Symptom(Text(s, "id"), Text(s, "group"), Text(s, "title"), Text(s, "describe"), Strings(s, "words"),
                (s["rules"] as JsonArray ?? []).OfType<JsonObject>().ToList(),
                (s["unseen"] as JsonArray ?? []).OfType<JsonObject>().Select(u => (Text(u, "text"), Text(u, "do"))).ToList())).ToList();
        }
        catch (System.Text.Json.JsonException e) { throw new InvalidDataException($"{file}: not valid JSON ({e.Message})"); }
    }

    // small words count for nothing; every way to say no is one word, and so is every kind of NPC
    private static readonly HashSet<string> Skip = [.. "a an the my me i im is am are be been was were it its she they them their this that these those there here to of in on at with and or but so just some any all one do does doing did will would when while if then have has had get gets got go goes going keep keeps now always sometimes suddenly very too thing things something everything skyrim game games".Split(' ')];
    private static readonly HashSet<string> Not = [.. "not no never none nobody noone cant cannot wont dont doesnt didnt wouldnt isnt arent wasnt werent hasnt havent hadnt couldnt shouldnt aint refuse refuses".Split(' ')];
    private static readonly HashSet<string> Npc = [.. "npc npcs enemy enemies foe foes bandit bandits draugr draugrs wolf wolves animal animals creature creatures monster monsters guard guards follower followers companion companions people everyone everybody someone anyone".Split(' ')];

    /// <summary>A player's sentence as its words without apostrophes and endings: "won't attack" and "not attacking" are the same.
    /// The window's search (web/full/fixit/symptom.js) has the same rule and lists.</summary>
    private static HashSet<string> Keys(string said) =>
        Regex.Split(Regex.Replace(said.ToLowerInvariant(), "['’‘`´]", "").Replace("$", " dollar "), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0 && !Skip.Contains(w) && !Regex.IsMatch(w, "^h[ei][sm]?$"))
            .Select(w => Not.Contains(w) ? "not" : Npc.Contains(w) ? "npc"
                : Regex.Replace(Regex.Replace(Regex.Replace(Regex.Replace(w, "^(.{3,})(?:ing|ed)$", "$1"), "^(.{2,}[^s])s$", "$1"), @"([^aeiou])\1$", "$1"), "^(.{3,})e$", "$1")).ToHashSet();

    /// <summary>The symptom with this id, title or search word, else the only one that has every word said; null when none or
    /// more than one has.</summary>
    public static Symptom? Find(IEnumerable<Symptom> all, string said) => Fitting(all, said) is [var one] ? one : null;

    /// <summary>The symptoms a player may mean: the one with this id, title or search word, else all that have every word said.</summary>
    public static List<Symptom> Fitting(IEnumerable<Symptom> all, string said)
    {
        said = said.Trim();
        var list = all.ToList();
        if (list.FirstOrDefault(s => s.Words.Append(s.Id).Append(s.Title).Contains(said, StringComparer.OrdinalIgnoreCase)) is { } same) return [same];
        var keys = Keys(said);
        if (keys.Count == 0) return [];
        // all words in one phrase first: words picked from here and there often mean something else
        var phrase = list.Where(s => s.Words.Append(s.Title).Append(s.Describe).Any(p => keys.IsSubsetOf(Keys(p)))).ToList();
        return phrase.Count > 0 ? phrase : list.Where(s => keys.IsSubsetOf(Keys(string.Join(' ', s.Words.Append(s.Title).Append(s.Describe))))).ToList();
    }

    /// <summary>The nearest have to reach this share (a fourth) of what all the words weigh.</summary>
    private const int Least = 4;

    /// <summary>When nothing fits all that was said: the three nearest. A word counts the more, the fewer symptoms have it, and once
    /// more when it stands in the best phrase. Words no symptom has weigh against all of them. The window's search has the same rule.</summary>
    public static List<Symptom> Near(IEnumerable<Symptom> all, string said)
    {
        var known = all.Select(s => (Symptom: s, Phrases: s.Words.Append(s.Title).Append(s.Describe).Select(Keys).ToList())).ToList();
        var weight = Keys(said).ToDictionary(k => k, k => 1000 / Math.Max(1, known.Count(s => s.Phrases.Any(p => p.Contains(k)))));
        int Sum(Func<string, bool> has) => weight.Where(w => has(w.Key)).Sum(w => w.Value);
        var near = known.Where(s => weight.Keys.Any(k => k is not ("not" or "npc") && s.Phrases.Any(p => p.Contains(k))))
            .Select(s => (s.Symptom, Score: Sum(k => s.Phrases.Any(p => p.Contains(k))) + s.Phrases.Max(p => Sum(p.Contains)))).OrderByDescending(s => s.Score).ToList();
        return near.Where(s => s.Score * 2 >= near[0].Score && s.Score * Least >= weight.Values.Sum()).Take(3).Select(s => s.Symptom).ToList();
    }

    // ---------------------------------------------------------------- the checks

    /// <summary>What a rule saw: lines that prove a fault, lines worth a try, why it could not look, or that another rule of the
    /// table already speaks for it.</summary>
    private sealed class Seen
    {
        public List<SymptomProof> Found = [], Possible = [];
        /// <summary>Answers another check of Concord gives in its own words; the bool = proven.</summary>
        public List<(bool Found, SymptomFinding Finding)> Direct = [];
        public string? Unchecked;
        public bool Skip;
    }

    private static readonly Dictionary<string, Func<Look, JsonObject, Seen>> Checks = new(StringComparer.Ordinal)
    {
        ["animation-events"] = AnimationEventsLost,
        ["animation-files"] = AnimationFiles,
        ["archive-idle"] = ArchiveIdle,
        ["archive-old"] = ArchiveOld,
        ["archive-unlisted"] = ArchiveUnlisted,
        ["cannot-start"] = CannotStart,
        ["engine-missing"] = EngineMissing,
        ["engine-patches"] = EnginePatches,
        ["face-files"] = FaceFiles,
        ["file-owner"] = FileOwner,
        ["game-file"] = GameFile,
        ["game-ini"] = GameIni,
        ["game-setting"] = GameSetting,
        ["ini-archives"] = IniArchives,
        ["ini-command"] = IniCommand,
        ["ini-value"] = IniValue,
        ["key-list"] = KeyList,
        ["master-flag"] = MasterFlag,
        ["menu-count"] = MenuCount,
        ["menu-texts"] = MenuTexts,
        ["missing-files"] = MissingFiles,
        ["mods"] = KnownMods,
        ["needs-file"] = NeedsFile,
        ["plugin-texts"] = PluginTexts,
        ["record-list-lost"] = RecordListLost,
        ["record-numbers-zero"] = RecordNumbersZero,
        ["same-mod"] = SameMod,
        ["save-plugins"] = SavePlugins,
        ["seq-missing"] = SeqMissing,
        ["skse-refused"] = SkseRefused,
    };

    /// <summary>start = what 'concord wontstart' needs to know beside the list (null = this PC's own game folder).</summary>
    public static SymptomReport Run(Symptom symptom, Profile profile, VirtualData data, WontStartInput? start = null)
    {
        var look = new Look(profile, data, symptom.Rules) { Start = start ?? new WontStartInput() };
        var report = new SymptomReport(symptom, profile.Name, DateTime.Now, [], [], [], []);
        foreach (var rule in symptom.Rules)
        {
            var (id, check) = (Text(rule, "id"), Text(rule, "check"));
            if (!Checks.TryGetValue(check, out var run)) throw new InvalidDataException($"symptoms.json: rule '{id}' names the check '{check}', which Concord does not have");
            look.Unread.Clear();
            look.Part = null;
            look.Clock.Restart();
            Seen seen;
            // something in the list that makes this rule pointless
            try
            {
                var unless = rule["unless"] as JsonObject ?? [];
                var cures = Strings(unless, "files").Where(look.Has).ToList();
                // a version before 'from' does not do the job; one Mod Organizer does not know counts
                var spared = cures.Any(look.Works) || look.Known(unless).Any(m => !Older(m.Version, Text(unless["from"], m.Id)));
                // a DLL the game refuses cures nothing: the rule about that DLL speaks
                seen = spared ? new Seen() : cures.Count > 0 ? new Seen { Skip = true } : run(look, rule);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                seen = new Seen { Unchecked = $"\"{Text(rule, "title")}\": not looked at. A file it needs is open in another program, or Windows does not let Concord read it." };
            }
            catch (TooLongException)
            {
                look.Unread.Clear();
                // what it had seen until then stays
                seen = look.Part ?? new Seen();
                seen.Unchecked = $"\"{Text(rule, "title")}\": not looked at to the end. Concord stopped this check after {Limit.TotalMinutes:0} minutes, because reading the files took too long. Close other programs and look again. Often the second look is quicker.";
            }
            // a file nobody could read is no proof that all is well
            if (look.Unread.Count > 0) seen.Unchecked ??= $"\"{Text(rule, "title")}\": {look.Unread.Count} file(s) could not be read: {Few(look.Unread)}.";
            var halfRead = look.Unreadable.Count > 0 && Types(rule).Any();
            foreach (var (level, lines, list) in new[] { ("found", seen.Found, report.Found), ("possible", seen.Possible, report.Possible) })
                if (lines.Count > 0)
                    list.Add(new SymptomFinding(id, Text(rule, "title"), Text(rule[level], "say"), Text(rule[level], "do"), Text(rule, "source"), lines.Take(Shown).ToList(), lines.Count));
            foreach (var (found, finding) in seen.Direct) (found ? report.Found : report.Possible).Add(finding);
            if (seen.Unchecked != null) report.Unchecked.Add((id, seen.Unchecked));
            else if (!seen.Skip && !halfRead && seen.Found.Count + seen.Possible.Count + seen.Direct.Count == 0) report.Fine.Add((id, Text(rule, "fine")));
        }
        if (look.Unreadable.Count > 0)
            report.Unchecked.Add(("plugins", $"{look.Unreadable.Count} plugin file(s) could not be read: {Few(look.Unreadable)}. What they change in the game is not known."));
        const string noArchive = "unreadable archive ";
        var archives = data.Warnings.Where(w => w.StartsWith(noArchive, StringComparison.Ordinal)).Select(w => Path.GetFileName(w[noArchive.Length..].Split(": ")[0])).ToList();
        if (archives.Count > 0) report.Unchecked.Add(("archives", $"{archives.Count} archive(s) could not be read: {Few(archives)}. Concord does not know what is in them."));
        return report;
    }

    private static string Few(IReadOnlyCollection<string> names) => string.Join(", ", names.Take(3)) + (names.Count > 3 ? ", ..." : "");

    /// <summary>The generated file against the game's own copy in its archive: a body that had 'min' animations with this moment
    /// and keeps less than 'share' of them has lost its attacks.</summary>
    private static Seen AnimationEventsLost(Look look, JsonObject rule)
    {
        var (rel, moment) = (Text(rule, "file"), Text(rule, "event"));
        var seen = new Seen();
        if (look.Data.Winner(rel) is not { } winner || GamesOwn(winner)) return seen;
        if (look.GameCopy(rel) is not { } own) { seen.Unchecked = $"Concord found no copy of {Path.GetFileName(rel)} from the game itself to compare with."; return seen; }
        if (look.Bytes(winner) is not { } bytes) { seen.Unchecked = $"{Path.GetFileName(rel)} could not be opened."; return seen; }
        var (game, now) = (AnimationEvents.Read(own, moment), AnimationEvents.Read(bytes, moment));
        if (!now.Whole) { seen.Possible.Add(Proof(winner, rel, "the file breaks off, or its counts do not fit its lines")); return seen; }
        foreach (var (body, had) in game.PerBody.Where(p => p.Value >= Number(rule, "min")).OrderByDescending(p => p.Value))
            if (now.PerBody.GetValueOrDefault(body) is var left && left < had * Number(rule, "share"))
                Level(seen, rule).Add(Proof(winner, rel, $"{body}: {left} of {had} animations with a hit are left"));
        return seen;
    }

    /// <summary>Animations a mod brings that are empty, or packed for a 32-bit game.</summary>
    private static Seen AnimationFiles(Look look, JsonObject rule)
    {
        var (under, names, seen) = (Text(rule, "under"), Pattern(rule, "names"), new Seen());
        foreach (var (rel, providers) in look.Data.Files.Where(f => f.Key.StartsWith(under, StringComparison.Ordinal) && f.Key.EndsWith(".hkx", StringComparison.Ordinal) &&
                                                                    f.Key.Contains("/animations/", StringComparison.Ordinal)).OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            if (!names.IsMatch(Path.GetFileName(rel)) || providers.Count == 0 || GamesOwn(providers[^1]) || look.Head(providers[^1], 20) is not { } head) continue;
            if (head.Length == 0) seen.Possible.Add(Proof(providers[^1], rel, "the file is empty"));
            // Havok's mark, and at 0x10 the size of a pointer: 4 in the old game, 8 in this one
            else if (head.Length >= 20 && BinaryPrimitives.ReadUInt32LittleEndian(head) == 0x57E0E057 && head[0x10] == 4)
                seen.Possible.Add(Proof(providers[^1], rel, "made for the old 32-bit Skyrim"));
        }
        return seen;
    }

    private static Seen EngineMissing(Look look, JsonObject rule)
    {
        var seen = new Seen();
        if (Strings(rule, "files").Any(f => look.Data.Winner(f) is { } w && !GamesOwn(w))) return seen;
        if (rule["names"] != null)
        {
            // FNIS: the lists of new animations its own program reads
            var names = Pattern(rule, "names");
            seen.Possible.AddRange(look.Data.Files.Where(f => f.Value.Count > 0 && !GamesOwn(f.Value[^1]) && names.IsMatch(f.Key)).OrderBy(f => f.Key, StringComparer.Ordinal)
                .DistinctBy(f => f.Value[^1].Layer, StringComparer.OrdinalIgnoreCase).Select(f => Proof(f.Value[^1], f.Key, "a list of new animations, and no file made from it")));
            return seen;
        }
        seen.Possible.AddRange(look.Patches.Select(p => Proof(p.File, p.Rel, $"the patch '{p.Code}' ({p.Name}), and no file made from it")));
        return seen;
    }

    /// <summary>The patches of the enabled mods against the list Pandora keeps of the patches it saw and which were ticked.</summary>
    private static Seen EnginePatches(Look look, JsonObject rule)
    {
        var (rel, attack, seen) = (Text(rule, "list"), Pattern(rule, "names"), new Seen());
        if (look.Patches.Count == 0) return seen;
        if (look.Data.Winner(rel) is not { } winner)
        {
            seen.Unchecked = "Whether all animation patches were used: only Pandora writes a list that shows it, and there is none here. " +
                             "If you added a combat or animation mod since the last run, run Pandora or Nemesis again.";
            return seen;
        }
        var known = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var m in (JsonNode.Parse(look.Bytes(winner) ?? []) as JsonArray ?? []).OfType<JsonObject>())
                known[Text(m, "code")] = m["active"]?.GetValue<bool>() == true;
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException)
        {
            seen.Unchecked = $"Pandora's list of patches ({Path.GetFileName(rel)}, {Mod(winner.Layer)}) could not be read.";
            return seen;
        }
        foreach (var p in look.Patches)
            if (!known.TryGetValue(p.Code, out var ticked)) seen.Possible.Add(Proof(p.File, p.Rel, $"Pandora's list does not have the patch '{p.Code}' ({p.Name})"));
            else if (!ticked && (attack.IsMatch(p.Code) || attack.IsMatch(p.Name))) seen.Possible.Add(Proof(p.File, p.Rel, $"the patch '{p.Code}' ({p.Name}) is not ticked in Pandora"));
        return seen;
    }

    private static Seen SameMod(Look look, JsonObject rule)
    {
        var seen = new Seen();
        var made = Strings(rule, "files").Select(f => (Rel: f, Winner: look.Data.Winner(f))).Where(f => f.Winner != null && !GamesOwn(f.Winner)).ToList();
        if (made.Select(f => f.Winner!.Layer).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2) return seen;
        foreach (var f in made)
            seen.Possible.Add(Proof(f.Winner!, f.Rel, "wins here; " + string.Join(", ", made.Where(o => o != f).Select(o => $"{Path.GetFileName(o.Rel)} comes from {Mod(o.Winner!.Layer)}"))));
        return seen;
    }

    /// <summary>Enabled mods known by their Nexus number: 'below' a version, or between 'min' and 'max' different ones. With 'beside'
    /// they count only while one of those is in the list too; with 'in-use' only while they do something there.</summary>
    private static Seen KnownMods(Look look, JsonObject rule)
    {
        var seen = new Seen();
        List<KnownMod> Mods(string key) => look.Known(rule, key).Where(m => rule["in-use"] == null || look.InUse(m.Folder)).ToList();
        var mods = Mods("mods");
        if (rule["beside"] != null)
        {
            var partners = Mods("beside");
            if (mods.Count == 0 || partners.Count == 0) return seen;
            mods = [.. mods, .. partners];
        }
        if (rule["below"] != null && mods.Where(m => !Regex.IsMatch(m.Version ?? "", @"\d")).Select(m => m.Folder).ToList() is { Count: > 0 } unknown)
            seen.Unchecked = $"Which version you have of {Few(unknown)}: Mod Organizer does not know it. Versions before {Text(rule, "below")} have a known fault, see the mod's page.";
        var different = mods.Select(m => m.Id).Distinct().Count();
        if (different > Number(rule, "max", double.MaxValue)) seen.Skip = true; // the rule for more of them speaks
        else if (different >= Number(rule, "min", 1))
            seen.Possible.AddRange(mods.Where(m => rule["below"] == null || Older(m.Version, Text(rule, "below")))
                .Select(m => new SymptomProof(m.Folder, "meta.ini", $"{m.Name}{(m.ByName ? ", known by the name of its folder" : m.Version == null ? "" : $", version {m.Version}")}")));
        return seen;
    }

    /// <summary>SKSE plugins of these mods, or with these file names, that this game does not load ('concord dlls').</summary>
    private static Seen SkseRefused(Look look, JsonObject rule)
    {
        var (seen, files) = (new Seen(), Strings(rule, "files"));
        var mods = look.Known(rule).Select(m => m.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ours = look.Data.Files.Where(f => f.Key.StartsWith("skse/plugins/", StringComparison.Ordinal) && f.Key.EndsWith(".dll", StringComparison.Ordinal) &&
                                              f.Key.Count(c => c == '/') == 2 && f.Value is [.., { Loose: true } w] &&
                                              (mods.Contains(w.Layer) || files.Contains(Path.GetFileName(f.Key), StringComparer.OrdinalIgnoreCase)))
            .OrderBy(f => f.Key, StringComparer.Ordinal).ToList();
        if (ours.Count == 0) return seen;
        var (runtime, skse) = SkseDlls.Versions(look.Profile);
        if (runtime == null) { seen.Unchecked = "Whether the DLL files of these mods fit your game: Concord found no SkyrimSE.exe with a version."; return seen; }
        foreach (var (rel, providers) in ours)
            if (look.Bytes(providers[^1]) is not { } dll) continue;
            else if (SkseDll.Read(dll) is not { } header) look.Unread.Add(Path.GetFileName(rel));
            else if (SkseDlls.Judge(header, runtime, skse) is { Verdict: "refused" } v && !look.LoadedLastTime(rel, header))
                seen.Possible.Add(Proof(providers[^1], rel, v.Why));
        return seen;
    }

    /// <summary>A value in a mod's settings file. 'custom' = the player's own copy, whose values win. 'section' = only there, 'with' = only
    /// while these keys have these values, 'without' = only while no file of the list has such a name. 'dll' = only while the mod that
    /// reads the file is there, from version 'dll-from' on or before 'dll-below'. Where the answer depends on more ('but' = these keys
    /// have these values, 'quiet' = this file lies in the game folder) the rule says nothing.</summary>
    private static Seen IniValue(Look look, JsonObject rule)
    {
        var (seen, rel, key) = (new Seen(), Text(rule, "file"), Text(rule, "key"));
        if (rule["dll"] != null)
        {
            // settings nobody reads are no reason for anything
            var there = Strings(rule, "dll").Where(look.Has).ToList();
            if (there.FirstOrDefault(look.Works) is not { } works) { seen.Skip = there.Count > 0; return seen; }
            if (look.DllVersion(works) is { } have && (Older(have, Text(rule, "dll-from")) || rule["dll-below"] != null && !Older(have, Text(rule, "dll-below")))) return seen;
        }
        var lines = new[] { rel, Text(rule, "custom") }.Where(r => r != "").Select(r => (Rel: r, From: look.Data.Winner(r))).Where(r => r.From is { Loose: true } f && File.Exists(f.FullPath))
            .SelectMany(r => GameInis.Parse(r.From!.FullPath).Where(s => !s.Duplicate).Select(s => (r.Rel, From: r.From!, s.Section, s.Key, Value: s.Value.Split('#')[0].Trim())))
            .GroupBy(s => (s.Section.ToLowerInvariant(), s.Key.ToLowerInvariant())).Select(g => g.Last()).ToList();
        if (lines.Count == 0) return seen;
        bool Set(KeyValuePair<string, JsonNode?> w) => lines.Any(s => s.Key.Equals(w.Key, StringComparison.OrdinalIgnoreCase) && s.Value.Equals(w.Value!.GetValue<string>(), StringComparison.OrdinalIgnoreCase));
        if (!(rule["with"] as JsonObject ?? []).All(Set)) return seen;
        if ((rule["but"] as JsonObject ?? []).Any(Set) || rule["quiet"] != null && File.Exists(Path.Combine(look.Profile.Instance.GamePath, Text(rule, "quiet")))) { seen.Skip = true; return seen; }
        if (rule["without"] != null && Pattern(rule, "without") is var without && look.Data.Files.Keys.Any(f => without.IsMatch(f))) return seen;
        foreach (var s in lines.Where(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && (rule["section"] == null || s.Section.Equals(Text(rule, "section"), StringComparison.OrdinalIgnoreCase))))
            if (Strings(rule, "is").Contains(s.Value, StringComparer.OrdinalIgnoreCase) || rule["below"] != null && double.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v < Number(rule, "below"))
                Level(seen, rule).Add(Proof(s.From, s.Rel, $"{s.Key} = {s.Value}"));
        return seen;
    }

    /// <summary>A console command in the game's INI files: the last file that has the key wins, as in the game.</summary>
    private static Seen IniCommand(Look look, JsonObject rule)
    {
        var (seen, key, commands) = (new Seen(), Text(rule, "key"), Strings(rule, "commands"));
        (string Mod, string File, string Value)? last = null;
        foreach (var (mod, file) in look.Inis("Skyrim.ini"))
            // the whole line: a ';' here parts two commands, where GameInis.Parse would take it for a comment
            if (File.ReadLines(file).Select(l => l.Split('=', 2)).FirstOrDefault(l => l.Length == 2 && l[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) is { } line)
                last = (mod, file, line[1].Trim());
        if (last is { } l && l.Value.Split([';', ',', ' ', '	', '"'], StringSplitOptions.RemoveEmptyEntries).Any(w => commands.Contains(w, StringComparer.OrdinalIgnoreCase)))
            Level(seen, rule).Add(new SymptomProof(l.Mod, Path.GetFileName(l.File), Extract.Secrets.Hide($"{key} = {l.Value}")));
        return seen;
    }

    /// <summary>A record whose winner has none of the parts (a race's attacks) that the plugin it comes from gives it.</summary>
    private static Seen RecordListLost(Look look, JsonObject rule)
    {
        var (seen, part) = (new Seen(), EspRecords.Sig(Text(rule, "part")));
        foreach (var (own, wins) in look.Changed(Text(rule, "record")))
            if (own.Record.Subs().Count(s => s.Sig == part) is > 0 and var had && wins.Record.Subs().All(s => s.Sig != part))
                Level(seen, rule).Add(look.Proof(wins, $"{Name(own)}: 0 {Text(rule, "what")} here, {had} in {own.Plugin}"));
        return seen;
    }

    /// <summary>Numbers of a record that its own plugin has above 0 and the winner sets to 0.</summary>
    private static Seen RecordNumbersZero(Look look, JsonObject rule)
    {
        var (seen, part) = (new Seen(), EspRecords.Sig(Text(rule, "part")));
        var numbers = (rule["numbers"] as JsonObject ?? []).Select(n => (At: int.Parse(n.Key, CultureInfo.InvariantCulture) * 4, Name: n.Value!.GetValue<string>())).ToList();
        foreach (var (own, wins) in look.Changed(Text(rule, "record")))
        {
            if (own.Record.Sub(part) is not { } before || wins.Record.Sub(part) is not { } now) continue;
            float? At(ReadOnlyMemory<byte> d, int at) => at + 4 <= d.Length ? BinaryPrimitives.ReadSingleLittleEndian(d.Span[at..]) : null;
            if (!numbers.Any(n => At(before, n.At) > 0 && At(now, n.At) is <= 0)) continue;
            Level(seen, rule).Add(look.Proof(wins, $"{Name(own)}: " + string.Join(", ", numbers.Select(n => $"{n.Name} {Say(At(now, n.At))} (in {own.Plugin}: {Say(At(before, n.At))})"))));
        }
        return seen;
    }

    /// <summary>A game setting: the last plugin that has it by name wins, whatever its id.</summary>
    private static Seen GameSetting(Look look, JsonObject rule)
    {
        var (seen, name) = (new Seen(), Text(rule, "name"));
        var all = look.Records("GMST").Where(r => !r.Record.Deleted && r.Record.Text(EspRecords.Sig("EDID")).Equals(name, StringComparison.OrdinalIgnoreCase) &&
                                                  r.Record.Sub(EspRecords.Sig("DATA")) is { Length: >= 4 }).ToList();
        if (all.Count < 2) return seen;
        float Value(PluginRecord r) => BinaryPrimitives.ReadSingleLittleEndian(r.Record.Sub(EspRecords.Sig("DATA"))!.Value.Span);
        if (Value(all[^1]) < Number(rule, "below")) seen.Possible.Add(look.Proof(all[^1], $"{name} is {Say(Value(all[^1]))} here, {Say(Value(all[0]))} in {all[0].Plugin}"));
        return seen;
    }

    // ---------------------------------------------------------------- what the checks read

    private sealed record PluginRecord(string Plugin, string Id, EspRecord Record);
    private sealed record KnownMod(string Folder, string Id, string Name, string? Version, bool ByName = false);
    private sealed record Patch(string Code, string Name, string Rel, Provider File);

    /// <summary>The list, read once and only as far as the rules ask.</summary>
    private sealed class Look(Profile profile, VirtualData data, IEnumerable<JsonObject> rules)
    {
        public Profile Profile => profile;
        public VirtualData Data => data;
        public WontStartInput Start { get; init; } = new();
        /// <summary>Plugins that no walk could read.</summary>
        public List<string> Unreadable { get; } = [];
        /// <summary>Files the rule at work wanted and could not read.</summary>
        public HashSet<string> Unread { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> LoadOrder => _order ??= VirtualData.ActivePluginsInOrder(profile, data);
        private List<string>? _order;
        private readonly Dictionary<string, Bsa?> _archives = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, List<PluginRecord>>? _records;
        private List<(string Folder, ModMeta Meta)>? _mods;
        private List<Patch>? _patches;
        // every record type the table names, so each plugin is opened once
        private readonly HashSet<string> _types = rules.SelectMany(Types).ToHashSet();

        /// <summary>The list for the checks shared with 'concord xfix'.</summary>
        public XfixLoadOrder Plugins => _plugins ??= XfixLoadOrder.Build(LoadOrder.Select(p => (Name: p, File: data.Winner(p))).Where(p => p.File is { Loose: true }).Select(p => (p.Name, p.File!.FullPath)), VirtualData.TakesLight(profile));
        private XfixLoadOrder? _plugins;

        public string ModOf(string plugin) => data.Winner(plugin) is { } w ? Mod(w.Layer) : plugin;

        /// <summary>A plugin that is switched on, or any other file of the list.</summary>
        public bool Has(string rel) => Path.GetExtension(rel).ToLowerInvariant() is ".esp" or ".esm" or ".esl" && !rel.Contains('/')
            ? LoadOrder.Contains(rel, StringComparer.OrdinalIgnoreCase) : data.Winner(rel) != null;

        /// <summary>There, and not a DLL this game refuses to load.</summary>
        public bool Works(string rel) => Has(rel) && !(Header(rel) is { } h && Versions is { Runtime: { } runtime } v && SkseDlls.Judge(h, runtime, v.Skse).Verdict == "refused" && !LoadedLastTime(rel, h));

        /// <summary>SKSE's log of the last start says that it loaded this very file: that beats the rules.</summary>
        public bool LoadedLastTime(string rel, SkseDllHeader? h) => (_last ??= new(profile.Instance, profile.Name, data, Start.MyGames, Versions.Runtime, Versions.Skse)).Loaded(rel, h);
        private SkseDlls.LastStart? _last;

        /// <summary>The version a DLL gives itself; null when it gives none.</summary>
        public string? DllVersion(string rel) => Header(rel)?.PluginVersion;

        private SkseDllHeader? Header(string rel) => rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && data.Winner(rel) is { Loose: true } w && Try(w, (b, e) => b.Read(e), File.ReadAllBytes) is { } dll ? SkseDll.Read(dll) : null;

        private (string? Runtime, string? Skse) Versions => _versions ??= SkseDlls.Versions(profile);
        private (string?, string?)? _versions;

        /// <summary>A mod that does something here: one of its plugins is on or, when it has none, one of its files wins.</summary>
        public bool InUse(string folder)
        {
            var plugins = data.LayerDirs.GetValueOrDefault(folder) is { } dir && Directory.Exists(dir)
                ? Directory.EnumerateFiles(dir).Select(f => Path.GetFileName(f)).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".esp" or ".esm" or ".esl").ToList() : [];
            _winning ??= data.Files.Values.Where(f => f.Count > 0).Select(f => f[^1].Layer).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return plugins.Count > 0 ? plugins.Any(Has) : _winning.Contains(folder);
        }
        private HashSet<string>? _winning;

        /// <summary>The game's language as its files are named; null when no file says it.</summary>
        public string? Language => Ini("Skyrim.ini", "sLanguage", "General") is { Value: { Length: > 0 } l } ? l.ToLowerInvariant() : null;

        /// <summary>The INI files the game reads one after the other ("Skyrim.ini" stands for them all, on Skyrim VR for SkyrimVR.ini);
        /// SkyrimPrefs.ini stands alone.</summary>
        public List<(string Mod, string File)> Inis(string name)
        {
            var folder = GameInis.FolderOf(profile);
            var own = name.Equals("SkyrimPrefs.ini", StringComparison.OrdinalIgnoreCase) ? new[] { name } : profile.Instance.IsVr ? profile.Instance.MainInis : ["skyrim.ini", "skyrimcustom.ini"];
            var files = own.Select(n => (Mod: folder == profile.Path ? "Your profile" : "Your game settings", File: Path.Combine(folder, n)));
            if (own.Length > 1) files = files.Concat(LoadOrder.Select(p => data.Winner(Path.ChangeExtension(p, ".ini"))).Where(w => w is { Loose: true }).Select(w => (Mod: Mod(w!.Layer), File: w.FullPath)));
            return files.Where(f => File.Exists(f.File)).ToList();
        }

        /// <summary>The value the game ends up with: the first copy of the key in a file, the last file that has it.</summary>
        public (string Mod, string File, string Value)? Ini(string name, string key, string section)
        {
            (string, string, string)? last = null;
            foreach (var (mod, file) in Inis(name))
                foreach (var l in GameInis.Parse(file).Where(l => !l.Duplicate && l.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && l.Section.Equals(section, StringComparison.OrdinalIgnoreCase)))
                    last = (mod, file, l.Value.Trim());
            return last;
        }

        /// <summary>Runs while one check is at work.</summary>
        public System.Diagnostics.Stopwatch Clock { get; } = new();

        /// <summary>What a long check has seen so far.</summary>
        public Seen? Part { get; set; }

        /// <summary>Called at each step of a long reading.</summary>
        public void InTime() { if (Over(Clock.Elapsed)) throw new TooLongException(); }

        public byte[]? Bytes(Provider p) => Read(p, (b, e) => b.Read(e), File.ReadAllBytes);

        public byte[]? Head(Provider p, int count) => Read(p, (b, e) => b.ReadHead(e, count), path =>
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var head = new byte[count];
            return head[..fs.ReadAtLeast(head, count, false)];
        });

        private byte[]? Read(Provider p, Func<Bsa, BsaEntry, byte[]> packed, Func<string, byte[]> loose)
        {
            InTime();
            var got = Try(p, packed, loose);
            if (got == null) Unread.Add(Path.GetFileName(p.Archive ?? p.FullPath));
            return got;
        }

        private byte[]? Try(Provider p, Func<Bsa, BsaEntry, byte[]> packed, Func<string, byte[]> loose)
        {
            try { return p.Loose ? loose(p.FullPath) : Archive(p.FullPath) is { } b && b.Find(p.Archive!) is { } e ? packed(b, e) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
        }

        private Bsa? Archive(string path)
        {
            if (_archives.TryGetValue(path, out var open)) return open;
            try { return _archives[path] = Bsa.Open(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return _archives[path] = null; }
        }

        /// <summary>The file as the game ships it: from the game's own archives, also when the INI does not name them. A loose file
        /// in the game's Data folder is no proof of that: a tool may have written it.</summary>
        public byte[]? GameCopy(string rel)
        {
            rel = Util.Paths.Norm(rel);
            if (data.Files.GetValueOrDefault(rel)?.FirstOrDefault(GamesOwn) is { } own) return Bytes(own);
            return Directory.EnumerateFiles(profile.Instance.DataDir, "Skyrim - *.bsa").Select(Archive).OfType<Bsa>()
                .Select(b => b.Find(rel) is { } e ? b.Read(e) : null).FirstOrDefault(b => b != null);
        }

        /// <summary>Enabled mods whose Nexus number the rule lists. The old Skyrim has its own numbers, so its mods do not count.
        /// A mod without a number (installed by hand) counts when its folder has exactly the mod's name; its version is not trusted.</summary>
        public List<KnownMod> Known(JsonObject rule, string part = "mods")
        {
            var names = rule[part] as JsonObject ?? [];
            _mods ??= profile.EnabledModsLowToHigh().Where(m => Directory.Exists(data.LayerDirs.GetValueOrDefault(m))).Select(m => (m, ModMeta.Read(data.LayerDirs[m]))).ToList();
            var byName = names.ToLookup(n => n.Value!.GetValue<string>(), n => n.Key, StringComparer.OrdinalIgnoreCase);
            return _mods.Where(m => m.Meta.ModId == null ? byName.Contains(m.Folder) : names.ContainsKey(m.Meta.ModId) &&
                                    (m.Meta.GameName == null || m.Meta.GameName.Equals("SkyrimSE", StringComparison.OrdinalIgnoreCase) || m.Meta.GameName.Equals("SkyrimVR", StringComparison.OrdinalIgnoreCase) || m.Meta.GameName.Contains("special", StringComparison.OrdinalIgnoreCase)))
                .Select(m => m.Meta.ModId is { } id ? new KnownMod(m.Folder, id, names[id]!.GetValue<string>(), m.Meta.Version)
                    : new KnownMod(m.Folder, byName[m.Folder].First(), m.Folder, null, ByName: true)).ToList();
        }

        /// <summary>The patches enabled mods bring for Pandora or Nemesis. Those an engine ships itself are left out.</summary>
        public List<Patch> Patches => _patches ??= FindPatches();

        private List<Patch> FindPatches()
        {
            var engines = data.Files.Where(f => f.Key.EndsWith(".exe", StringComparison.Ordinal) && Path.GetFileName(f.Key) is var n &&
                                                (n.StartsWith("nemesis", StringComparison.Ordinal) || n.StartsWith("pandora", StringComparison.Ordinal)))
                .SelectMany(f => f.Value.Select(p => p.Layer)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var list = new List<Patch>();
            foreach (var (rel, providers) in data.Files.OrderBy(f => f.Key, StringComparer.Ordinal))
                if (rel.Split('/') is ["nemesis_engine" or "pandora_engine", "mod", var code, "info.ini"] && providers.Count > 0 && !providers.Any(p => engines.Contains(p.Layer)) &&
                    Bytes(providers[^1]) is { } info)
                    list.Add(new Patch(code, Encoding.UTF8.GetString(info).Split('\n').Select(l => l.Split('=', 2)).FirstOrDefault(l => l.Length == 2 && l[0].Trim() == "name")?[1].Trim() ?? code, rel, providers[^1]));
            return list;
        }

        /// <summary>The first rule that needs records reads them for all. When that took too long, the others do not try again.</summary>
        public List<PluginRecord> Records(string type)
        {
            if (_recordsTooLong) throw new TooLongException();
            try { return (_records ??= ReadRecords()).GetValueOrDefault(type) ?? []; }
            catch (TooLongException) { _recordsTooLong = true; throw; }
        }
        private bool _recordsTooLong;

        private Dictionary<string, List<PluginRecord>> ReadRecords()
        {
            var sigs = _types.Select(EspRecords.Sig).ToHashSet();
            var all = new Dictionary<string, List<PluginRecord>>(StringComparer.Ordinal);
            foreach (var plugin in LoadOrder)
            {
                InTime();
                if (data.Winner(plugin) is not { Loose: true } file) continue;
                if (EspTops.Read(file.FullPath, sigs) is not { } records) { Unreadable.Add(plugin); continue; }
                foreach (var (id, record) in records)
                {
                    if (!all.TryGetValue(record.Signature, out var list)) all[record.Signature] = list = [];
                    list.Add(new PluginRecord(plugin, id, record));
                }
            }
            return all;
        }

        /// <summary>Records a later plugin changed: as the plugin that made them has them, and the one that wins.</summary>
        public IEnumerable<(PluginRecord Own, PluginRecord Wins)> Changed(string type) =>
            from g in Records(type).GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            let own = g.First()
            let wins = g.Last()
            where own != wins && g.Key.EndsWith(":" + own.Plugin, StringComparison.OrdinalIgnoreCase) && !wins.Record.Deleted && !wins.Record.Partial
            select (own, wins);

        public SymptomProof Proof(PluginRecord r, string proof) => new(data.Winner(r.Plugin) is { } w ? Mod(w.Layer) : r.Plugin, r.Plugin, proof);
    }

    /// <summary>The record types a rule reads.</summary>
    private static string[] Types(JsonObject rule) => Text(rule, "check") switch
    {
        "game-setting" => ["GMST"],
        "seq-missing" => ["QUST", "DIAL", "SCEN"],
        "menu-count" => ["QUST"],
        _ => Text(rule, "record") is { Length: 4 } one ? [one] : [],
    };

    /// <summary>A file as the game ships it: in one of the game's own archives.</summary>
    private static bool GamesOwn(Provider p) => !p.Loose && p.Layer == VirtualData.GameLayer;

    private static string Mod(string layer) => layer == VirtualData.GameLayer ? "The game's Data folder" : layer == VirtualData.OverwriteLayer ? "Overwrite" : layer;
    private static SymptomProof Proof(Provider p, string rel, string proof) => new(Mod(p.Layer), rel, proof);
    private static string Name(PluginRecord r) => r.Record.Text(EspRecords.Sig("EDID")) is { Length: > 0 } n ? n : r.Id;
    private static string Say(float? v) => v is { } f ? f.ToString("0.##", CultureInfo.InvariantCulture) : "?";

    /// <summary>Compares the numbers of two versions; a version without a number is never older.</summary>
    private static bool Older(string? version, string than)
    {
        static List<long> N(string s) => Regex.Matches(s, @"\d{1,15}").Select(m => long.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        var (a, b) = (N(version ?? ""), N(than));
        if (a.Count == 0) return false;
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
            if (a.ElementAtOrDefault(i).CompareTo(b.ElementAtOrDefault(i)) is var c and not 0) return c < 0;
        return false;
    }

    private static string Text(JsonNode? n, string key) => n?[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    private static List<string> Strings(JsonNode n, string key) => (n[key] as JsonArray ?? []).Select(x => x?.GetValue<string>()).OfType<string>().ToList();
    private static double Number(JsonNode n, string key, double none = 0) => n[key]?.GetValue<double>() ?? none;
    private static Regex Pattern(JsonNode n, string key) => new(Text(n, key), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // ---------------------------------------------------------------- the answer

    public static JsonObject ToJson(IEnumerable<Symptom> all) => new()
    {
        ["schema"] = Schema,
        ["symptoms"] = new JsonArray([.. all.Select(s => new JsonObject
        {
            ["id"] = s.Id, ["group"] = s.Group, ["title"] = s.Title, ["describe"] = s.Describe, ["words"] = new JsonArray([.. s.Words.Select(w => JsonValue.Create(w))]),
        })]),
    };

    public static JsonObject ToJson(SymptomReport r)
    {
        static JsonArray Findings(List<SymptomFinding> list) => new([.. list.Select(f => new JsonObject
        {
            ["rule"] = f.Rule, ["title"] = f.Title, ["say"] = f.Say, ["do"] = f.Do, ["source"] = f.Source, ["total"] = f.Total,
            ["evidence"] = new JsonArray([.. f.Evidence.Select(e => new JsonObject { ["mod"] = e.Mod, ["file"] = e.File, ["proof"] = e.Proof })]),
        })]);
        static JsonArray Lines(List<(string Rule, string Text)> list) => new([.. list.Select(l => new JsonObject { ["rule"] = l.Rule, ["text"] = l.Text })]);
        return new JsonObject
        {
            ["schema"] = Schema, ["id"] = r.Symptom.Id, ["title"] = r.Symptom.Title, ["describe"] = r.Symptom.Describe,
            ["profile"] = r.Profile, ["taken"] = r.Taken.ToString("s", CultureInfo.InvariantCulture),
            ["found"] = Findings(r.Found), ["possible"] = Findings(r.Possible), ["fine"] = Lines(r.Fine),
            ["unseen"] = new JsonArray([.. r.Symptom.Unseen.Select(u => new JsonObject { ["text"] = u.Text, ["do"] = u.Do })]),
            ["unchecked"] = Lines(r.Unchecked),
        };
    }

    public static string Render(SymptomReport r)
    {
        var sb = new StringBuilder();
        void Findings(List<SymptomFinding> list)
        {
            foreach (var (f, i) in list.Select((f, i) => (f, i + 1)))
            {
                sb.AppendLine().AppendLine($"  {i}. {f.Title}").AppendLine($"     {f.Say}");
                foreach (var e in f.Evidence.Take(ShownInText)) sb.AppendLine($"     - {e.Mod}: {e.File}").AppendLine($"       {e.Proof}");
                if (f.Total > ShownInText) sb.AppendLine($"     - and {f.Total - ShownInText} more{(f.Evidence.Count > ShownInText ? " (--json shows them)" : "")}");
                sb.AppendLine($"     What to do: {f.Do}").AppendLine($"     Known from: {f.Source}");
            }
        }
        // every cause by name first: a short answer shows only the start (McpServer.Shape)
        static string Names(List<SymptomFinding> list) => string.Join("; ", list.Select((f, i) =>
            f.Evidence.Select(e => e.Mod).Distinct().Where(m => !f.Title.Contains(m, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } mods
                ? $"{i + 1}. {f.Title} ({string.Join(", ", mods.Take(3))}{(mods.Count > 3 ? $" and {mods.Count - 3} more" : "")})" : $"{i + 1}. {f.Title}"));
        sb.AppendLine($"{r.Symptom.Title} - profile {r.Profile}").AppendLine(r.Symptom.Describe);
        sb.AppendLine($"In short: {(r.Found.Count == 0 ? "nothing found" : "found: " + Names(r.Found))}{(r.Possible.Count > 0 ? $". Possible, not proven: {Names(r.Possible)}" : r.Found.Count == 0 ? ", and nothing possible" : "")}.{(r.Unchecked.Count > 0 ? $" {r.Unchecked.Count} {(r.Unchecked.Count == 1 ? "thing" : "things")} could not be checked." : "")}");
        sb.AppendLine().AppendLine(r.Found.Count == 0 ? $"FOUND: nothing. No file {(r.Unchecked.Count > 0 ? "Concord could read " : "")}shows a fault that fits." : $"FOUND ({r.Found.Count}): a fault that fits what you see. Repair this first, then look in the game again.");
        Findings(r.Found);
        sb.AppendLine().AppendLine(r.Possible.Count == 0 ? r.Unchecked.Count > 0 ? "POSSIBLE: nothing in what Concord could read." : "POSSIBLE: nothing." : $"POSSIBLE ({r.Possible.Count}): not proven. Try one step at a time, the easiest is first, and look in the game after each step.");
        Findings(r.Possible);
        if (r.Unchecked.Count > 0) sb.AppendLine().AppendLine($"NOT LOOKED AT ({r.Unchecked.Count}): the reason can also be here.");
        foreach (var (_, text) in r.Unchecked) sb.AppendLine("  - " + text);
        sb.AppendLine().AppendLine($"LOOKED AT AND FINE ({r.Fine.Count}):");
        foreach (var (_, text) in r.Fine) sb.AppendLine("  - " + text);
        sb.AppendLine().AppendLine("CANNOT BE SEEN FROM FILES:");
        foreach (var (text, step) in r.Symptom.Unseen) sb.AppendLine("  - " + text).AppendLine("    " + step);
        sb.AppendLine().AppendLine("Concord read files only and changed nothing. It did not see your game, so only the game shows what helped.");
        return sb.ToString();
    }
}
