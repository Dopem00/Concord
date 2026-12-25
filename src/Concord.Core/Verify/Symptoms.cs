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

namespace Concord.Core.Verify;

/// <summary>One symptom of rules\symptoms.json: what a player sees, the words they search with, its rules in the order of the
/// steps to take, and what no file can show.</summary>
public sealed record Symptom(string Id, string Title, string Describe, List<string> Words, List<JsonObject> Rules, List<(string Text, string Do)> Unseen);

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
public static class Symptoms
{
    public const string Schema = "concord-symptom/1";
    /// <summary>Lines of proof a finding carries; Total says how many there are.</summary>
    private const int Shown = 20, ShownInText = 5;

    /// <summary>Tests point this at their own file (null = rules\symptoms.json beside concord.exe).</summary>
    public static string? FileOverride { get; set; }

    public static List<Symptom> Load()
    {
        var file = FileOverride ?? Path.Combine(Rules.Dir(), "symptoms.json");
        try
        {
            var root = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) : null;
            return (root?["symptoms"] as JsonArray ?? []).OfType<JsonObject>().Select(s => new Symptom(Text(s, "id"), Text(s, "title"), Text(s, "describe"), Strings(s, "words"),
                (s["rules"] as JsonArray ?? []).OfType<JsonObject>().ToList(),
                (s["unseen"] as JsonArray ?? []).OfType<JsonObject>().Select(u => (Text(u, "text"), Text(u, "do"))).ToList())).ToList();
        }
        catch (System.Text.Json.JsonException e) { throw new InvalidDataException($"{file}: not valid JSON ({e.Message})"); }
    }

    // small words count for nothing; every way to say no is one word, and so is every kind of NPC
    private static readonly HashSet<string> Skip = [.. "a an the my me i im is am are be been was were it its she they them their this that these those there here to of in on at with and or but so just some any all one do does doing did will would when while if then".Split(' ')];
    private static readonly HashSet<string> Not = [.. "not no never none nobody noone cant cannot wont dont doesnt didnt wouldnt isnt arent aint refuse refuses".Split(' ')];
    private static readonly HashSet<string> Npc = [.. "npc npcs enemy enemies foe foes bandit bandits guard guards follower followers companion companions people everyone everybody someone anyone".Split(' ')];

    /// <summary>A player's sentence as its words without apostrophes and endings: "won't attack" and "not attacking" are the same.
    /// The window's search (web/full/fixit/symptom.js) has the same rule and lists.</summary>
    private static HashSet<string> Keys(string said) =>
        Regex.Split(Regex.Replace(said.ToLowerInvariant(), "['’‘`´]", ""), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0 && !Skip.Contains(w) && !Regex.IsMatch(w, "^h[ei][sm]?$"))
            .Select(w => Not.Contains(w) ? "not" : Npc.Contains(w) ? "npc"
                : Regex.Replace(Regex.Replace(Regex.Replace(Regex.Replace(w, "^(.{3,})(?:ing|ed)$", "$1"), "^(.{2,}[^s])s$", "$1"), @"([^aeiou])\1$", "$1"), "^(.{3,})e$", "$1")).ToHashSet();

    /// <summary>The symptom with this id, title or search word, else the only one that has every word said; null when none or
    /// more than one has.</summary>
    public static Symptom? Find(IEnumerable<Symptom> all, string said)
    {
        said = said.Trim();
        var list = all.ToList();
        if (list.FirstOrDefault(s => s.Words.Append(s.Id).Append(s.Title).Contains(said, StringComparer.OrdinalIgnoreCase)) is { } same) return same;
        var keys = Keys(said);
        var fit = keys.Count == 0 ? [] : list.Where(s => keys.IsSubsetOf(Keys(string.Join(' ', s.Words.Append(s.Title).Append(s.Describe))))).ToList();
        return fit.Count == 1 ? fit[0] : null;
    }

    // ---------------------------------------------------------------- the checks

    /// <summary>What a rule saw: lines that prove a fault, lines worth a try, why it could not look, or that another rule of the
    /// table already speaks for it.</summary>
    private sealed class Seen
    {
        public List<SymptomProof> Found = [], Possible = [];
        public string? Unchecked;
        public bool Skip;
    }

    private static readonly Dictionary<string, Func<Look, JsonObject, Seen>> Checks = new(StringComparer.Ordinal)
    {
        ["animation-events"] = AnimationEventsLost,
        ["animation-files"] = AnimationFiles,
        ["engine-missing"] = EngineMissing,
        ["engine-patches"] = EnginePatches,
        ["game-setting"] = GameSetting,
        ["ini-command"] = IniCommand,
        ["ini-value"] = IniValue,
        ["mods"] = KnownMods,
        ["record-list-lost"] = RecordListLost,
        ["record-numbers-zero"] = RecordNumbersZero,
        ["same-mod"] = SameMod,
        ["skse-refused"] = SkseRefused,
    };

    public static SymptomReport Run(Symptom symptom, Profile profile, VirtualData data)
    {
        var look = new Look(profile, data, symptom.Rules);
        var report = new SymptomReport(symptom, profile.Name, DateTime.Now, [], [], [], []);
        foreach (var rule in symptom.Rules)
        {
            var (id, check) = (Text(rule, "id"), Text(rule, "check"));
            if (!Checks.TryGetValue(check, out var run)) throw new InvalidDataException($"symptoms.json: rule '{id}' names the check '{check}', which Concord does not have");
            look.Unread.Clear();
            Seen seen;
            try { seen = run(look, rule); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                seen = new Seen { Unchecked = $"\"{Text(rule, "title")}\": not looked at. A file it needs is open in another program, or Windows does not let Concord read it." };
            }
            // a file nobody could read is no proof that all is well
            if (look.Unread.Count > 0) seen.Unchecked ??= $"\"{Text(rule, "title")}\": {look.Unread.Count} file(s) could not be read: {Few(look.Unread)}.";
            var halfRead = look.Unreadable.Count > 0 && (Text(rule, "record") != "" || Text(rule, "check") == "game-setting");
            foreach (var (level, lines, list) in new[] { ("found", seen.Found, report.Found), ("possible", seen.Possible, report.Possible) })
                if (lines.Count > 0)
                    list.Add(new SymptomFinding(id, Text(rule, "title"), Text(rule[level], "say"), Text(rule[level], "do"), Text(rule, "source"), lines.Take(Shown).ToList(), lines.Count));
            if (seen.Unchecked != null) report.Unchecked.Add((id, seen.Unchecked));
            else if (!seen.Skip && !halfRead && seen.Found.Count + seen.Possible.Count == 0) report.Fine.Add((id, Text(rule, "fine")));
        }
        if (look.Unreadable.Count > 0)
            report.Unchecked.Add(("plugins", $"{look.Unreadable.Count} plugin file(s) could not be read: {Few(look.Unreadable)}. What they do to races, combat styles and the combat reach is not known."));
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
                seen.Found.Add(Proof(winner, rel, $"{body}: {left} of {had} animations with a hit are left"));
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

    /// <summary>Enabled mods known by their Nexus number: 'below' a version, or between 'min' and 'max' different ones.</summary>
    private static Seen KnownMods(Look look, JsonObject rule)
    {
        var seen = new Seen();
        var mods = look.Known(rule);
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
        var (runtime, skse) = SkseDlls.Versions(look.Profile.Instance);
        if (runtime == null) { seen.Unchecked = "Whether your combat plugins fit the game: Concord found no SkyrimSE.exe with a version."; return seen; }
        foreach (var (rel, providers) in ours)
            if (look.Bytes(providers[^1]) is not { } dll) continue;
            else if (SkseDll.Read(dll) is not { } header) look.Unread.Add(Path.GetFileName(rel));
            else if (SkseDlls.Judge(header, runtime, skse) is { Verdict: "refused" } v)
                seen.Possible.Add(Proof(providers[^1], rel, v.Why));
        return seen;
    }

    private static Seen IniValue(Look look, JsonObject rule)
    {
        var (seen, rel, key) = (new Seen(), Text(rule, "file"), Text(rule, "key"));
        if (look.Data.Winner(rel) is not { Loose: true } winner || !File.Exists(winner.FullPath)) return seen;
        foreach (var s in GameInis.Parse(winner.FullPath).Where(s => !s.Duplicate && s.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
            if (double.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v < Number(rule, "below"))
                seen.Possible.Add(Proof(winner, rel, $"{s.Key} = {s.Value}"));
        return seen;
    }

    /// <summary>A console command in the game's INI files: the last file that has the key wins, as in the game.</summary>
    private static Seen IniCommand(Look look, JsonObject rule)
    {
        var (seen, key, commands) = (new Seen(), Text(rule, "key"), Strings(rule, "commands"));
        var folder = GameInis.FolderOf(look.Profile);
        var files = new[] { "skyrim.ini", "skyrimcustom.ini" }.Select(n => (Mod: folder == look.Profile.Path ? "Your profile" : "Your game settings", File: Path.Combine(folder, n)))
            .Concat(look.LoadOrder.Select(p => look.Data.Winner(Path.ChangeExtension(p, ".ini"))).Where(w => w is { Loose: true }).Select(w => (Mod: Mod(w!.Layer), File: w.FullPath)));
        (string Mod, string File, string Value)? last = null;
        foreach (var (mod, file) in files.Where(f => File.Exists(f.File)))
            // the whole line: a ';' here parts two commands, where GameInis.Parse would take it for a comment
            if (File.ReadLines(file).Select(l => l.Split('=', 2)).FirstOrDefault(l => l.Length == 2 && l[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) is { } line)
                last = (mod, file, line[1].Trim());
        if (last is { } l && l.Value.Split([';', ',', ' ', '	', '"'], StringSplitOptions.RemoveEmptyEntries).Any(w => commands.Contains(w, StringComparer.OrdinalIgnoreCase)))
            seen.Found.Add(new SymptomProof(l.Mod, Path.GetFileName(l.File), $"{key} = {l.Value}"));
        return seen;
    }

    /// <summary>A record whose winner has none of the parts (a race's attacks) that the plugin it comes from gives it.</summary>
    private static Seen RecordListLost(Look look, JsonObject rule)
    {
        var (seen, part) = (new Seen(), EspRecords.Sig(Text(rule, "part")));
        foreach (var (own, wins) in look.Changed(Text(rule, "record")))
            if (own.Record.Subs().Count(s => s.Sig == part) is > 0 and var had && wins.Record.Subs().All(s => s.Sig != part))
                seen.Found.Add(look.Proof(wins, $"{Name(own)}: 0 {Text(rule, "what")} here, {had} in {own.Plugin}"));
        return seen;
    }

    /// <summary>Numbers of a record that its own plugin has above 0 and the winner sets to 0. All of them 0 = found, some = possible.</summary>
    private static Seen RecordNumbersZero(Look look, JsonObject rule)
    {
        var (seen, part) = (new Seen(), EspRecords.Sig(Text(rule, "part")));
        var numbers = (rule["numbers"] as JsonObject ?? []).Select(n => (At: int.Parse(n.Key, CultureInfo.InvariantCulture) * 4, Name: n.Value!.GetValue<string>())).ToList();
        foreach (var (own, wins) in look.Changed(Text(rule, "record")))
        {
            if (own.Record.Sub(part) is not { } before || wins.Record.Sub(part) is not { } now) continue;
            float? At(ReadOnlyMemory<byte> d, int at) => at + 4 <= d.Length ? BinaryPrimitives.ReadSingleLittleEndian(d.Span[at..]) : null;
            if (!numbers.Any(n => At(before, n.At) > 0 && At(now, n.At) is <= 0)) continue;
            var line = look.Proof(wins, $"{Name(own)}: " + string.Join(", ", numbers.Select(n => $"{n.Name} {Say(At(now, n.At))} (in {own.Plugin}: {Say(At(before, n.At))})")));
            (numbers.All(n => At(now, n.At) is <= 0) ? seen.Found : seen.Possible).Add(line);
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
        private readonly HashSet<string> _types = rules.SelectMany(r => new[] { Text(r, "record"), Text(r, "check") == "game-setting" ? "GMST" : "" }).Where(t => t.Length == 4).ToHashSet();

        public byte[]? Bytes(Provider p) => Read(p, (b, e) => b.Read(e), File.ReadAllBytes);

        public byte[]? Head(Provider p, int count) => Read(p, (b, e) => b.ReadHead(e, count), path =>
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var head = new byte[count];
            return head[..fs.ReadAtLeast(head, count, false)];
        });

        private byte[]? Read(Provider p, Func<Bsa, BsaEntry, byte[]> packed, Func<string, byte[]> loose)
        {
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
        public List<KnownMod> Known(JsonObject rule)
        {
            var names = rule["mods"] as JsonObject ?? [];
            _mods ??= profile.EnabledModsLowToHigh().Where(m => Directory.Exists(data.LayerDirs.GetValueOrDefault(m))).Select(m => (m, ModMeta.Read(data.LayerDirs[m]))).ToList();
            var byName = names.ToLookup(n => n.Value!.GetValue<string>(), n => n.Key, StringComparer.OrdinalIgnoreCase);
            return _mods.Where(m => m.Meta.ModId == null ? byName.Contains(m.Folder) : names.ContainsKey(m.Meta.ModId) &&
                                    (m.Meta.GameName == null || m.Meta.GameName.Equals("SkyrimSE", StringComparison.OrdinalIgnoreCase) || m.Meta.GameName.Contains("special", StringComparison.OrdinalIgnoreCase)))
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

        public List<PluginRecord> Records(string type) => (_records ??= ReadRecords()).GetValueOrDefault(type) ?? [];

        private Dictionary<string, List<PluginRecord>> ReadRecords()
        {
            var sigs = _types.Select(EspRecords.Sig).ToHashSet();
            var all = new Dictionary<string, List<PluginRecord>>(StringComparer.Ordinal);
            foreach (var plugin in LoadOrder)
            {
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
            ["id"] = s.Id, ["title"] = s.Title, ["describe"] = s.Describe, ["words"] = new JsonArray([.. s.Words.Select(w => JsonValue.Create(w))]),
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
        sb.AppendLine($"{r.Symptom.Title} - profile {r.Profile}").AppendLine(r.Symptom.Describe);
        sb.AppendLine().AppendLine(r.Found.Count == 0 ? "FOUND: nothing. No file shows a fault that fits." : $"FOUND ({r.Found.Count}): a fault that fits what you see. Repair this first, then try one fight.");
        Findings(r.Found);
        sb.AppendLine().AppendLine(r.Possible.Count == 0 ? "POSSIBLE: nothing." : $"POSSIBLE ({r.Possible.Count}): not proven. Try one step at a time, the easiest is first, and try one fight after each step.");
        Findings(r.Possible);
        sb.AppendLine().AppendLine($"LOOKED AT AND FINE ({r.Fine.Count}):");
        foreach (var (_, text) in r.Fine) sb.AppendLine("  - " + text);
        sb.AppendLine().AppendLine("CANNOT BE SEEN FROM FILES:");
        foreach (var (_, text) in r.Unchecked) sb.AppendLine("  - " + text);
        foreach (var (text, step) in r.Symptom.Unseen) sb.AppendLine("  - " + text).AppendLine("    " + step);
        sb.AppendLine().AppendLine("Concord read files only and changed nothing. It did not see your game, so only a fight shows what helped.");
        return sb.ToString();
    }
}
