using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>The face check's reuse: which NPCs' face rows a change can touch, and the whole list split by NPC.
///
/// A facegen row depends on: the NPC's record in every plugin that carries it (who wins, the face fields of the winner and
/// of the plugin beside the bake), those plugins' places relative to each other, their mods, their masters and whether
/// they are swept; whether the winner's race bakes heads; the NPC's own head mesh and tint file (who wins them, copies
/// hidden in MO2); and SkyPatcher's NPC lines, which can give an NPC another NPC's face. FaceStore keeps all of that from
/// the last sweep, so the next one asks houseCARL for the NPCs where any of it differs (formids=) and keeps the rest. Where
/// that cannot be told NPC by NPC, the whole list is asked.</summary>
public static partial class HcCheck
{
    /// <summary>One active plugin as the face check needs it, in load order (null hash or path = no loose file).</summary>
    public sealed record FacePlugin(string Name, string? Hash, string? Path, string Layer, IReadOnlyList<string> Masters);

    /// <summary>What the facegen family reads: the plugins; the face files by NPC (FaceFiles); the houseCARL release with
    /// SkyPatcher's files (State); SkyPatcher's NPC ini files and their lines (null lines = one could not be read).</summary>
    public sealed record FaceInputs(IReadOnlyList<FacePlugin> Plugins, Dictionary<string, string> Files, string State,
        List<string> Inis, List<string>? Lines)
    {
        /// <summary>All of it as one hash (the plugins' content is in the load order key).</summary>
        public string Key { get; } = Hashing.Lines([State, .. Plugins.Select(p => $"{p.Name} {p.Layer}"),
            .. Files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key} {f.Value}")]);

        /// <summary>The same apart, for the check's key file (CheckKey).</summary>
        internal string[] Parts => ["faces\t" + Hashing.Lines(Files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key} {f.Value}")),
            "skypatcher\t" + State, "mods\t" + Hashing.Lines(Plugins.Select(p => $"{p.Name} {p.Layer}"))];
    }

    /// <summary>The facegen family's rows at its last sweep (FaceOrder) and everything they answer for.</summary>
    public sealed record FaceStore(string State, List<FaceSource> Sources, Dictionary<string, string> Files, List<string> Rows);
    /// <summary>One active plugin at that sweep. Token: its name, header, mod, missing masters and whether it is swept;
    /// Records: FaceRecord lines (null = it could not be read).</summary>
    public sealed record FaceSource(string Name, string? Hash, string Header, string Token, List<string>? Records);

    /// <summary>What a facegen sweep does this run: Reuse (the stored rows), Ask (these NPCs over the plugins Scope; Kept =
    /// the stored rows of all NPCs the change cannot touch) or neither (the whole list, Why says why). Now = what the next
    /// run compares with, its rows still to be put in (null = nothing is stored).</summary>
    public sealed record FacePlan(FaceStore? Now, List<string>? Reuse, List<string>? Ask, List<string>? Scope, List<string>? Kept, string? Why);

    private static readonly string[] FaceFolders = ["meshes/actors/character/facegendata/", "textures/actors/character/facegendata/"];
    private const string SkyPatcherFolder = "skse/plugins/skypatcher/";
    private const string Hidden = ".mohidden";

    /// <summary>What the facegen family reads beside the plugins' content, from the virtual Data folder.</summary>
    public static FaceInputs ReadFaceInputs(VirtualData v, IReadOnlyList<FacePlugin> plugins, string houseCarl)
    {
        // SkyPatcher's NPC lines and its own settings, and the DLL that keeps EditorIDs for it (a line may name an EditorID)
        bool Sky(string key) => key is "skse/plugins/skypatcher.ini" or "skse/plugins/po3_tweaks.dll" or "skse/plugins/po3_tweaks.ini"
            || key.StartsWith(SkyPatcherFolder, StringComparison.Ordinal)
            && (key.IndexOf('/', SkyPatcherFolder.Length) is var i && (i < 0 || key[SkyPatcherFolder.Length..i] == "npc"));
        var sky = v.Files.Where(f => Sky(f.Key) && f.Value.Count > 0).OrderBy(f => f.Key, StringComparer.Ordinal).ToList();
        var state = Hashing.Lines([houseCarl, .. sky.Select(f => $"{f.Key} {FileId(f.Value[^1])}")]);
        var inis = sky.Where(f => f.Key.StartsWith(SkyPatcherFolder + "npc/", StringComparison.Ordinal) && f.Key.EndsWith(".ini", StringComparison.Ordinal)).ToList();
        List<string>? lines = [];
        foreach (var (_, providers) in inis)
        {
            try
            {
                if (!providers[^1].Loose) { lines = null; break; }
                lines.AddRange(File.ReadLines(providers[^1].FullPath));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lines = null; break; }
        }
        return new FaceInputs(plugins, FaceFiles(v), state, inis.Select(f => f.Key).ToList(), lines);
    }

    /// <summary>A file's identity: its mod and a loose file's size and write time, or its archive's.</summary>
    private static string FileId(Provider p)
    {
        var f = new FileInfo(p.FullPath);
        return $"{p.Layer} {(p.Loose ? "" : "bsa " + CheckKey.PathId(p.FullPath))} {(f.Exists ? $"{f.Length} {f.LastWriteTimeUtc.Ticks}" : "gone")}";
    }

    /// <summary>Per NPC (IdKey) one hash over its head mesh and tint files as the game sees them, and over the copies
    /// hidden in MO2 (houseCARL names those when the file is missing). A file whose name is no NPC's stands by its path.</summary>
    public static Dictionary<string, string> FaceFiles(VirtualData v)
    {
        var found = new List<(string Key, string Rel, Provider File)>();
        void Add(string rel, Provider p)
        {
            var shown = rel.Contains(Hidden, StringComparison.Ordinal) ? rel[..rel.LastIndexOf('#')].Replace(Hidden, "", StringComparison.Ordinal) : rel;
            if (FaceFolders.Any(f => shown.StartsWith(f, StringComparison.Ordinal))) found.Add((FaceFileNpc(shown) ?? shown, rel, p));
        }
        foreach (var (rel, providers) in v.Files)
            if (rel.Contains(Hidden, StringComparison.Ordinal)) for (var i = 0; i < providers.Count; i++) Add($"{rel}#{i}", providers[i]);
            else if (providers.Count > 0) Add(rel, providers[^1]);
        // every hidden copy, with its place among them
        foreach (var copies in v.HiddenFaces.GroupBy(f => f.Rel, StringComparer.Ordinal))
            foreach (var (p, i) in copies.Select((c, i) => (c.File, i))) Add($"{copies.Key}#{i}", p);
        var archives = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ids = new string[found.Count];
        using (var meter = RunLog.Counting(null, "the face files the check reads", found.Count, "files"))
            Parallel.For(0, found.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                using var counted = meter.One();
                var (_, rel, p) = found[i];
                ids[i] = $"{rel} {(p.Loose ? FileId(p) : archives.GetOrAdd($"{p.Layer}|{p.FullPath}", _ => FileId(p)))}";
            });
        return found.Select((f, i) => (f.Key, Id: ids[i])).GroupBy(x => x.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Hashing.Lines(g.Select(x => x.Id).Order(StringComparer.Ordinal))[..16], StringComparer.Ordinal);
    }

    /// <summary>The NPC a face file belongs to: …/facegeom/skyrim.esm/0001328d.nif = 01328d:skyrim.esm; null for no such name.</summary>
    private static string? FaceFileNpc(string rel)
    {
        var parts = rel.Split('/');
        if (parts.Length < 3) return null;
        var name = Path.GetFileNameWithoutExtension(parts[^1]);
        return name.Length == 8 && name.All(char.IsAsciiHexDigit) ? $"{name[2..]}:{parts[^2]}" : null;
    }

    private static string IdKey(string id) => id.ToLowerInvariant();

    /// <summary>What houseCARL has to be asked for now that the plugins, face files or SkyPatcher files may differ from
    /// what the store answers for.</summary>
    public static FacePlan PlanFaces(FaceStore? store, List<string> plugins, FaceInputs? inputs, RunLog? log = null,
        Func<string, FaceRecords?>? read = null)
    {
        if (inputs == null) return new FacePlan(null, null, null, null, null, "no inputs");
        var now = new FaceStore(inputs.State, FaceSources(store, plugins, inputs, read ?? EspNpcs.Read), inputs.Files, []);
        FacePlan Whole(string why) => new(now, null, null, null, null, why);
        if (store?.Sources == null || store.Files == null) return Whole("no earlier sweep to reuse"); // 0.2.1 and older stored less
        if (store.State != now.State) return Whole("houseCARL or the SkyPatcher files changed");
        // a plugin that cannot be read is fine while the plugins, their order and their mods are what they were
        if (now.Sources.Concat(store.Sources).FirstOrDefault(p => p.Records == null) is { } blind &&
            (blind.Hash == null || !now.Sources.Select(p => (p.Token, p.Records == null ? p.Hash : null))
                .SequenceEqual(store.Sources.Select(p => (p.Token, p.Records == null ? p.Hash : null)))))
            return Whole($"{blind.Name} could not be read");
        var (old, cur) = (new FaceView(store.Sources), new FaceView(now.Sources));
        // the records whose carriers, or their content, differ
        var changed = old.Carriers.Keys.Union(cur.Carriers.Keys).Where(id => old.Carriers.GetValueOrDefault(id) != cur.Carriers.GetValueOrDefault(id))
            .ToHashSet(StringComparer.Ordinal);
        var both = store.Sources.Select(p => IdKey(p.Name)).Intersect(now.Sources.Select(p => IdKey(p.Name))).ToHashSet(StringComparer.Ordinal);
        foreach (var id in changed.Where(id => (cur.Sig.GetValueOrDefault(id) ?? old.Sig[id]) == "RACE"))
        {
            var (was, now1) = (old.Baked.TryGetValue(id, out var a) ? a : (bool?)null, cur.Baked.TryGetValue(id, out var b) ? b : (bool?)null);
            // a race that comes or goes with its plugin: every NPC of it sits in that plugin or in one that needs it
            if (was != now1 && (was != null && now1 != null || both.Contains(id[(id.IndexOf(':') + 1)..])))
                return Whole($"whether the race {id} has baked heads changed");
        }
        // the NPCs whose own face files differ
        changed.UnionWith(store.Files.Keys.Union(inputs.Files.Keys).Where(id => store.Files.GetValueOrDefault(id) != inputs.Files.GetValueOrDefault(id)));
        if (changed.Count > 0 && inputs.Inis.Count > 0)
        {
            var moved = store.Sources.Select(p => IdKey(p.Name)).Concat(now.Sources.Select(p => IdKey(p.Name))).Where(p => !both.Contains(p));
            if (moved.FirstOrDefault(p => inputs.Inis.Any(i => i.Contains(p, StringComparison.Ordinal) || i.Contains(Path.GetFileNameWithoutExtension(p) + ".ini", StringComparison.Ordinal))) is { } gate)
                return Whole($"SkyPatcher files named after {gate} count or not with it");
            if (SkyPatcherReach(inputs.Lines, old, cur, changed) is { } why) return Whole(why);
        }
        var kept = store.Rows.Where(l => !changed.Contains(IdKey(JsonNode.Parse(l)?["formid"]?.ToString() ?? ""))).ToList();
        var swept = plugins.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ask = new Dictionary<string, string>(StringComparer.Ordinal);
        var scope = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in now.Sources.Where(p => swept.Contains(p.Name)))
            foreach (var r in p.Records ?? [])
                if (r.StartsWith("NPC_", StringComparison.Ordinal) && NpcOf(r) is var id && changed.Contains(IdKey(id)))
                {
                    ask.TryAdd(IdKey(id), id);
                    scope.Add(p.Name);
                }
        if (ask.Count == 0) return new FacePlan(now, kept, null, null, null, null);
        log?.Info($"houseCARL check: faces - the changes touch {ask.Count:N0} NPC(s); the rest is reused");
        return new FacePlan(now, null, ask.Values.Order(StringComparer.OrdinalIgnoreCase).ToList(), plugins.Where(scope.Contains).ToList(), kept, null);
    }

    /// <summary>Adds to the changed NPCs those a SkyPatcher face line ties to one of them: a line's targets, its donor and
    /// whatever its leveled lists, form lists and templates lead to change together. A line that picks its targets by a part
    /// of the EditorID can reach thousands: all of them only when its donors changed, else the changed ones and its donors.
    /// A sentence instead when only the whole list is sure.</summary>
    private static string? SkyPatcherReach(List<string>? lines, FaceView old, FaceView cur, HashSet<string> changed)
    {
        if (lines == null) return "a SkyPatcher file could not be read";
        var names = old.Names.Union(cur.Names).Where(n => n.IndexOfAny([',', ':', '~', '=', '|', ';']) >= 0).ToList();
        var filters = changed.Where(id => (cur.Sig.GetValueOrDefault(id) ?? old.Sig.GetValueOrDefault(id)) is "RACE" or "FACT" or "KYWD" or "CLAS" or "VTYP" or "CSTY").ToHashSet(StringComparer.Ordinal);
        var ties = new List<HashSet<string>>();
        var named = new List<(HashSet<string> Targets, HashSet<string> Donors)>();
        // through templates, leveled lists and form lists
        HashSet<string> Through(HashSet<string> ids)
        {
            var todo = new Queue<string>(ids);
            while (todo.TryDequeue(out var id))
                foreach (var r in old.Refs.GetValueOrDefault(id, []).Concat(cur.Refs.GetValueOrDefault(id, [])))
                    if (ids.Add(r)) todo.Enqueue(r);
            return ids;
        }
        foreach (var raw in lines)
        {
            var line = raw.Trim().ToLowerInvariant();
            if (line.StartsWith(';') || !line.Contains("visualstyle", StringComparison.Ordinal)) continue;
            if (names.Any(n => line.Contains(n, StringComparison.Ordinal))) return "a SkyPatcher line names a plugin this check cannot split";
            var tied = new HashSet<string>(StringComparer.Ordinal);
            var (targets, donors) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
            var (direct, byPart) = (false, false);
            foreach (var segment in line.Split(':'))
            {
                var eq = segment.IndexOf('=');
                if (eq < 0) continue;
                var key = segment[..eq].Trim();
                var filter = key.StartsWith("filterby", StringComparison.Ordinal);
                if (filter && !KnownFilters.Contains(key)) return $"a SkyPatcher face line filters by {key["filter".Length..]}";
                if (!filter && !key.Contains("visualstyle", StringComparison.Ordinal)) continue;
                direct |= key == "filterbynpcs";
                var part = key is "filterbyeditoridcontains" or "filterbyeditoridcontainsor";
                foreach (var value in segment[(eq + 1)..].Split(','))
                {
                    var token = value.Split('~')[0].Trim();
                    if (token.Length == 0) continue;
                    var ids = key.StartsWith("filterbyeditorid", StringComparison.Ordinal) // a part of an EditorID; the NPC itself is asked when it changes
                        ? old.Ids.Concat(cur.Ids).Where(e => e.Key.Contains(token, StringComparison.Ordinal)).SelectMany(e => e.Value).ToList()
                        : Named(token, old).Concat(Named(token, cur)).ToList();
                    tied.UnionWith(ids);
                    byPart |= part;
                    if (part) targets.UnionWith(ids);
                    if (!filter) donors.UnionWith(ids);
                }
            }
            if (tied.Overlaps(filters)) return "a race, faction, keyword or class a SkyPatcher face line filters by changed";
            if (!direct && byPart)
            {
                named.Add((targets, Through(donors)));
                continue;
            }
            Through(tied);
            if (!direct)
            {
                // which NPCs it reaches is not written in it: they are asked when they change, their donors with them
                if (tied.Overlaps(changed)) return "an NPC that a SkyPatcher face line without fixed targets names changed";
                changed.UnionWith(tied);
            }
            ties.Add(tied);
        }
        for (var more = true; more;)
        {
            more = false;
            for (var i = ties.Count - 1; i >= 0; i--)
                if (ties[i].Overlaps(changed)) { changed.UnionWith(ties[i]); ties.RemoveAt(i); more = true; }
            if (named.Count == 0) continue;
            var before = changed.Count;
            var touched = Leading(changed, old, cur);
            foreach (var (targets, donors) in named)
                changed.UnionWith(donors.Overlaps(changed) ? targets : targets.Where(touched.Contains).ToList());
            more |= changed.Count > before;
        }
        // the donors did not change: they are asked along, and nothing follows from them
        var along = named.Where(n => n.Targets.Overlaps(changed)).SelectMany(n => n.Donors).ToList();
        changed.UnionWith(along);
        return null;
    }

    /// <summary>These records and all that lead to one of them through templates, leveled lists and form lists.</summary>
    private static HashSet<string> Leading(HashSet<string> ids, FaceView old, FaceView cur)
    {
        var from = old.Refs.Concat(cur.Refs).SelectMany(r => r.Value.Select(to => (To: to, From: r.Key))).ToLookup(x => x.To, x => x.From, StringComparer.Ordinal);
        var all = new HashSet<string>(ids, StringComparer.Ordinal);
        var todo = new Queue<string>(ids);
        while (todo.TryDequeue(out var id))
            foreach (var f in from[id])
                if (all.Add(f)) todo.Enqueue(f);
        return all;
    }

    /// <summary>The filters whose answer lies in the NPC's own record and in the records they name (FaceRecord types).</summary>
    private static readonly HashSet<string> KnownFilters =
    [
        "filterbynpcs", "filterbynpcsexcluded", "filterbygender", "filterbyeditoridcontains", "filterbyeditoridcontainsor", "filterbyeditoridcontainsexcluded",
        "filterbyfactions", "filterbyfactionsor", "filterbyfactionsexcluded", "filterbykeywords", "filterbykeywordsor", "filterbykeywordsexcluded",
        "filterbyraces", "filterbyracesexcluded", "filterbyclass", "filterbyclassexcluded",
    ];

    /// <summary>The records a SkyPatcher value names: 'plugin|id' or an EditorID.</summary>
    private static IEnumerable<string> Named(string token, FaceView view)
    {
        var bar = token.IndexOf('|');
        if (bar < 0) return view.Ids.GetValueOrDefault(token) ?? [];
        var hex = token[(bar + 1)..].Trim();
        if (hex.StartsWith("0x", StringComparison.Ordinal)) hex = hex[2..];
        if (!uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var id)) return [];
        var (whole, light) = ($"{id & 0xFFFFFF:x6}:{token[..bar].Trim()}", $"{id & 0xFFF:x6}:{token[..bar].Trim()}");
        // a light plugin's id may be written with its place in front (FExxx…); in a full plugin the last three digits alone
        // are another record's, and would tie NPCs together that have nothing to do with each other
        return !view.Sig.ContainsKey(whole) && view.Sig.ContainsKey(light) ? [whole, light] : [whole];
    }

    /// <summary>The records of all plugins taken together, by IdKey.</summary>
    private sealed class FaceView
    {
        /// <summary>One number per record for the plugins that carry it, in order, and what each says.</summary>
        public Dictionary<string, ulong> Carriers { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Sig { get; } = new(StringComparer.Ordinal);
        /// <summary>A race: whether the record that wins says its heads are baked.</summary>
        public Dictionary<string, bool> Baked { get; } = new(StringComparer.Ordinal);
        /// <summary>EditorID (lower case) to the records that carry it in any plugin.</summary>
        public Dictionary<string, HashSet<string>> Ids { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<string>> Refs { get; } = new(StringComparer.Ordinal);
        public List<string> Names { get; }

        public FaceView(List<FaceSource> plugins)
        {
            Names = plugins.Select(p => IdKey(p.Name)).ToList();
            foreach (var p in plugins)
                foreach (var line in p.Records ?? [])
                {
                    var r = FaceRecord.Parse(line);
                    var id = IdKey(r.Id);
                    Carriers[id] = Mix(Mix(Carriers.GetValueOrDefault(id, 14695981039346656037), p.Token), r.Digest);
                    Sig[id] = r.Sig;
                    if (r.Sig == "RACE") Baked[id] = r.Digest.StartsWith('1');
                    if (r.EditorId.Length > 0)
                    {
                        var e = r.EditorId.ToLowerInvariant();
                        if (!Ids.TryGetValue(e, out var ids)) Ids[e] = ids = new(StringComparer.Ordinal);
                        ids.Add(id);
                    }
                    if (r.Refs.Count == 0) continue;
                    if (!Refs.TryGetValue(id, out var refs)) Refs[id] = refs = [];
                    refs.AddRange(r.Refs.Select(IdKey));
                }
        }

        private static ulong Mix(ulong h, string s)
        {
            foreach (var c in s) h = (h ^ c) * 1099511628211;
            return (h ^ 0x1F) * 1099511628211;
        }
    }

    private static string NpcOf(string record) => record.Split('\t', 3)[1];

    /// <summary>The active plugins as the store keeps them, in order; a file is read again only when its content is new.</summary>
    private static List<FaceSource> FaceSources(FaceStore? store, List<string> plugins, FaceInputs inputs, Func<string, FaceRecords?> read)
    {
        var known = (store?.Sources ?? []).GroupBy(p => IdKey(p.Name)).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var masters = inputs.Plugins.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Masters, StringComparer.OrdinalIgnoreCase);
        var swept = plugins.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new FaceSource[inputs.Plugins.Count];
        using var meter = RunLog.Counting(null, "the NPCs each plugin changes (for the face check)", result.Length, "plugins");
        Parallel.For(0, result.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) }, i =>
        {
            using var counted = meter.One();
            var p = inputs.Plugins[i];
            var (header, records) = ("?", (List<string>?)null);
            if (p.Hash != null && known.GetValueOrDefault(IdKey(p.Name)) is { } k && k.Hash == p.Hash) (header, records) = (k.Header, k.Records);
            else if (p.Hash != null && p.Path != null && read(p.Path) is { } r) (header, records) = (r.Header, r.Records.Select(x => x.ToString()).ToList());
            var missing = MastersOf(p.Name, masters).Where(m => !masters.ContainsKey(m)).Select(IdKey).Order(StringComparer.Ordinal);
            result[i] = new FaceSource(p.Name, p.Hash, header,
                Hashing.Lines([IdKey(p.Name), header, p.Layer, swept.Contains(p.Name) ? "swept" : "-", .. missing])[..16], records);
        });
        return [.. result];
    }

    /// <summary>A plugin's masters and their masters, each once.</summary>
    private static IEnumerable<string> MastersOf(string plugin, IReadOnlyDictionary<string, IReadOnlyList<string>> masters)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { plugin };
        var todo = new Queue<string>(masters.GetValueOrDefault(plugin) ?? []);
        while (todo.TryDequeue(out var m))
        {
            if (!seen.Add(m)) continue;
            yield return m;
            foreach (var mm in masters.GetValueOrDefault(m) ?? []) todo.Enqueue(mm);
        }
    }

    /// <summary>One part of the face check: these NPCs, about this many seconds.</summary>
    public sealed record FacePart(List<string> Npcs, double Seconds);

    /// <summary>houseCARL finds a record by walking its plugin's list of NPCs from the top, in every plugin that carries it,
    /// so an NPC costs its places in those lists: ~5.5 µs a place (23 Dec; 33,187 NPCs of 3,692 plugins: 476 s, 370 of them
    /// for one plugin with 11,637 NPCs, which no split by plugins can share out).</summary>
    private const double SecondsPerPlace = 5.5e-6;
    /// <summary>What a face call costs before the first NPC, and the length a part is cut to.</summary>
    private const double FaceCallSeconds = 15, FacePartSeconds = 180;

    /// <summary>The swept plugins' NPCs in parts of equal cost, or only those asked for; null when a plugin could not be
    /// read, so its NPCs are not known.</summary>
    public static List<FacePart>? FaceParts(FaceStore? now, List<string> plugins, List<string>? asked, int processes)
    {
        if (now == null || now.Sources.Any(p => p.Records == null)) return null;
        var swept = plugins.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var only = asked?.Select(IdKey).ToHashSet(StringComparer.Ordinal);
        var npcs = new Dictionary<string, (string Id, long Places, bool Swept)>(StringComparer.Ordinal);
        foreach (var p in now.Sources)
        {
            var place = 0;
            foreach (var r in p.Records!)
            {
                if (!r.StartsWith("NPC_", StringComparison.Ordinal)) continue;
                place++;
                var id = NpcOf(r);
                var key = IdKey(id);
                if (only != null && !only.Contains(key)) continue;
                var n = npcs.GetValueOrDefault(key, (id, 0, false));
                npcs[key] = (n.Item1, n.Item2 + place, n.Item3 || swept.Contains(p.Name));
            }
        }
        var list = npcs.Where(n => n.Value.Swept).OrderByDescending(n => n.Value.Places).ThenBy(n => n.Key, StringComparer.Ordinal).Select(n => n.Value).ToList();
        if (list.Count == 0) return [];
        var total = list.Sum(n => n.Places) * SecondsPerPlace;
        var count = total < 2 * FaceCallSeconds ? 1 : processes * Math.Max(1, (int)Math.Ceiling(total / (processes * FacePartSeconds)));
        count = Math.Min(count, list.Count);
        // the next costliest NPC to the part with the least so far
        var parts = Enumerable.Range(0, count).Select(_ => new List<string>()).ToList();
        var least = new PriorityQueue<int, (long, int)>(Enumerable.Range(0, count).Select(i => (i, (0L, i))));
        var sums = new long[count];
        foreach (var n in list)
        {
            var i = least.Dequeue();
            parts[i].Add(n.Id);
            sums[i] += n.Places;
            least.Enqueue(i, (sums[i], i));
        }
        return parts.Select((p, i) => new FacePart(p, sums[i] * SecondsPerPlace + FaceCallSeconds)).ToList();
    }

    /// <summary>The kept rows and the fresh ones; a kept row of an NPC the fresh call names again goes (SkyPatcher's donor).</summary>
    public static List<string> MergeFaces(List<string> kept, List<string> freshRows)
    {
        var again = freshRows.Select(l => IdKey(JsonNode.Parse(l)?["formid"]?.ToString() ?? "")).ToHashSet(StringComparer.Ordinal);
        return [.. kept.Where(l => !again.Contains(IdKey(JsonNode.Parse(l)?["formid"]?.ToString() ?? ""))), .. freshRows];
    }
}
