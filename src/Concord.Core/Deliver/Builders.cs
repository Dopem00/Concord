using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Deliver;

/// <summary>What one builder produced: files written (relative to the config mod), items it delivered, items it could
/// not (with why), and notes for the report.</summary>
public sealed class BuildResult
{
    public List<string> Files { get; } = [];
    public List<DeliveryItem> Delivered { get; } = [];
    public List<(DeliveryItem Item, string Why)> Failed { get; } = [];
    public List<string> Notes { get; } = [];
}

/// <summary>JSON numbers that keep their type: a float stays a float in the text ("10.0", not "10") - a whole double
/// would otherwise be written like an integer, changing the value's type for the reader.</summary>
public static class JsonNumber
{
    public static JsonNode Float(double d)
    {
        if (double.IsFinite(d) && Math.Abs(d) < 7.9e27 && d == Math.Floor(d)) return JsonValue.Create(decimal.Round((decimal)d, 0) + 0.0m);
        return JsonValue.Create(d);
    }
}

public static class Builders
{
    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n",
    };

    // ------------------------------------------------------------------ MCM Memory
    private static List<McmMemProfile> Own(McmMemoryState mem) =>
        mem.Profiles.Where(p => !p.Name.StartsWith("Concord", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>The player's MCM Memory profile the delivery starts from: the active one, else the fullest.</summary>
    private static McmMemProfile? Basis(McmMemoryState mem)
    {
        var user = Own(mem);
        return user.FirstOrDefault(p => p.Name.Equals(mem.Active, StringComparison.OrdinalIgnoreCase))
               ?? user.OrderByDescending(p => p.Entries.Count).FirstOrDefault();
    }

    /// <summary>Every live file these items are built from, looked at before the builders read them ('install' looks again).</summary>
    public static void LookAt(FreshLook look, VirtualData v, McmMemoryState mem, List<DeliveryItem> items, DeliveryOptions opt,
        IEnumerable<string> removals, string iniFolder)
    {
        foreach (var rel in items.Where(i => i.Route == "config").Select(i => i.S.Row.File!).Concat(removals)) look.Data(v, rel, opt.ConfigModName);
        foreach (var ini in items.Where(i => i.Route == "game-ini").Select(i => i.S.Row.File!)) look.File(ini, Path.Combine(iniFolder, ini));
        if (!opt.UseMcmMemory || !items.Any(i => i.Route == "mcm-memory")) return;
        look.Data(v, McmMemoryState.SettingsRel, opt.ConfigModName);
        // the one it starts from, and the others: an option it lacks is copied from them
        foreach (var p in Own(mem)) look.File($"MCM Memory profile '{p.Name}'", p.FullPath);
    }

    /// <summary>A NEW MCM Memory profile = a deep copy of the user's live profile (the active one, else the fullest of
    /// theirs) with only the decided values changed. Entries the base lacks but another of the user's profiles captured
    /// are copied in (identity exact). Default / Optimized / every existing profile stay untouched. Also writes
    /// MCMMemory\Settings.json = the user's settings with this profile active.</summary>
    public static BuildResult McmMemory(McmMemoryState mem, List<DeliveryItem> items, string outRoot, DeliveryOptions opt, Func<string, string> tr)
    {
        var res = new BuildResult();
        var work = items.Where(i => i.Route == "mcm-memory").ToList();
        var basis = Basis(mem);
        if (basis == null)
        {
            foreach (var w in work) res.Failed.Add((w, "no MCM Memory profile of the user to build from"));
            return res;
        }
        if (work.Count == 0) { res.Notes.Add("MCM Memory: nothing to change"); return res; }
        var root = (JsonObject)basis.Root.DeepClone();
        var settings = root["settings"] as JsonArray ?? throw new InvalidDataException("profile has no settings array");
        var entries = settings.OfType<JsonObject>().Select(o => new McmMemEntry { Raw = o }).ToList();
        var mods = root["mods"] as JsonArray;
        var touched = new HashSet<JsonObject>(ReferenceEqualityComparer.Instance);
        int added = 0;

        // every entry of the option: repeated recordings, and its copy on the menu's start view (both are restored, so both
        // must hold the decided value)
        List<McmMemEntry> FindIn(List<McmMemEntry> list, SettingRow r)
        {
            var script = r.Menu;
            var cands = list.Where(e => !e.Command && e.Script.Equals(script, StringComparison.OrdinalIgnoreCase)).ToList();
            if (!string.IsNullOrEmpty(r.State))
            {
                var s = cands.Where(e => e.State.Equals(r.State, StringComparison.OrdinalIgnoreCase)).ToList();
                if (s.Count > 0) return s;
            }
            var nl = McmMemoryState.Norm(r.RawLabel ?? r.Label, tr);
            var np = McmMemoryState.Norm(r.RawPage ?? r.Page, tr);
            var options = McmMemoryState.Options(cands.Where(e => McmMemoryState.Norm(e.Label, tr) == nl),
                e => McmMemoryState.Norm(e.Page, tr), e => e.OptionIndex);
            if (np.Length > 0) options = options.Where(o => o.Any(e => McmMemoryState.Norm(e.Page, tr) == np)).ToList();
            return r.Index < options.Count ? options[r.Index] : [];
        }

        foreach (var item in work)
        {
            var r = item.S.Row;
            var found = FindIn(entries, r);
            if (found.Count == 0)
            {
                // captured in another of the user's profiles: copy its entries (and its mod registration) in
                var src = Own(mem).Where(p => p != basis).Select(p => (P: p, E: FindIn(p.Entries, r))).FirstOrDefault(x => x.E.Count > 0);
                if (src.E == null || src.E.Count == 0) { res.Failed.Add((item, "no MCM Memory entry for this option in any of the user's profiles")); continue; }
                foreach (var se in src.E)
                {
                    var copy = (JsonObject)se.Raw.DeepClone();
                    settings.Add(copy);
                    var e = new McmMemEntry { Raw = copy };
                    entries.Add(e);
                    found.Add(e);
                    added++;
                    if (mods != null && !mods.OfType<JsonArray>().Any(m => (string?)m[0] == e.ModId) &&
                        src.P.Root["mods"] is JsonArray sm && sm.OfType<JsonArray>().FirstOrDefault(m => (string?)m[0] == e.ModId) is { } reg)
                        mods.Add(reg.DeepClone());
                }
            }
            // SetValue checks before it writes; every copy is tried and the written ones are recorded for the self-check
            var results = found.Select(e => (E: e, Why: SetValue(e, r, item.S.Final!))).ToList();
            foreach (var x in results.Where(x => x.Why == null)) touched.Add(x.E.Raw);
            if (results.FirstOrDefault(x => x.Why != null).Why is { } why)
            {
                res.Failed.Add((item, results.Any(x => x.Why == null) ? $"{why} (written to {results.Count(x => x.Why == null)} of {results.Count} copies)" : why));
                continue;
            }
            res.Delivered.Add(item);
        }

        var rel = $"SKSE/Plugins/MCMMemory/Profiles/{opt.ProfileName}.json";
        Write(outRoot, rel, root.ToJsonString(Pretty));
        res.Files.Add(rel);
        // the user's MCM Memory settings with the new profile active (automatic restore keeps the user's own choice)
        var st = mem.Settings != null ? (JsonObject)mem.Settings.DeepClone() : new JsonObject();
        st["activeProfile"] = opt.ProfileName;
        Write(outRoot, "SKSE/Plugins/MCMMemory/Settings.json", st.ToJsonString(Pretty));
        res.Files.Add("SKSE/Plugins/MCMMemory/Settings.json");

        // verify: re-read; every delivered entry holds its value; every other entry of the base is unchanged
        var back = JsonNode.Parse(File.ReadAllText(Path.Combine(outRoot, rel)))!["settings"]!.AsArray();
        var baseCount = (basis.Root["settings"] as JsonArray)?.Count ?? 0;
        if (back.Count != baseCount + added) res.Notes.Add($"VERIFY FAILED: {back.Count} entries, expected {baseCount} + {added}");
        var original = (basis.Root["settings"] as JsonArray)!;
        for (var i = 0; i < baseCount; i++)
            if (!touched.Contains((JsonObject)settings[i]!) && original[i]!.ToJsonString() != back[i]!.ToJsonString())
            { res.Notes.Add($"VERIFY FAILED: entry {i} changed although it was not decided"); break; }
        res.Notes.Insert(0, $"MCM Memory: profile '{opt.ProfileName}' built from '{basis.Name}' ({baseCount} entries): {res.Delivered.Count} values set, " +
                            $"{added} entries copied in from the user's other profiles, {res.Failed.Count} not possible");
        return res;
    }

    /// <summary>Writes the value in the entry's own JSON type; null = done, else why not.</summary>
    private static string? SetValue(McmMemEntry e, SettingRow r, string final)
    {
        var raw = e.Raw;
        var old = raw["value"];
        bool IsIntJson() => old is JsonValue v && v.GetValueKind() == JsonValueKind.Number && !v.ToJsonString().Contains('.');
        switch (e.Control)
        {
            case "option":
                if (SettingDecisions.Bool(final) is not { } b) return $"'{final}' is not on / off";
                raw["value"] = old is JsonValue ov && ov.GetValueKind() == JsonValueKind.Number ? JsonNumber.Float(b ? 1 : 0) : JsonValue.Create(b);
                return null;
            case "slider":
                if (SettingDecisions.Num(final) is not { } d) return $"'{final}' is not a number";
                raw["value"] = IsIntJson() && d == Math.Floor(d) ? JsonValue.Create((long)d) : JsonNumber.Float(d);
                return null;
            case "keymap":
                var k = final.Equals("unbound", StringComparison.OrdinalIgnoreCase) ? -1 : (int?)SettingDecisions.Num(final);
                if (k == null) return $"'{final}' is not a key code";
                raw["value"] = IsIntJson() ? JsonValue.Create(k.Value) : JsonNumber.Float(k.Value);
                return null;
            case "menu":
                if (SettingDecisions.MenuIndex(r, final) is not { } idx) return $"menu choice '{final}' is unknown for this option (give the index)";
                raw["value"] = IsIntJson() ? JsonValue.Create(idx) : JsonNumber.Float(idx);
                if (r.RawChoices is { } rc && idx < rc.Count) raw["valueText"] = rc[idx];
                else if (r.Choices is { } ch && idx < ch.Count) raw["valueText"] = ch[idx];
                else raw.Remove("valueText");
                return null;
            case "cycle":
            case "input":
                raw["value"] = final;
                return null;
            case "color":
                var hex = final.Trim().TrimStart('#');
                if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var c) && !int.TryParse(final, out c))
                    return $"'{final}' is not a colour";
                raw["value"] = IsIntJson() ? JsonValue.Create(c) : JsonNumber.Float(c);
                return null;
            default:
                return $"MCM Memory control type '{e.Control}' is not written by Concord";
        }
    }

    // ------------------------------------------------------------------ MCM Recorder
    /// <summary>An MCM Recorder recording (Data\McmRecorder\&lt;name&gt;.json + one step file per menu): options are found by
    /// the menu's own (raw) mod name, page and label, the Nth match by "index". Built from the format in MCM Recorder's
    /// source (McmRecorder_Player.psc); options never captured by MCM Memory carry Concord's static reading of the menu,
    /// so a few may not be found - MCM Recorder then reports them, and they are on the manual list too.</summary>
    public static BuildResult McmRecorder(List<DeliveryItem> items, string outRoot, DeliveryOptions opt)
    {
        var res = new BuildResult();
        var work = items.Where(i => i.Route == "mcm-recorder").ToList();
        if (work.Count == 0) return res;
        var n = 0;
        foreach (var g in work.GroupBy(i => i.S.Row.RawMenuName ?? i.S.Row.MenuName ?? i.S.Row.Menu))
        {
            var steps = new JsonArray();
            foreach (var item in g)
            {
                var r = item.S.Row;
                var step = new JsonObject { ["mod"] = g.Key, ["page"] = r.RawPage ?? r.Page ?? "" };
                var label = r.RawLabel ?? r.Label;
                if (!string.IsNullOrEmpty(r.State)) step["state"] = r.State;
                if (r.Index > 0) step["index"] = r.Index + 1;
                var f = item.S.Final!;
                switch (r.Kind)
                {
                    case "text": step["click"] = label; break;
                    case "toggle": step["option"] = label; step["toggle"] = SettingDecisions.Bool(f) == true ? "on" : "off"; break;
                    case "slider": step["option"] = label; step["slider"] = SettingDecisions.Num(f) ?? 0; break;
                    case "keymap": step["option"] = label; step["shortcut"] = f.Equals("unbound", StringComparison.OrdinalIgnoreCase) ? -1 : (int)(SettingDecisions.Num(f) ?? -1); break;
                    case "menu":
                        var idx = SettingDecisions.MenuIndex(r, f) ?? -1;
                        var text = idx >= 0 ? r.RawChoices?.ElementAtOrDefault(idx) ?? r.Choices?.ElementAtOrDefault(idx) : f;
                        if (text == null) { res.Failed.Add((item, "menu choice text unknown")); continue; }
                        step["option"] = label; step["choose"] = text; break;
                    case "input": step["option"] = label; step["text"] = f; break;
                    case "color":
                        var hex = f.Trim().TrimStart('#');
                        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
                        step["option"] = label; step["color"] = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture); break;
                    default: res.Failed.Add((item, $"MCM Recorder has no action for '{r.Kind}' options")); continue;
                }
                steps.Add(step);
                res.Delivered.Add(item);
            }
            if (steps.Count == 0) continue;
            var file = $"McmRecorder/{opt.RecordingName}/{++n:0000}_{Safe(g.Key)}.json";
            Write(outRoot, file, steps.ToJsonString(Pretty));
            res.Files.Add(file);
        }
        var meta = new JsonObject
        {
            ["name"] = opt.RecordingName, ["version"] = "1", ["author"] = "Concord",
            ["welcome"] = $"Concord applies {res.Delivered.Count} decided settings.",
            ["complete"] = "Concord's settings are applied. Settings that could not be found are listed in Concord's manual list.",
        };
        Write(outRoot, $"McmRecorder/{opt.RecordingName}.json", meta.ToJsonString(Pretty));
        res.Files.Add($"McmRecorder/{opt.RecordingName}.json");
        res.Notes.Add($"MCM Recorder: recording '{opt.RecordingName}' with {res.Delivered.Count} steps in {n} menu files (untested in game until a first run)");
        return res;
    }

    // ------------------------------------------------------------------ config files
    /// <summary>One patched copy per settings file: the base is the copy the game reads now (on a re-run, the layer below
    /// Concord's own mod, so earlier Concord output is never the base). Patches that fail their self-check are not
    /// written; their settings go to the manual list.</summary>
    /// <summary>The companion's half of delivery: every MCM option that would be set by hand (no MCM Memory capture, no
    /// Recorder) as a change in Concord Companion's apply format, written to <paramref name="file"/>. The menu is named by
    /// its script and name - MCM Bridge's own id exists only in the running game, so 'concord live apply' looks it up from
    /// the companion's status before sending. Labels and pages are raw (as the script passes them); the option is found
    /// by its state, else by label and its position among options with that label. Buttons and unbinding stay manual.</summary>
    public static BuildResult LivePlan(List<DeliveryItem> items, string file)
    {
        var res = new BuildResult();
        var changes = new JsonArray();
        foreach (var i in items.Where(i => i.Route == "manual" && i.S.Row.Source == "mcm"))
        {
            var r = i.S.Row;
            // decided in an older Concord: it stays on the list for the hand, and no file gets the value
            if (Settings.SettingsPage.WhyNot(r, i.S.Final) != null) { res.Notes.Add($"live: {r.MenuName ?? r.Menu} / {r.Label}: it looks like a password or a key, set it in the menu"); continue; }
            if (LiveValue(r, i.S.Final ?? "") is not { } value) { res.Notes.Add($"live: {r.MenuName ?? r.Menu} / {r.Label}: a {r.Kind} option cannot take '{i.S.Final}' through the companion"); continue; }
            changes.Add(new JsonObject
            {
                ["mcm_id"] = "", ["script"] = r.Menu, ["menu_name"] = r.RawMenuName ?? r.MenuName,
                ["page"] = r.RawPage ?? r.Page ?? "",
                ["option"] = new JsonObject
                {
                    ["state"] = r.State ?? "", ["label"] = r.RawLabel ?? r.Label, ["type"] = r.Kind, ["nth"] = r.Index,
                },
                ["value"] = value, ["setting"] = r.Id,
            });
        }
        // the items stay on the manual list: the companion is optional, and its result says what it set
        if (changes.Count == 0) return res;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Concord.Core.Util.AtomicFile.WriteAllText(file, new JsonObject { ["changes"] = changes }.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
            new UTF8Encoding(false));
        res.Notes.Add($"{changes.Count} MCM option(s) the companion can set in game: {Path.GetFileName(file)}");
        return res;
    }

    /// <summary>A decided value in the companion's terms: toggle true / false, slider a number, menu an index or the item
    /// text, color 0xRRGGBB, keymap a key code, input text; null when the option cannot take it that way.</summary>
    public static JsonNode? LiveValue(SettingRow r, string v) => Extract.Secrets.IsMask(v) ? null : r.Kind switch
    {
        "toggle" => SettingDecisions.Bool(v) is { } b ? JsonValue.Create(b) : null,
        "slider" => SettingDecisions.Num(v) is { } n ? JsonValue.Create(n) : null,
        "menu" => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mi) ? JsonValue.Create(mi) : v.Length > 0 ? JsonValue.Create(v) : null,
        "color" => v.Length > 0 ? JsonValue.Create(v) : null,
        "keymap" => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) && k >= 0 ? JsonValue.Create(k) : null,
        "input" => JsonValue.Create(v),
        _ => null,
    };

    /// <summary>The game INIs of the new profile (route game-ini): each file the decisions touch (Skyrim.ini,
    /// SkyrimPrefs.ini), copied from where the game reads it now (<paramref name="sourceFolder"/>: the profile's own INIs, or
    /// Documents\My Games) and patched key by key - layout and comments kept, every other key proven unchanged - into
    /// <paramref name="outDir"/>. Install copies them into the new profile, which then uses its own INIs.</summary>
    public static BuildResult GameInis(List<DeliveryItem> items, string sourceFolder, string outDir)
    {
        var res = new BuildResult();
        foreach (var g in items.Where(i => i.Route == "game-ini").GroupBy(i => i.S.Row.File!, StringComparer.OrdinalIgnoreCase))
        {
            var source = Directory.Exists(sourceFolder)
                ? Directory.EnumerateFiles(sourceFolder, "*.ini").FirstOrDefault(f => Path.GetFileName(f).Equals(g.Key, StringComparison.OrdinalIgnoreCase))
                : null;
            // no file to start from: a Skyrim.ini of the decided keys alone would replace every other setting the game
            // reads from it (another edition's My Games folder, or the game never ran) - refused (review 22 Dec, C9)
            if (source == null)
            {
                foreach (var i in g) res.Failed.Add((i, $"no {g.Key} in {sourceFolder} to patch: start the game once so it writes it, or name the game's My Games folder ('concord tools set logs <folder>'), then build again"));
                continue;
            }
            var text = Concord.Core.Util.LiveFile.Read(source, out var encoding);
            var changes = g.GroupBy(i => i.S.Row.Key!, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.Last().S.Final!, StringComparer.OrdinalIgnoreCase);
            var r = ConfigPatcher.Patch(".ini", text, changes);
            if (r.Problems.Count > 0)
            {
                foreach (var i in g) res.Failed.Add((i, "INI patch refused: " + string.Join("; ", r.Problems)));
                continue;
            }
            Directory.CreateDirectory(outDir);
            var name = Path.GetFileName(source);
            Concord.Core.Util.LiveFile.WriteText(Path.Combine(outDir, name), r.Text, encoding);
            res.Files.Add("(new profile) " + name);
            res.Delivered.AddRange(g);
            res.Notes.Add($"{name}: {r.Changed.Count} key(s) patched from {source}; install puts it into the new profile");
        }
        return res;
    }

    /// <summary>The decided config keys, one patched copy per file. removals = keys the program no longer reads, per file
    /// (SnSettings.DeadKeys): taken out of the file as code (G6), also when nothing else in it was decided.</summary>
    public static BuildResult Configs(VirtualData v, List<DeliveryItem> items, string outRoot, DeliveryOptions opt,
        IReadOnlyDictionary<string, List<(string Key, string Why)>>? removals = null)
    {
        var res = new BuildResult();
        removals ??= new Dictionary<string, List<(string, string)>>();
        var groups = items.Where(i => i.Route == "config").GroupBy(i => i.S.Row.File!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        foreach (var rel0 in groups.Keys.Union(removals.Keys, StringComparer.OrdinalIgnoreCase).ToList())
        {
            var g = groups.GetValueOrDefault(rel0) ?? [];
            var dead = removals.GetValueOrDefault(rel0) ?? [];
            var rel = rel0;
            var provs = v.Files.GetValueOrDefault(rel) ?? [];
            var basisProv = provs.LastOrDefault(p => !p.Layer.Equals(opt.ConfigModName, StringComparison.OrdinalIgnoreCase));
            // a file of SkyrimNet that holds a password or a key is never copied into the delivery
            if (SnFiles.Under(rel) && (SnFiles.FileProblem(rel, basisProv) ?? (g.Any(i => SnFiles.LooksSecret(i.S.Final)) ? SnFiles.HoldsSecret : null)) is { } closed)
            {
                foreach (var i in g) res.Failed.Add((i, closed));
                if (g.Count == 0) res.Notes.Add($"{rel}: {closed}");
                continue;
            }
            string outRel = rel;
            // empty: a file nothing ships yet (an MCM Helper user ini); archived: the patched copy goes out loose at the same path
            var basis = basisProv == null ? [] : ExtractContext.ReadBytes(basisProv);
            var text = Concord.Core.Util.LiveFile.Decode(basis, out var encoding);
            if (basisProv is { Loose: true })
            {
                if (v.LayerDirs.TryGetValue(basisProv.Layer, out var dir)) outRel = Path.GetRelativePath(dir, basisProv.FullPath).Replace('\\', '/');
            }
            var changes = g.GroupBy(i => i.S.Row.Key!, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.Last().S.Final!, StringComparer.OrdinalIgnoreCase);
            var r = ConfigPatcher.Patch(Path.GetExtension(rel), text, changes, dead.Select(d => d.Key).ToList());
            if (r.Problems.Count > 0)
            {
                foreach (var i in g) res.Failed.Add((i, "file patch refused: " + string.Join("; ", r.Problems)));
                if (g.Count == 0) res.Notes.Add($"{rel}: dead setting(s) {string.Join(", ", dead.Select(d => d.Key))} NOT removed: {string.Join("; ", r.Problems)}");
                continue;
            }
            var gone = dead.Where(d => r.Changed.Contains(d.Key, StringComparer.OrdinalIgnoreCase)).ToList();
            if (g.Count == 0 && gone.Count == 0) continue;   // the basis no longer holds them: nothing to write
            if (Util.Paths.Under(outRoot, outRel) == null)
            {
                foreach (var i in g) res.Failed.Add((i, $"'{outRel}' would be written outside the delivery folder"));
                continue;
            }
            // the copy stays in the encoding of the file it is made from; what cannot be kept is refused
            var bytes = basis.AsSpan().SequenceEqual(Concord.Core.Util.LiveFile.Encode(text, encoding, []))
                ? Concord.Core.Util.LiveFile.Encode(r.Text, encoding, changes.Select(c => c.Key + c.Value)) : null;
            if (bytes == null)
            {
                const string why = "the file is in an old Windows encoding (or its text is damaged) and Concord cannot safely write this into it: set it by hand";
                foreach (var i in g) res.Failed.Add((i, why));
                if (g.Count == 0) res.Notes.Add($"{rel}: dead setting(s) {string.Join(", ", dead.Select(d => d.Key))} NOT removed: {why}");
                continue;
            }
            Write(outRoot, outRel, bytes);
            res.Files.Add(outRel);
            res.Delivered.AddRange(g);
            if (g.Count > 0) res.Notes.Add($"{outRel}: {changes.Count} key(s) from {(basisProv == null ? "a new file" : basisProv.Layer)}");
            if (ConfigExtractor.SecretsIn(Path.GetExtension(rel), r.Text).Count > 0) res.Notes.Add($"{outRel}: {Secrets.DoNotShare}");
            foreach (var (key, why) in gone) res.Notes.Add($"{outRel}: removed {key} - {why}");
        }
        return res;
    }

    private static void Write(string root, string rel, string text) => Write(root, rel, Encoding.UTF8.GetBytes(text));

    private static void Write(string root, string rel, byte[] bytes)
    {
        // every path here is relative to the delivery folder; one that leaves it is never written
        var path = Util.Paths.Under(root, rel) ?? throw new InvalidDataException($"'{rel}' would be written outside {root}");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Concord.Core.Util.AtomicFile.WriteAllBytes(path, bytes);
    }

    private static string Safe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '$' ? '_' : c)).Trim();
}
