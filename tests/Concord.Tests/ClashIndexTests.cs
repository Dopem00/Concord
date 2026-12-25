using Concord.Core.Clash;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Tests;

/// <summary>Record clashes, the index: which plugins have a record, what is kept between runs, and what is named as not
/// checked. Small plugins built byte by byte in a temp folder.</summary>
public static class ClashIndexTests
{
    private sealed class Bench : IDisposable
    {
        public readonly string Dir = Directory.CreateTempSubdirectory("concord-clash-").FullName;
        public string Cache => Path.Combine(Dir, "ws", "cache", "record-clashes.bin");
        private readonly List<ClashIndex> _open = [];

        public void Save(string name, Action<EspBuilder> fill)
        {
            var b = new EspBuilder();
            fill(b);
            b.Save(Dir, name);
        }

        public string File(string name) => Path.Combine(Dir, name);

        /// <summary>The mod is the plugin's name without its extension; a name "mod|plugin" says it.</summary>
        public ClashIndex Index(params string[] plugins)
        {
            var active = plugins.Select(p => p.Split('|') is [var mod, var name]
                ? new ClashIndex.Active(name, mod, File(name)) : new ClashIndex.Active(p, Path.GetFileNameWithoutExtension(p), File(p))).ToList();
            Directory.CreateDirectory(Path.Combine(Dir, "ws", "cache"));
            var ws = Workspace.Init(new Instance(Dir), "Test", Path.Combine(Dir, "ws"));
            var i = new ClashIndex(active, HashCache.Load(ws), Cache);
            _open.Add(i);
            return i;
        }

        public Bench()
        {
            System.IO.File.WriteAllText(Path.Combine(Dir, "ModOrganizer.ini"), $"[General]\ngamePath={Dir.Replace('\\', '/')}\nselected_profile=Test\n");
            Directory.CreateDirectory(Path.Combine(Dir, "profiles", "Test"));
        }

        public void Dispose()
        {
            foreach (var i in _open) i.Dispose();
            try { Directory.Delete(Dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static byte[] Weapon(uint id, string edid, uint flags = 0, bool compress = false) =>
        EspBuilder.Record("WEAP", id, EspBuilder.Sub("EDID", EspBuilder.Z(edid)), flags, compress);

    private static string Edid(ClashIndex i, ClashLink l) =>
        Assert.NotNull(i.Read(l), "the record").Text(EspRecords.Sig("EDID"));

    private static string Names(ClashIndex i, ClashChain? c) =>
        string.Join(" > ", Assert.NotNull(c, "the chain").Links.Select(l => i.Plugins[l.Plugin].Name));

    private static ulong Key(ClashIndex i, string plugin, uint id) => XfixLoadOrder.Key(i.LoadOrder.IndexOf(plugin), id);

    /// <summary>Base.esm (three weapons), A.esp and B.esp (both change the first, B also the second).</summary>
    private static void Three(Bench t)
    {
        t.Save("Base.esm", b => b.Top("WEAP", Weapon(0x801, "One"), Weapon(0x802, "Two"), Weapon(0x803, "Three")));
        t.Save("A.esp", b => b.Master("Base.esm").Top("WEAP", Weapon(0x801, "OneA"), Weapon(0x01000801, "MineA")));
        t.Save("B.esp", b => b.Master("Base.esm").Top("WEAP", Weapon(0x801, "OneB"), Weapon(0x802, "TwoB")));
    }

    [Test]
    public static void Clash_index_lists_the_plugins_of_a_record_in_load_order()
    {
        using var t = new Bench();
        Three(t);
        var i = t.Index("Base.esm", "A.esp", "B.esp");
        Assert.Equal(7, i.Records, "records");
        Assert.Equal(4, i.Chains.Different, "different records");
        Assert.Equal(2, i.Chains.Count, "in two or more");
        Assert.Equal(1, i.Chains.SharedByThree, "in three or more");
        Assert.Equal(3, i.Chains.Longest, "longest");
        var one = i.Chains.Find(Key(i, "Base.esm", 0x801))!;
        Assert.Equal("Base.esm > A.esp > B.esp", Names(i, one), "chain");
        Assert.Equal("One OneA OneB", string.Join(" ", one.Links.Select(l => Edid(i, l))), "bodies");
        Assert.Equal("WEAP", one.Type, "type");
        Assert.Equal("000801:Base.esm", i.Id(one.Key), "id");
        Assert.Null(i.Chains.Find(Key(i, "Base.esm", 0x803)), "a record of one plugin");
        // a story asks for those too, and for every record of a kind
        Assert.Equal("Base.esm", Names(i, new ClashChain(0, i.All(Key(i, "Base.esm", 0x803)))), "found all the same");
        Assert.Equal("B.esp", i.Plugins[i.Find(one.Key)!.Value.Plugin].Name, "the version the game uses");
        Assert.True(i.Find(Key(i, "Base.esm", 0x999)) == null && i.All(XfixLoadOrder.None).Length == 0, "nothing there");
        Assert.True(i.OfType(0, "WEAP").Any() && !i.OfType(0, "DOOR").Any(), "by kind");
        Assert.Equal(1, i.Chains.SharedBy(i.PluginsOf("A")).Count(), "shared by A");
        Assert.Equal("A=1 B=2 Base=2", string.Join(" ", i.Chains.SharedPerMod(i.Plugins).OrderBy(m => m.Key).Select(m => $"{m.Key}={m.Value}")), "per mod");
        Assert.Equal(0, i.NotChecked.Count, "all checked");
    }

    [Test]
    public static void Clash_index_does_not_count_two_plugins_of_one_mod_as_shared()
    {
        using var t = new Bench();
        Three(t);
        var i = t.Index("Big|Base.esm", "Other|A.esp", "Big|B.esp");
        Assert.Equal(2, i.Chains.Count, "chains");
        Assert.Equal(1, i.Chains.SharedBy(i.PluginsOf("big")).Count(), "0x802 is only in the mod's own two plugins");
        Assert.Equal(1, i.Chains.SharedPerMod(i.Plugins)["Big"], "per mod");
    }

    [Test]
    public static void Clash_index_counts_a_record_twice_in_one_plugin_once_with_the_last()
    {
        using var t = new Bench();
        t.Save("Base.esm", b => b.Top("WEAP", Weapon(0x801, "One"), Weapon(0x802, "X"), Weapon(0x802, "Y")));
        t.Save("A.esp", b => b.Master("Base.esm").Top("WEAP", Weapon(0x801, "First"), Weapon(0x801, "Last")));
        var i = t.Index("Base.esm", "A.esp");
        Assert.Equal(1, i.Chains.Count, "0x802 is twice in one plugin, not in two");
        var c = i.Chains[0];
        Assert.Equal("Base.esm > A.esp", Names(i, c), "chain");
        Assert.Equal("Last", Edid(i, c.Winner), "the last one counts");
    }

    [Test]
    public static void Clash_index_keeps_the_cache_of_a_moved_plugin()
    {
        using var t = new Bench();
        Three(t);
        var first = t.Index("Base.esm", "A.esp", "B.esp");
        Assert.Equal(3, first.FromFile, "first run reads all");
        var stamp = File.ReadAllBytes(t.Cache);
        var moved = t.Index("Base.esm", "B.esp", "A.esp");
        Assert.Equal(0, moved.FromFile, "nothing read again");
        Assert.Equal(3, moved.FromCache, "all from the cache");
        var c = moved.Chains.Find(Key(moved, "Base.esm", 0x801))!;
        Assert.Equal("Base.esm > B.esp > A.esp", Names(moved, c), "new order");
        Assert.Equal("OneA", Edid(moved, c.Winner), "new winner");
        Assert.True(first.ListKey != moved.ListKey, "the list changed");
        Assert.True(stamp.SequenceEqual(File.ReadAllBytes(t.Cache)), "the cache file is not written again");

        // a master in front moves every number: B's own headers are still good
        t.Save("New.esm", b => b.Top("WEAP", Weapon(0x801, "Other")));
        var shifted = t.Index("New.esm", "Base.esm", "A.esp", "B.esp");
        Assert.Equal(1, shifted.FromFile, "only the new one is read");
        Assert.Equal("Base.esm > A.esp > B.esp", Names(shifted, shifted.Chains.Find(Key(shifted, "Base.esm", 0x801))), "same chain");
    }

    [Test]
    public static void Clash_index_reads_an_edited_plugin_again()
    {
        using var t = new Bench();
        Three(t);
        t.Index("Base.esm", "A.esp", "B.esp");
        t.Save("B.esp", b => b.Master("Base.esm").Top("WEAP", Weapon(0x801, "OneB"), Weapon(0x803, "TwoB")));
        File.SetLastWriteTimeUtc(t.File("B.esp"), DateTime.UtcNow.AddMinutes(1));
        var i = t.Index("Base.esm", "A.esp", "B.esp");
        Assert.Equal(1, i.FromFile, "only B is read");
        Assert.Null(i.Chains.Find(Key(i, "Base.esm", 0x802)), "B no longer has 0x802");
        Assert.Equal("Base.esm > B.esp", Names(i, i.Chains.Find(Key(i, "Base.esm", 0x803))), "B has 0x803 now");
    }

    [Test]
    public static void Clash_index_reads_the_files_when_the_cache_is_damaged()
    {
        using var t = new Bench();
        Three(t);
        t.Index("Base.esm", "A.esp", "B.esp");
        var good = File.ReadAllBytes(t.Cache);
        var last = (byte[])good.Clone();
        last[^5] ^= 1; // one bit in the last plugin's headers
        foreach (var (bytes, read, what) in new[]
                 {
                     (last, 1, "one bit"), (good[..^40], 1, "cut"), (good[..100], 3, "cut in the table"), ([], 3, "empty"),
                     ([.. "not ours, but long enough to look at"u8], 3, "another file"),
                 })
        {
            File.WriteAllBytes(t.Cache, bytes);
            var i = t.Index("Base.esm", "A.esp", "B.esp");
            Assert.Equal(read, i.FromFile, $"{what}: read again");
            Assert.Equal(2, i.Chains.Count, $"{what}: chains");
            Assert.Equal(0, t.Index("Base.esm", "A.esp", "B.esp").FromFile, $"{what}: the cache is good again");
        }
    }

    [Test]
    public static void Clash_index_names_a_cut_missing_or_unreadable_plugin_as_not_checked()
    {
        using var t = new Bench();
        Three(t);
        var whole = File.ReadAllBytes(t.File("B.esp"));
        // in a body, in a record header, and at the end of a record (only the group says that more should follow)
        var second = whole.Length - Weapon(0x802, "TwoB").Length;
        foreach (var cut in new[] { whole.Length - 3, second + 10, second })
        {
            File.WriteAllBytes(t.File("Cut.esp"), whole[..cut]);
            for (var run = 0; run < 2; run++) // from the file, then from the cache
            {
                var i = t.Index("Base.esm", "A.esp", "Cut.esp");
                var p = i.NotChecked.Single();
                Assert.Equal("Cut.esp / Cut", $"{p.Plugin} / {p.Mod}", $"cut at {cut}");
                Assert.Contains("cut off", p.Why, $"cut at {cut}");
                Assert.False(i.Plugins[2].Checked, "not checked");
                Assert.Equal("Base.esm > A.esp", Names(i, i.Chains.Find(Key(i, "Base.esm", 0x801))), "in no chain");
            }
        }

        File.WriteAllText(t.File("Text.esp"), "this is a text file, not a plugin");
        File.WriteAllBytes(t.File("Empty.esp"), []);
        using (new FileStream(t.File("B.esp"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var i = t.Index("Base.esm", "Gone.esp", "Text.esp", "Empty.esp", "B.esp", "A.esp");
            Assert.Equal("Gone.esp Text.esp Empty.esp B.esp", string.Join(" ", i.NotChecked.Select(p => p.Plugin)), "named");
            var why = i.NotChecked.Select(p => p.Why).ToList();
            Assert.Contains("Its file is not there", why[0], "gone");
            Assert.Contains("not a Skyrim plugin", why[1], "text");
            Assert.Contains("not a Skyrim plugin", why[2], "empty");
            Assert.Contains("could not be opened", why[3], "locked");
            Assert.Equal("Base.esm > A.esp", Names(i, i.Chains.Find(Key(i, "Base.esm", 0x801))), "the others are read");
        }
    }

    [Test]
    public static void Clash_index_names_records_of_a_master_that_is_not_there()
    {
        using var t = new Bench();
        Three(t);
        var i = t.Index("A.esp", "B.esp"); // Base.esm is off
        Assert.Equal(0, i.Chains.Count, "no chain is guessed");
        Assert.Equal("A.esp 1, B.esp 2", string.Join(", ", i.NotChecked.Select(p => $"{p.Plugin} {p.Records}")), "counted");
        Assert.Contains("Base.esm", i.NotChecked.First().Why, "the master is named");
    }

    [Test]
    public static void Clash_index_says_when_one_record_cannot_be_read()
    {
        using var t = new Bench();
        Three(t);
        var bad = Weapon(0x801, new string('x', 200), compress: true);
        for (var b = 28; b < bad.Length; b++) bad[b] = 0xEE; // the packed data; the header stays
        t.Save("Bad.esp", b => b.Master("Base.esm").Top("WEAP", bad, Weapon(0x802, "Fine")));
        var i = t.Index("Base.esm", "Bad.esp");
        Assert.Equal(2, i.Chains.Count, "headers are fine");
        var c = i.Chains.Find(Key(i, "Base.esm", 0x801))!;
        Assert.True(i.Read(c.Winner) == null && i.Read(c.Winner) == null, "no body");
        Assert.Equal("Fine", Edid(i, i.Chains.Find(Key(i, "Base.esm", 0x802))!.Winner), "the next one reads");
        var p = i.NotChecked.Single();
        Assert.Equal("Bad.esp 1", $"{p.Plugin} {p.Records}", "named once");

        // replaced after the index was made: never another record's bytes
        t.Save("Base.esm", b => b.Top("WEAP", Weapon(0x804, "Longer name than before"), Weapon(0x801, "One")));
        Assert.Null(i.Read(c.Links[0]), "the file changed");
    }

    [Test]
    public static void Clash_index_reads_compressed_records()
    {
        using var t = new Bench();
        Three(t);
        t.Save("Packed.esp", b => b.Master("Base.esm").Top("WEAP", Weapon(0x801, new string('p', 300), 0x20, compress: true)));
        var i = t.Index("Base.esm", "Packed.esp");
        var w = i.Chains[0].Winner;
        Assert.True(w.Head.Compressed && w.Head.Deleted, "flags");
        Assert.Equal(new string('p', 300), Edid(i, w), "unpacked");
    }

    [Test]
    public static void Clash_index_uses_three_digits_for_light_plugins()
    {
        using var t = new Bench();
        Three(t);
        t.Save("Flagged.esp", b => b.Light().Master("Base.esm").Top("WEAP", Weapon(0x01000812, "Own"), Weapon(0x802, "Two")));
        t.Save("Second.esl", b => b.Top("WEAP", Weapon(0x00000812, "Esl")));
        // digits above the three are ignored: 0x5812 of a light plugin is 0x812
        t.Save("Patch.esp", b => b.Master("Base.esm").Master("Flagged.esp").Master("Second.esl")
            .Top("WEAP", Weapon(0x01000812, "Own2"), Weapon(0x02005812, "Esl2"), Weapon(0x00005801, "Full")));
        var i = t.Index("Base.esm", "Flagged.esp", "Second.esl", "Patch.esp");
        var own = i.Chains.Find(Key(i, "Flagged.esp", 0x812))!;
        var esl = i.Chains.Find(Key(i, "Second.esl", 0x812))!;
        Assert.Equal("Flagged.esp > Patch.esp", Names(i, own), "flagged");
        Assert.Equal("Second.esl > Patch.esp", Names(i, esl), "esl");
        Assert.Equal("FE000812 FE001812", $"{i.FormId(own.Key)} {i.FormId(esl.Key)}", "as xEdit shows them");
        Assert.Equal("000812:Flagged.esp", i.Id(own.Key), "id");
        Assert.Equal("01000801", i.FormId(Key(i, "Patch.esp", 0x801)), "a light plugin takes no full number");
        Assert.Equal(Key(i, "Base.esm", 0x5801), i.Resolve(3, 0x5801), "a full plugin keeps all six digits");
    }

    [Test]
    public static void Clash_index_knows_the_cell_and_world_of_a_record()
    {
        using var t = new Bench();
        static byte[] Refr(uint id) => EspBuilder.Record("REFR", id, EspBuilder.Sub("NAME", EspBuilder.U32(0x801)));
        t.Save("Base.esm", b => b.Interior(0x900, [], Refr(0x901))
            .Top("WRLD", EspBuilder.Record("WRLD", 0xA00, []), EspBuilder.Group(0xA00, 1, EspBuilder.Record("CELL", 0xA01, []),
                EspBuilder.Group(0xA01, 6, EspBuilder.Group(0xA01, 8, Refr(0xA02)))))
            .Top("DIAL", EspBuilder.Record("DIAL", 0xB00, []), EspBuilder.Group(0xB00, 7, EspBuilder.Record("INFO", 0xB01, [])))
            .Top("WEAP", Weapon(0x801, "After")));
        File.Copy(t.File("Base.esm"), t.File("Same.esp"));
        // Same.esp has no master, so its records are its own: read the headers directly
        var heads = ClashIndex.Scan(t.File("Same.esp")).Heads.ToDictionary(h => h.FormId);
        Assert.Equal((0x900u, 9, 0u), (heads[0x901].Parent, heads[0x901].Group, heads[0x901].World), "interior, temporary");
        Assert.Equal((0xA01u, 8, 0xA00u), (heads[0xA02].Parent, heads[0xA02].Group, heads[0xA02].World), "outside, persistent");
        Assert.Equal((0u, 0, 0xA00u), (heads[0xA01].Parent, heads[0xA01].Group, heads[0xA01].World), "the cell itself");
        Assert.Equal((0xB00u, 7), (heads[0xB01].Parent, heads[0xB01].Group), "a line of its topic");
        Assert.Equal((0u, 0, 0u), (heads[0x801].Parent, heads[0x801].Group, heads[0x801].World), "after the groups");
        Assert.Equal(2, t.Index("Base.esm", "Same.esp").Plugins.Count(p => p.Records == heads.Count), "same content, one cache entry");
        Assert.Equal(1, t.Index("Same.esp").FromCache, "found by content");
    }

    /// <summary>count, size, (id, offset), texts; with a length in front of each text in the .dlstrings form.</summary>
    private static byte[] Strings(bool lengths, params (uint Id, byte[] Text)[] texts)
    {
        var data = new List<byte>();
        var dir = new List<uint>();
        foreach (var (id, text) in texts)
        {
            dir.AddRange([id, (uint)data.Count]);
            if (lengths) data.AddRange(EspBuilder.U32((uint)text.Length + 1));
            data.AddRange([.. text, 0]);
        }
        return [.. EspBuilder.U32((uint)texts.Length, (uint)data.Count), .. EspBuilder.U32([.. dir]), .. data];
    }

    [Test]
    public static void Clash_index_reads_the_texts_of_a_localized_plugin()
    {
        using var box = new Sandbox();
        var esp = new EspBuilder().Top("WEAP", EspBuilder.Record("WEAP", 0x801, EspBuilder.Sub("FULL", EspBuilder.U32(7)))).Build();
        BitConverter.GetBytes(BitConverter.ToUInt32(esp, 8) | EspHeader.FlagLocalized).CopyTo(esp, 8);
        var mod = Path.Combine(box.Root, "mods", "Config Mod");
        Directory.CreateDirectory(Path.Combine(mod, "Strings"));
        File.WriteAllBytes(Path.Combine(mod, "Local.esp"), esp);
        new EspBuilder().Master("Local.esp").Top("WEAP", EspBuilder.Record("WEAP", 0x801, EspBuilder.Sub("FULL", EspBuilder.Z("Plain")))).Save(mod, "Plain.esp");
        File.WriteAllBytes(Path.Combine(mod, "Strings", "Local_English.STRINGS"),
            Strings(false, (7, [.. "Sword"u8]), (8, [.. "Épée"u8]), (9, [0xC9, (byte)'t', 0xE9]))); // UTF-8, then Windows-1252
        File.WriteAllBytes(Path.Combine(mod, "Strings", "Local_English.DLSTRINGS"), Strings(true, (12, [.. "A long text"u8])));
        box.Write("profiles/Test/plugins.txt", "*Local.esp\n*Plain.esp\n");
        box.Write("profiles/Test/loadorder.txt", "Local.esp\nPlain.esp\n");

        var ws = Workspace.Open(box.Ws);
        var profile = ws.OpenProfile(new Instance(box.Root));
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        using var i = ClashIndex.Open(ws, ClashIndex.ActivePlugins(profile, v), HashCache.Load(ws));
        var p = i.Plugins.Single(x => x.Name == "Local.esp");
        Assert.True(p.Localized && p.Mod == "Config Mod" && !i.Plugins.Single(x => x.Name == "Plain.esp").Localized, "flags and mod");
        Assert.Equal("Sword|Épée|Été|A long text", string.Join("|", new uint[] { 7, 8, 9, 12 }.Select(n => i.Text(p.Index, n))), "texts");
        Assert.Equal("", i.Text(p.Index, 0), "number 0 is no text");
        Assert.Null(i.Text(p.Index, 99), "a number no file has");
        Assert.Equal("Local.esp > Plain.esp", Names(i, i.Chains[0]), "chain");
        // the sandbox has no game files: the five base masters are named, nothing else
        Assert.Equal(5, i.NotChecked.Count, "not checked");
        Assert.True(File.Exists(ClashFiles.Cache(ws)), "the cache is in the workspace");
    }

    [Test]
    public static void Clash_verdict_key_follows_only_what_a_verdict_uses()
    {
        using var t = new Bench();
        Three(t);
        t.Save("Far.esp", b => b.Top("WEAP", Weapon(0x801, "Far")));
        static string? KeyOf(ClashIndex i, int rules = 1, params string[] extra) => i.VerdictKey(i.Chains.SharedBy(i.PluginsOf("A")), rules, extra);
        var key = KeyOf(t.Index("Base.esm", "A.esp", "B.esp", "Far.esp"));
        Assert.NotNull(key, "a key");
        Assert.Equal(key, KeyOf(t.Index("Base.esm", "A.esp", "B.esp")), "a plugin at the end that shares nothing");
        Assert.True(key != KeyOf(t.Index("Base.esm", "B.esp", "A.esp")), "the order");
        Assert.True(key != KeyOf(t.Index("Base.esm", "A.esp")), "a plugin less");
        Assert.True(key != KeyOf(t.Index("Base.esm", "A.esp", "B.esp"), 2), "the rules");
        Assert.True(key != KeyOf(t.Index("Base.esm", "A.esp", "B.esp"), 1, "modgroup x"), "what the caller adds");
        Assert.True(key != KeyOf(t.Index("Base.esm", "A.esp", "Renamed|B.esp")), "the mod");
        t.Save("B.esp", b => b.Master("Base.esm").Top("WEAP", Weapon(0x801, "Else"), Weapon(0x802, "TwoB")));
        File.SetLastWriteTimeUtc(t.File("B.esp"), DateTime.UtcNow.AddMinutes(1));
        Assert.True(key != KeyOf(t.Index("Base.esm", "A.esp", "B.esp")), "the content");
    }

    [Test]
    public static void Clash_state_files_have_names_windows_takes_and_read_back()
    {
        Assert.Equal("Lux.jsonl", ClashFiles.RowsName("Lux"), "a plain name");
        Assert.True(ClashFiles.RowsName("<overwrite>") is var o && o.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                    o != ClashFiles.RowsName("_overwrite_"), "a layer that is no file name");
        var text = Json.Serialize(new ClashRow
        {
            Id = "000801:Base.esm", Side = ClashSide.Loses, Verdict = ClashVerdict.Wanted, Wanted = ClashWanted.Both,
            Fields = [new ClashField { Field = "DATA", How = ClashHow.Undone, Verdict = ClashVerdict.Look, Rule = 9 }],
        });
        Assert.Contains("\"verdict\":\"wanted\"", text.Replace(" ", ""), "words, not numbers");
        Assert.Contains("\"form_id\"", text, "snake case");
        Assert.False(text.Contains("editor_id"), "a null is left out");
        Assert.True(ClashVerdict.Look > ClashVerdict.Wanted && ClashVerdict.Wanted > ClashVerdict.Harmless, "worst last");
    }
}
