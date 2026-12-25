using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Formats;
using Concord.Core.Map;
using Concord.Core.Vfs;
using Concord.Core.Xfix;

namespace Concord.Core.Verify;

/// <summary>The checks of rules\symptoms.json that are not about fights: the game's INI files, archives, missing files, faces,
/// texts, quests, the start and the newest save.</summary>
public static partial class Symptoms
{
    /// <summary>A rule that has a text for 'found' proves a fault with each line; the others only name something to try.</summary>
    private static List<SymptomProof> Level(Seen seen, JsonObject rule) => rule["found"] != null ? seen.Found : seen.Possible;

    private static readonly System.Text.RegularExpressions.Regex NotColour = new(@"_(n|msn|s|sk|e|em|m|g|p|h|hh|b|bl|rmaos|cnr)\.dds$|cubemap", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>One value of the game's INI files as the game uses it. A key that is in no file has the game's own default,
    /// which no rule complains about.</summary>
    private static Seen GameIni(Look look, JsonObject rule)
    {
        var (seen, file, key) = (new Seen(), Text(rule, "file"), Text(rule, "key"));
        if (!File.Exists(Path.Combine(GameInis.FolderOf(look.Profile), file)))
        {
            seen.Unchecked = $"The setting {key}: Concord found no {file} for this profile. Start the game once, then look again.";
            return seen;
        }
        var volume = "";
        if (rule["sound"] != null)
        {
            // the game stores a volume as fVal3 and what it is for as uID3; the number behind them is not the same on every PC
            var slot = GameInis.Parse(Path.Combine(GameInis.FolderOf(look.Profile), file)).FirstOrDefault(l => l.Key.StartsWith("uID", StringComparison.OrdinalIgnoreCase) && l.Value == Text(rule, "sound"));
            if (slot.Key == null) return seen;
            (key, volume) = ("fVal" + slot.Key[3..], $" (the volume of {Text(rule, "what")})");
        }
        if (look.Ini(file, key, Text(rule, "section")) is not { } line || line.Value.Split(';')[0].Trim() is not { Length: > 0 } value) return seen;
        var number = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : (double?)null;
        if (Strings(rule, "is").Contains(value, StringComparer.OrdinalIgnoreCase) || rule["below"] != null && number < Number(rule, "below") || rule["above"] != null && number > Number(rule, "above"))
            Level(seen, rule).Add(new SymptomProof(line.Mod, Path.GetFileName(line.File), $"{key} = {value}{volume}"));
        return seen;
    }

    /// <summary>Mods with files of this kind ('names'), or known by their number, that need one of 'needs' (a file, or a plugin
    /// that has to be switched on) and it is not there. With 'plugin' a file counts only while the plugin 'names' catches is on.
    /// Without 'names' and 'mods' the rule is about the list as a whole.</summary>
    private static Seen NeedsFile(Look look, JsonObject rule)
    {
        var seen = new Seen();
        // there, but refused by the game: the rule about that DLL speaks
        if (Strings(rule, "needs").Where(look.Has).ToList() is { Count: > 0 } there) { seen.Skip = !there.Any(look.Works); return seen; }
        if (Text(rule, "names") != "")
        {
            var names = Pattern(rule, "names");
            // one line per mod is enough
            Level(seen, rule).AddRange(look.Data.Files.Where(f => f.Value.Count > 0 && f.Value[^1].Layer != VirtualData.GameLayer && names.Match(f.Key) is { Success: true } m &&
                    (rule["plugin"] == null || look.LoadOrder.Any(p => Path.GetFileNameWithoutExtension(p).Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)))).OrderBy(f => f.Key, StringComparer.Ordinal)
                .DistinctBy(f => f.Value[^1].Layer, StringComparer.OrdinalIgnoreCase).Select(f => Proof(f.Value[^1], f.Key, Text(rule, "why"))));
        }
        else if (rule["mods"] == null) Level(seen, rule).Add(new SymptomProof("Your list", string.Join(", ", Strings(rule, "needs").Select(n => n[(n.LastIndexOf('/') + 1)..])), Text(rule, "why")));
        Level(seen, rule).AddRange(look.Known(rule).Select(m => new SymptomProof(m.Folder, "meta.ini", $"{m.Name}: {Text(rule, "why")}")));
        return seen;
    }

    /// <summary>A file one of these mods brings, and another mod's copy wins.</summary>
    private static Seen FileOwner(Look look, JsonObject rule)
    {
        var seen = new Seen();
        var known = look.Known(rule).Select(m => m.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in Strings(rule, "files"))
            if (look.Data.Files.GetValueOrDefault(Util.Paths.Norm(rel)) is { Count: > 1 } all && !known.Contains(all[^1].Layer) && all.LastOrDefault(p => known.Contains(p.Layer)) is { } own)
                seen.Possible.Add(Proof(all[^1], rel, $"wins here over the file of {Mod(own.Layer)}"));
        return seen;
    }

    /// <summary>Archives of enabled mods the game does not open, because no plugin with their name is switched on. Only those with
    /// files of this kind that nothing else in the list brings.</summary>
    private static Seen ArchiveIdle(Look look, JsonObject rule)
    {
        var (seen, under) = (look.Part = new Seen(), Strings(rule, "under"));
        var open = look.Data.LoadedArchives.Select(a => Path.GetFileName(a.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in look.Profile.EnabledModsLowToHigh())
        {
            if (look.Data.LayerDirs.GetValueOrDefault(mod) is not { } dir || !Directory.Exists(dir)) continue;
            foreach (var path in Directory.EnumerateFiles(dir, "*.bsa").Where(f => !open.Contains(Path.GetFileName(f))).Order(StringComparer.OrdinalIgnoreCase))
            {
                look.InTime();
                var name = Path.GetFileName(path);
                Bsa bsa;
                try { bsa = Bsa.Open(path); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { look.Unread.Add(name); continue; }
                var lost = bsa.Entries.Count(e => under.Any(u => e.Path.StartsWith(u, StringComparison.OrdinalIgnoreCase)) && look.Data.Winner(e.Path) == null);
                if (lost > 0) seen.Possible.Add(new SymptomProof(mod, name, $"{lost} file(s) in it that nothing else in your list has"));
            }
        }
        return seen;
    }

    /// <summary>Archives in the format of the 2011 game.</summary>
    private static Seen ArchiveOld(Look look, JsonObject rule)
    {
        var seen = new Seen();
        Level(seen, rule).AddRange(OldArchives(look).Select(a => new SymptomProof(Mod(a.Layer), Path.GetFileName(a.Path), "packed for the old Skyrim from 2011")));
        return seen;
    }

    private static List<(string Layer, string Path)> OldArchives(Look look) => look.Data.LoadedArchives.Where(a => a.Layer != VirtualData.GameLayer)
        .Where(a => look.Head(new Provider(a.Layer, true, a.Path, null), 8) is [(byte)'B', (byte)'S', (byte)'A', 0, 103 or 104, 0, 0, 0]).Select(a => (a.Layer, a.Path)).ToList();

    /// <summary>Archives of the game itself that lie in its Data folder and that its INI files do not name ('names').</summary>
    private static Seen ArchiveUnlisted(Look look, JsonObject rule)
    {
        var (seen, names) = (new Seen(), Pattern(rule, "names"));
        var lines = new[] { "sResourceArchiveList", "sResourceArchiveList2" }.Select(k => (Key: k, Line: look.Ini("Skyrim.ini", k, "Archive"))).Where(l => l.Line != null).Select(l => (l.Key, l.Line!.Value.Mod, l.Line.Value.File, l.Line.Value.Value)).ToList();
        if (lines.Count == 0) { seen.Unchecked = "Which archives of the game are opened: Concord found no list of them in your game settings."; return seen; }
        var named = lines.SelectMany(l => l.Value.Split(',', StringSplitOptions.TrimEntries)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Level(seen, rule).AddRange(Directory.EnumerateFiles(look.Profile.Instance.DataDir, "Skyrim - *.bsa").Select(f => Path.GetFileName(f)).Where(f => names.IsMatch(f) && !named.Contains(f)).Order(StringComparer.OrdinalIgnoreCase)
            .Select(f => new SymptomProof(lines[^1].Mod, Path.GetFileName(lines[^1].File), $"{lines[^1].Key} does not name {f}, which is in your game folder")));
        return seen;
    }

    /// <summary>A plugin that is switched on and carries the mark of a master file.</summary>
    private static Seen MasterFlag(Look look, JsonObject rule)
    {
        var (seen, plugin) = (new Seen(), Text(rule, "file"));
        if (look.LoadOrder.Contains(plugin, StringComparer.OrdinalIgnoreCase) && look.Data.Winner(plugin) is { } w && look.Head(w, 12) is { Length: 12 } head && (head[8] & 1) != 0)
            seen.Possible.Add(Proof(w, plugin, "is marked as a master file"));
        return seen;
    }

    /// <summary>Records whose mesh is not there ('records'), or with 'textures' the textures those meshes name and are not there
    /// (Missing Assets), and of those only the ones with the colours: how a missing other one looks is not known. What the game's own plugins win is left out: the game ships such leftovers itself.</summary>
    private static Seen MissingFiles(Look look, JsonObject rule)
    {
        var (seen, textures) = (new Seen(), rule["textures"]?.GetValue<bool>() == true);
        var report = MissingAssets.Run(look.Plugins, look.Data, new MissingSettings
        {
            ModelSigs = Text(rule, "records"), CheckNifTextures = textures, CheckTextureSets = textures, CheckFaceGen = false, Careful = true, Step = look.InTime,
        });
        foreach (var p in report.Unreadable.Concat(report.UnreadableNifs)) look.Unread.Add(Path.GetFileName(p));
        if (OldArchives(look).Select(a => Path.GetFileName(a.Path)).ToList() is { Count: > 0 } old)
            seen.Unchecked = $"Files in {Few(old)}: packed for the old Skyrim. Concord counts them as there, but the game may refuse them.";
        // only what is used somewhere: a thing no list, place or person has is never seen
        foreach (var f in report.Findings.Where(f => f.Category.StartsWith("BROKEN", StringComparison.Ordinal) && f.Kind != "Mesh" == textures && !(textures && NotColour.IsMatch(f.Missing))).DistinctBy(f => (f.Winner, f.Missing)))
            seen.Possible.Add(new SymptomProof(look.ModOf(f.Winner), f.Winner, $"{(f.EditorId.Length > 0 ? f.EditorId : f.Sig)}: {f.Missing} is not there{f.Note}"));
        return seen;
    }

    /// <summary>NPCs whose winning record asks for other head parts than the head file that wins has: the game darkens such a face.</summary>
    private static Seen FaceFiles(Look look, JsonObject rule)
    {
        var (seen, heads) = (look.Part = new Seen(), new FaceHeads(look.Data, look.LoadOrder, look.InTime));
        var plugins = look.LoadOrder.DistinctBy(p => p, StringComparer.OrdinalIgnoreCase).ToDictionary(p => p, StringComparer.OrdinalIgnoreCase);
        var unknown = 0;
        foreach (var (rel, providers) in look.Data.Files.Where(f => f.Key.StartsWith(DarkFace.MeshDir, StringComparison.Ordinal) && f.Key.EndsWith(".nif", StringComparison.Ordinal)).OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            look.InTime();
            if (providers.Count == 0 || rel.Split('/') is not [.., var plugin, var file] || !plugins.TryGetValue(plugin, out var master) || file.Length != 12) continue;
            var need = heads.Need($"{file[2..8].ToUpperInvariant()}:{master}");
            var w = providers[^1];
            // the game's own face for the game's own record is the game's business
            if (need.Winner is not { } wins || GamesOwn(w) && XfixLoadOrder.IsOfficial(wins)) continue;
            if (need.Parts == null) unknown++;
            if (need.Parts is not { Count: > 0 }) continue;
            if (heads.Shapes(new FaceCopy(rel, w.Layer, w.Loose, w.FullPath, w.Archive)) is not { Count: > 0 } shapes) { look.Unread.Add(file); continue; }
            if (need.Fits(shapes)) continue;
            seen.Possible.Add(Proof(w, rel, $"made for other head parts than {wins} ({look.ModOf(wins)}) gives this NPC"));
        }
        if (unknown > 0) seen.Unchecked = $"{unknown} face(s) could not be compared: Concord could not read which head these people have.";
        return seen;
    }

    /// <summary>Texts of a menu ('interface/translations') that are missing in the game's language, or stored in a way the game
    /// does not read (it wants UTF-16 with its mark at the start).</summary>
    private static Seen MenuTexts(Look look, JsonObject rule)
    {
        var seen = new Seen();
        if (look.Language is not { } language) { seen.Unchecked = "Which language your game uses: Concord found no sLanguage in your game settings."; return seen; }
        const string under = "interface/translations/", english = "_english.txt";
        foreach (var (rel, providers) in look.Data.Files.Where(f => f.Key.StartsWith(under, StringComparison.Ordinal) && f.Value.Count > 0).OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            var w = providers[^1];
            if (w.Layer == VirtualData.GameLayer || !look.LoadOrder.Any(p => rel.StartsWith($"{under}{Path.GetFileNameWithoutExtension(p)}_", StringComparison.OrdinalIgnoreCase))) continue;
            if (rel.EndsWith($"_{language}.txt", StringComparison.Ordinal))
            {
                if (look.Head(w, 2) is { } head && head is not [0xFF, 0xFE, ..]) seen.Possible.Add(Proof(w, rel, "not stored as UTF-16 LE with a mark at the start"));
            }
            else if (rel.EndsWith(english, StringComparison.Ordinal) && look.LoadOrder.Any(p => Path.GetFileNameWithoutExtension(p).Equals(rel[under.Length..^english.Length], StringComparison.OrdinalIgnoreCase)) &&
                     look.Data.Winner($"{rel[..^english.Length]}_{language}.txt") == null)
                seen.Possible.Add(Proof(w, rel, $"there is no copy for your language ({language})"));
        }
        return seen;
    }

    /// <summary>Plugins that keep their texts in separate files, and those for the game's language are not there.</summary>
    private static Seen PluginTexts(Look look, JsonObject rule)
    {
        var seen = new Seen();
        if (look.Language is not { } language) { seen.Unchecked = "Which language your game uses: Concord found no sLanguage in your game settings."; return seen; }
        foreach (var plugin in look.LoadOrder)
        {
            if (look.Data.Winner(plugin) is not { Loose: true } file || file.Layer == VirtualData.GameLayer || look.Head(file, 12) is not { Length: 12 } head) continue;
            if ((BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8)) & 0x80) == 0) continue;
            var rel = $"strings/{Path.GetFileNameWithoutExtension(plugin)}_{language}.strings";
            if (look.Data.Winner(rel) == null) Level(seen, rule).Add(Proof(file, plugin, $"{rel} is not there"));
        }
        return seen;
    }

    /// <summary>Quests that start by themselves and have dialogue or scenes, in a plugin whose list of such quests (seq\NAME.seq) is
    /// not there or does not name them. Which quests belong there is xEdit's rule: new in the plugin, or switched on by it.</summary>
    private static Seen SeqMissing(Look look, JsonObject rule)
    {
        var (seen, dnam) = (new Seen(), EspRecords.Sig("DNAM"));
        bool Starts(PluginRecord q) => q.Record.Sub(dnam) is { Length: >= 2 } d && (d.Span[0] & 1) != 0;
        var talks = new[] { ("DIAL", EspRecords.Sig("QNAM")), ("SCEN", EspRecords.Sig("PNAM")) }.SelectMany(t => look.Records(t.Item1).Where(r => r.Record.Sub(t.Item2) is { Length: >= 4 })
            .Select(r => (r.Plugin, Quest: BinaryPrimitives.ReadUInt32LittleEndian(r.Record.Sub(t.Item2)!.Value.Span)))).ToHashSet();
        var (before, quests) = (new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase), new List<PluginRecord>());
        foreach (var q in look.Records("QUST"))
        {
            if (Starts(q) && !before.GetValueOrDefault(q.Id) && !q.Record.Deleted && talks.Contains((q.Plugin, q.Record.FormId))) quests.Add(q);
            before[q.Id] = Starts(q);
        }
        foreach (var g in quests.GroupBy(q => q.Plugin, StringComparer.OrdinalIgnoreCase))
        {
            if (look.Data.Winner(g.Key) is not { Layer: not VirtualData.GameLayer }) continue;
            var rel = $"seq/{Path.GetFileNameWithoutExtension(g.Key)}.seq";
            var list = look.Data.Winner(rel) is { } file ? look.Bytes(file) : [];
            if (list == null) continue;
            var listed = Enumerable.Range(0, list.Length / 4).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(list.AsSpan(4 * i))).ToHashSet();
            if (g.Where(q => !listed.Contains(q.Record.FormId)).ToList() is { Count: > 0 } lost)
                seen.Possible.Add(look.Proof(lost[0], $"{Few(lost.Select(Name).ToList())}: {(list.Length == 0 ? $"{rel} is not there" : $"not in {rel}")}"));
        }
        return seen;
    }

    /// <summary>Archives the game's INI files name and that are nowhere in the list, by name ('names').</summary>
    private static Seen IniArchives(Look look, JsonObject rule)
    {
        var (seen, names) = (new Seen(), Pattern(rule, "names"));
        foreach (var key in new[] { "sResourceArchiveList", "sResourceArchiveList2" })
            if (look.Ini("Skyrim.ini", key, "Archive") is { } line)
                Level(seen, rule).AddRange(line.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(a => names.IsMatch(a) && look.Data.Winner(a) == null)
                    .Select(a => new SymptomProof(line.Mod, Path.GetFileName(line.File), $"{key} names {a}, which is not there")));
        return seen;
    }

    /// <summary>A mod's list of keys (controlmap.txt). The game added a block to it in 1.6.1130: a list for the other side of that
    /// version has one block too few or too many. A line without words parts two blocks.</summary>
    private static Seen KeyList(Look look, JsonObject rule)
    {
        const string rel = "interface/controls/pc/controlmap.txt";
        var seen = new Seen();
        if (look.Data.Winner(rel) is not { } w || w.Layer == VirtualData.GameLayer || look.Bytes(w) is not { } bytes) return seen;
        if (SkseDlls.Versions(look.Profile.Instance).Runtime is not { } runtime) { seen.Unchecked = "Whether the list of keys fits your game: Concord found no SkyrimSE.exe with a version."; return seen; }
        var (blocks, open) = (0, false);
        foreach (var line in System.Text.Encoding.Latin1.GetString(bytes).Split('\n').Select(l => l.Trim()).Where(l => !l.StartsWith("//", StringComparison.Ordinal)))
        {
            if (line.Length > 0 && !open) blocks++;
            open = line.Length > 0;
        }
        var need = Older(runtime, "1.6.1130") ? 17 : 18;
        if (blocks is 17 or 18 && blocks != need) seen.Possible.Add(Proof(w, rel, $"{blocks} blocks of keys. Your game {runtime} has {need}"));
        return seen;
    }

    /// <summary>A file the game writes beside SkyrimSE.exe that covers what a mod's file ('covers') says.</summary>
    private static Seen GameFile(Look look, JsonObject rule)
    {
        var (seen, name) = (new Seen(), Text(rule, "file"));
        if (File.Exists(Path.Combine(look.Profile.Instance.GamePath, name)) && look.Data.Winner(Text(rule, "covers")) is { Layer: not VirtualData.GameLayer } w)
            seen.Possible.Add(Proof(w, Text(rule, "covers"), $"{name} in your game folder covers this file"));
        return seen;
    }

    /// <summary>How many quests of the list carry a script made from 'script' (a menu of the Mod Configuration Menu).</summary>
    private static Seen MenuCount(Look look, JsonObject rule)
    {
        var (seen, parents) = (new Seen(), new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase));
        string? Parent(string script)
        {
            if (parents.TryGetValue(script, out var known)) return known;
            try { return parents[script] = look.Data.Winner($"scripts/{script}.pex") is { } w && look.Bytes(w) is { } b ? Pex.Parse(b).Parent : null; }
            catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException) { return parents[script] = null; }
        }
        bool Menu(string script)
        {
            for (var i = 0; i < 10 && Parent(script) is { } p; i++, script = p)
                if (p.Equals(Text(rule, "script"), StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        var menus = look.Records("QUST").GroupBy(q => q.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.Last())
            .Where(q => !q.Record.Deleted && (EspVmad.Vmad(q.Record.Body.ToArray()) ?? []).Any(Menu)).ToList();
        if (menus.Count > Number(rule, "above"))
            seen.Possible.Add(new SymptomProof("Your list", $"{menus.Select(m => m.Plugin).Distinct(StringComparer.OrdinalIgnoreCase).Count()} plugins", $"up to {menus.Count} menus want a place"));
        return seen;
    }

    /// <summary>What 'concord wontstart' says, in its own words and with its own steps.</summary>
    private static Seen CannotStart(Look look, JsonObject rule)
    {
        var seen = new Seen();
        var report = WontStart.Run(look.Profile, look.Start);
        foreach (var f in report.Findings.Where(f => f.Severity != WontStart.Unknown))
            seen.Direct.Add((f.Severity == WontStart.Stops, new SymptomFinding($"start-{f.Check}", f.Title, f.What, f.Do, f.Link ?? Text(rule, "source"),
                f.Plugins.Count == 0 && f.Mod is { } mod ? [new SymptomProof(mod, "", "Concord's start check names this mod")]
                    : f.Plugins.Take(Shown).Select(p => new SymptomProof(p.Mod ?? "Not in your list", p.Plugin, "Concord's start check names this file")).ToList(), Math.Max(f.Plugins.Count, f.Mod == null ? 0 : 1))));
        if (report.Findings.Where(f => f.Severity == WontStart.Unknown).Select(f => f.Title).ToList() is { Count: > 0 } unknown) seen.Unchecked = string.Join(" ", unknown);
        return seen;
    }

    /// <summary>Plugins the newest save was made with and this list does not load.</summary>
    private static Seen SavePlugins(Look look, JsonObject rule)
    {
        var seen = new Seen();
        var folder = CoSave.SavesFolder(look.Profile);
        var newest = Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*.ess").MaxBy(f => f.LastWriteTimeUtc) : null;
        if (newest == null) { seen.Unchecked = "Your newest save: Concord found none for this profile."; return seen; }
        SaveRow save;
        try { save = SaveList.Read(newest.FullName, plugins: true); }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or SaveHealth.ParseException)
        {
            seen.Unchecked = $"Your newest save {newest.Name}: Concord cannot read this file to its end, so it does not know which plugins it was made with.";
            return seen;
        }
        var have = look.LoadOrder.ToHashSet(StringComparer.OrdinalIgnoreCase);
        seen.Possible.AddRange((save.Plugins ?? []).Concat(save.LightPlugins ?? []).Where(p => !have.Contains(p)).Select(p => new SymptomProof("Your newest save", newest.Name, $"was made with {p}, which your list does not load now")));
        return seen;
    }
}
