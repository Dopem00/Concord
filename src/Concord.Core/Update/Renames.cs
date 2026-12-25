using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Update;

/// <summary>A mod folder renamed in MO2: gone under From, back under To - with exactly the same files, or (SameFiles
/// false) updated at the same time: the same Nexus page, one to one.</summary>
public sealed record ModRename(string From, string To, bool HasMap, bool SameFiles = true);

/// <summary>Mod folders renamed in MO2 since the accepted run (stage S12). The workspace keys a mod's work by its folder
/// name (its feature map, setting decisions, notes, its place in rankings and in other mods' hand-offs), so a rename
/// would otherwise look like one mod removed and a new one to map from scratch. A rename is a removed mod and a new mod
/// whose own files are identical (same own fingerprint), one to one; then, of the rest, a removed mod and a new mod from
/// the same Nexus page (meta.ini mod id), one to one - renamed and updated at once (its map moves and goes stale as any
/// updated mod's does). Anything less certain is left as removed + new.</summary>
public static class Renames
{
    public static List<ModRename> Detect(Baseline before, IReadOnlyDictionary<string, ModRecord> now)
    {
        var removed = before.Mods.Where(kv => !now.ContainsKey(kv.Key)).ToList();
        var added = now.Where(kv => !before.Mods.ContainsKey(kv.Key)).ToList();
        var addedByFp = added.GroupBy(kv => kv.Value.OwnFingerprint).ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).ToList());
        var removedByFp = removed.GroupBy(kv => kv.Value.OwnFingerprint).ToDictionary(g => g.Key, g => g.Count());
        var result = new List<ModRename>();
        foreach (var (from, rec) in removed)
            if (addedByFp.TryGetValue(rec.OwnFingerprint, out var to) && to.Count == 1 && removedByFp[rec.OwnFingerprint] == 1)
                result.Add(new ModRename(from, to[0], before.FeatureMaps.ContainsKey(from)));
        // renamed and updated: the same Nexus page, one to one among the mods not matched by their files
        static string? Page(ModRecord r) => r.NexusId is { Length: > 0 } id && id != "0" && id != "-1" ? id : null;
        var matchedFrom = result.Select(r => r.From).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matchedTo = result.Select(r => r.To).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var restRemoved = removed.Where(kv => !matchedFrom.Contains(kv.Key) && Page(kv.Value) != null).ToList();
        var restAdded = added.Where(kv => !matchedTo.Contains(kv.Key) && Page(kv.Value) != null).ToList();
        foreach (var (from, rec) in restRemoved)
        {
            var sameFrom = restRemoved.Count(x => Page(x.Value) == Page(rec));
            var to = restAdded.Where(x => Page(x.Value) == Page(rec)).ToList();
            if (sameFrom == 1 && to.Count == 1)
                result.Add(new ModRename(from, to[0].Key, before.FeatureMaps.ContainsKey(from), SameFiles: false));
        }
        return result.OrderBy(r => r.To, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>What is no longer as the inventory says, looked at in MO2's folders right before the names are carried: the
    /// old name is on again, the new one is gone or off, or it holds a mod of another Nexus page now. Its other files may
    /// have changed: an edited mod still is the renamed one.</summary>
    public static List<string> Stale(Profile profile, InventorySnapshot inv, IReadOnlyList<ModRename> renames)
    {
        static string Page(string? id) => id is null or "" or "0" or "-1" ? "" : id;
        var on = profile.EnabledModsLowToHigh().ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Here(string mod) => on.Contains(mod) && Directory.Exists(Path.Combine(profile.Instance.ModsDir, mod));
        var lines = new List<string>();
        foreach (var r in renames)
            if (Here(r.From)) lines.Add($"{r.From}: is on again under its old name");
            else if (!Here(r.To)) lines.Add($"{r.To}: is off or gone");
            else if (Page(ModMeta.Read(Path.Combine(profile.Instance.ModsDir, r.To)).ModId) != Page(inv.ModsByName[r.To].NexusId))
                lines.Add($"{r.To}: another mod has this name now");
        return lines;
    }

    /// <summary>Carries every piece of workspace work from the old names to the new ones: feature maps (catalog), setting
    /// decisions, map drafts and notes (renamed files), and every JSON file that names the mod - rankings, decisions,
    /// other mods' maps (hand-offs), the accepted baseline - plus the ignore list. Every file is copied to
    /// backups\&lt;time&gt;-renames first. Returns what it changed, one line each.</summary>
    public static List<string> Apply(Workspace ws, IReadOnlyList<ModRename> renames)
    {
        var done = new List<string>();
        if (renames.Count == 0) return done;
        var backup = Path.Combine(ws.BackupsDir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-renames");
        void Backup(string file)
        {
            var dest = Path.Combine(backup, Path.GetRelativePath(ws.Root, file));
            if (File.Exists(dest)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest);
        }
        void Move(string from, string to, string what)
        {
            if (!File.Exists(from)) return;
            Backup(from);
            if (File.Exists(to))
            {
                done.Add($"kept {what} {Rel(to)} (already there; the old {Rel(from)} stays as it was)");
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to);
            done.Add($"moved {what} {Rel(from)} -> {Rel(to)}");
        }
        string Rel(string p) => Path.GetRelativePath(ws.Root, p);

        // 1. files named after the mod
        foreach (var r in renames)
        {
            var oldCat = Path.Combine(ws.CatalogDir, r.From);
            if (Directory.Exists(oldCat))
                foreach (var map in Directory.GetFiles(oldCat, "*.features.json"))
                    Move(map, Path.Combine(ws.CatalogDir, r.To, Path.GetFileName(map)), "feature map");
            Move(Path.Combine(ws.DecisionsDir, "settings", r.From + ".json"), Path.Combine(ws.DecisionsDir, "settings", r.To + ".json"), "setting decisions");
            Move(Path.Combine(ws.StagingDir, "maps", r.From + ".json"), Path.Combine(ws.StagingDir, "maps", r.To + ".json"), "map draft");
            Move(Path.Combine(ws.StagingDir, "notes", r.From + ".md"), Path.Combine(ws.StagingDir, "notes", r.To + ".md"), "notes");
            var oldBase = Path.Combine(Baselines.Dir(ws), "catalog", Baselines.SafeName(r.From) + ".json.gz");
            Move(oldBase, Path.Combine(Baselines.Dir(ws), "catalog", Baselines.SafeName(r.To) + ".json.gz"), "baseline catalog copy");
        }

        // 2. every JSON file that names a renamed mod (as a value or a key)
        var names = renames.ToDictionary(r => r.From, r => r.To, StringComparer.OrdinalIgnoreCase);
        var files = new List<string> { Path.Combine(Baselines.Dir(ws), "baseline.json") };
        foreach (var dir in new[] { ws.DecisionsDir, Path.Combine(ws.StagingDir, "maps") })
            if (Directory.Exists(dir)) files.AddRange(Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories));
        if (Directory.Exists(ws.CatalogDir)) files.AddRange(Directory.GetFiles(ws.CatalogDir, "*.features.json", SearchOption.AllDirectories));
        foreach (var file in files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            JsonNode? root;
            try { root = JsonNode.Parse(File.ReadAllText(file)); }
            catch (JsonException) { continue; }
            if (root == null) continue;
            var count = Rewrite(root, names);
            if (count == 0) continue;
            Backup(file);
            Concord.Core.Util.AtomicFile.WriteAllText(file, root.ToJsonString(Pretty), new UTF8Encoding(false));
            done.Add($"renamed {count} reference(s) in {Rel(file)}");
        }

        // 3. the ignore list (one mod folder per line)
        var ignore = Path.Combine(ws.Root, "ignore.txt");
        if (File.Exists(ignore))
        {
            var lines = File.ReadAllLines(ignore);
            var changed = lines.Select(l => names.TryGetValue(l.Trim(), out var to) ? to : l).ToArray();
            if (!changed.SequenceEqual(lines))
            {
                Backup(ignore);
                Concord.Core.Util.AtomicFile.WriteAllLines(ignore, changed);
                done.Add("renamed entries in ignore.txt");
            }
        }
        if (done.Count > 0) done.Add($"backup of every file before the change: {Rel(backup)}");
        return done;
    }

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Replaces every string value and every property name that is exactly an old mod name. Mod folder names are
    /// specific enough that an exact, whole-string match means the mod.</summary>
    private static int Rewrite(JsonNode node, IReadOnlyDictionary<string, string> names)
    {
        var n = 0;
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(kv => kv.Key).ToList())
                {
                    var child = o[key];
                    if (child != null)
                    {
                        if (child is JsonValue v && v.TryGetValue<string>(out var s) && names.TryGetValue(s, out var to))
                        {
                            o[key] = to;
                            n++;
                        }
                        else n += Rewrite(child, names);
                    }
                    if (names.TryGetValue(key, out var newKey) && !o.ContainsKey(newKey))
                    {
                        var value = o[key];
                        o.Remove(key);
                        o[newKey] = value;
                        n++;
                    }
                }
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                {
                    if (a[i] is JsonValue v && v.TryGetValue<string>(out var s) && names.TryGetValue(s, out var to))
                    {
                        a[i] = to;
                        n++;
                    }
                    else if (a[i] != null) n += Rewrite(a[i]!, names);
                }
                break;
        }
        return n;
    }
}
