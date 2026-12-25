using System.Text;
using Concord.Core.Clash;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;
using static Concord.Tests.ClashLab;

namespace Concord.Tests;

/// <summary>Record clashes, "Put mine back": small plugins on disk, a choice, the patch, and the patch's own bytes against what
/// they must be. Most lists are Base.esm (makes the record), Mine.esp (the player's mod) and Later.esp (used now).</summary>
public static class ClashPatchTests
{
    private const string Base = "Base.esm", Mine = "Mine.esp", Later = "Later.esp";

    private sealed class Bench : IDisposable
    {
        public readonly string Dir = Directory.CreateTempSubdirectory("concord-clashfix-").FullName;
        public string Mods => Path.Combine(Dir, "mods");
        public string Backups { get => field ?? Path.Combine(Dir, "backups"); set; }
        public string State => Path.Combine(Dir, "state");
        public string LedgerFile => Path.Combine(Dir, "ledger", "changes.jsonl");
        public readonly ClashDecisions Decisions = new();
        private readonly List<ClashIndex.Active> _active = [];
        private readonly Workspace _ws;
        private ClashIndex? _index;

        public Bench()
        {
            Directory.CreateDirectory(Mods);
            Directory.CreateDirectory(Path.Combine(Dir, "profiles", "Test"));
            File.WriteAllText(Path.Combine(Dir, "ModOrganizer.ini"), "[General]\nselected_profile=Test\n");
            _ws = Workspace.Init(new Instance(Dir), "Test", Path.Combine(Dir, "ws"));
        }

        /// <summary>A plugin at the end of the list, or a new version of one that is there. Its mod has its name without the extension.</summary>
        public void Save(string name, string[] masters, Action<EspBuilder> fill, string? mod = null, bool light = false, IReadOnlyList<Provider>? texts = null)
        {
            _index?.Dispose();
            _index = null;
            var b = new EspBuilder();
            foreach (var m in masters) b.Master(m);
            if (light) b.Light();
            fill(b);
            var esp = b.Build();
            if (texts != null) BitConverter.GetBytes(BitConverter.ToUInt32(esp, 8) | EspHeader.FlagLocalized).CopyTo(esp, 8);
            File.WriteAllBytes(Path.Combine(Dir, name), esp);
            _active.RemoveAll(a => a.Name == name);
            _active.Add(new ClashIndex.Active(name, mod ?? Path.GetFileNameWithoutExtension(name), Path.Combine(Dir, name), texts));
        }

        /// <summary>One record (number 0x801 of Base.esm) in the three plugins.</summary>
        public void Three(string type, byte[] first, byte[] mine, byte[] later, bool compress = false)
        {
            Save(Base, [], b => b.Top(type, EspBuilder.Record(type, 0x801, first)));
            Save(Mine, [Base], b => b.Top(type, EspBuilder.Record(type, 0x801, mine, 0, compress)));
            Save(Later, [Base], b => b.Top(type, EspBuilder.Record(type, 0x801, later, 0, compress)));
        }

        public ClashIndex Index => _index ??= new ClashIndex(_active, HashCache.Load(_ws), null);

        /// <summary>"Put mine back" for every record a mod loses, or for one.</summary>
        public int Choose(string mod = "Mine", string? record = null)
        {
            var rows = new ClashRules(Index, ModGroups.None).Judge(mod, Index.Chains.SharedBy(Index.PluginsOf(mod))).Rows
                .Where(r => r.Side == ClashSide.Loses && (record == null || r.Id == record)).ToList();
            Decisions.Set(mod, rows, ClashDecisions.Mine);
            return rows.Count;
        }

        public ClashPatchPlan Build() => ClashPatch.Build(Index, ModGroups.None, Decisions);

        /// <summary>The patch, which must be writable and pass both read-backs from a file.</summary>
        public ClashPatchPlan Good(string what)
        {
            var plan = Build();
            Assert.Null(plan.Refusal, what + " " + string.Join(" ", plan.Skipped.Select(s => s.Why)));
            var file = Path.Combine(Dir, "check.esp");
            File.WriteAllBytes(file, plan.Bytes);
            var (ok, lines) = ClashPatch.Verify(file, Index, plan);
            Assert.True(ok, what + ": " + string.Join(" | ", lines));
            return plan;
        }

        public ClashFixPreview Preview(ClashPatchPlan plan, DateTime now) => ClashPatch.Preview(plan, Mods, State, _ => false, [], false, now);

        public XfixWriteSession? Apply(ClashPatchPlan plan, ClashFixPreview seen, DateTime now, Func<string, (bool, List<string>)>? verify = null, string running = "") =>
            ClashPatch.Apply(Preview(plan, now), seen, plan.Bytes, Mods, State, LedgerFile, Backups,
                running == "" ? new HashSet<string>() : new HashSet<string> { running }, verify ?? (p => ClashPatch.Verify(p, Index, plan)), "user", now);

        public void Dispose()
        {
            _index?.Dispose();
            try { Directory.Delete(Dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static byte[] All(params byte[][] parts) => [.. parts.SelectMany(p => p)];
    private static byte[] U16(params int[] v) => [.. v.SelectMany(x => BitConverter.GetBytes((ushort)x))];
    private static byte[] F(params float[] v) => EspBuilder.F32(v);
    private static byte[] U(params uint[] v) => EspBuilder.U32(v);
    private static byte[] Entry(int level, uint item, int count) => Sub("LVLO", All(U16(level, 0), U(item), U16(count, 0)));
    private static byte[] Effect(uint effect, float size) => All(Num("EFID", effect), Sub("EFIT", All(F(size), U(0, 0))));
    private static byte[] Id(string s) => Text("EDID", s);
    private static byte[] Full(string s) => Text("FULL", s);

    private static List<EspRecord> Records(byte[] plugin)
    {
        var l = new List<EspRecord>();
        Assert.True(EspRecords.Walk(plugin, null, l.Add), "the plugin is whole");
        return l;
    }

    private static EspRecord One(ClashPatchPlan plan, string type) => Records(plan.Bytes).Single(r => r.Signature == type);

    private static string Show(IEnumerable<(uint Sig, ReadOnlyMemory<byte> Data)> subs) =>
        string.Join(" ", subs.Select(s => $"{EspRecords.SigName(s.Sig)}:{Convert.ToHexString(s.Data.Span)}"));

    private static string Show(byte[] body) => Show(new EspRecord { Body = body }.Subs());

    /// <summary>The whole record in the patch is these bytes: nothing but the chosen fields differs from the version used before.</summary>
    private static ClashPatchPlan Gives(string type, byte[] first, byte[] mine, byte[] later, byte[] expected, string? what = null)
    {
        using var t = new Bench();
        t.Three(type, first, mine, later);
        Assert.Equal(1, t.Choose(), $"{what ?? type}: one lost record");
        var plan = t.Good(what ?? type);
        Assert.Equal(Show(expected), Show(One(plan, type).Subs()), what ?? type);
        Assert.Equal(Base, string.Join(",", plan.Masters), "masters");
        return plan;
    }

    // ---------------------------------------------------------------- the 17 types

    [Test]
    public static void Clash_fix_weapon()
    {
        byte[] W(string name, uint value, float weight, int damage, float speed) =>
            All(Id("Sword"), Full(name), Sub("DATA", All(U(value), F(weight), U16(damage))), Sub("DNAM", All(U(1), F(speed), new byte[92])));
        var plan = Gives("WEAP", W("Sword", 10, 5, 7, 1), W("Sword", 25, 5, 9, 1), W("Blade", 10, 6, 7, 1.5f), W("Blade", 25, 6, 9, 1.5f));
        var r = plan.Records.Single();
        Assert.Equal($"000801:{Base} {Later} DATA", $"{r.Id} {r.Base} {string.Join(",", r.Fields.Select(f => f.Field))}", "the preview's record");
        Assert.Equal($"Mine {Mine}", $"{r.Fields[0].Mod} {r.Fields[0].From}", "where the value comes from");
        Assert.True(r.Fields[0].Old.Contains("10") && r.Fields[0].New.Contains("25"), $"old and new: {r.Fields[0].Old} -> {r.Fields[0].New}");
    }

    /// <summary>The land patch holds copies of cells, with the choices in them. It is not a mod that has the player's value.</summary>
    [Test]
    public static void Clash_fix_keeps_a_choice_that_the_land_patch_copied()
    {
        using var t = new Bench();
        byte[] M(uint value) => All(Id("Cup"), Full("Cup"), Sub("DATA", All(U(value), F(1))));
        t.Three("MISC", M(1), M(5), M(1));
        Assert.Equal(1, t.Choose(), "one choice");
        t.Save("Concord - " + LandBack.Title + " Patch.esp", [Base], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, M(5))));
        Assert.True(LandBack.IsOurs("Concord - " + LandBack.Title + " Patch.esp"), "the name of the land patch");
        Assert.Equal(1, t.Good("with the land patch on").Records.Count, "the choice is written again");
    }

    [Test]
    public static void Clash_fix_armor()
    {
        byte[] A(uint slots, uint rating, uint[] words, uint[] arma) => All(Id("Helm"), Full("Helm"), Sub("BOD2", U(slots, 1)),
            Num("KSIZ", (uint)words.Length), Num("KWDA", words), [.. arma.SelectMany(a => Num("MODL", a))], Num("DATA", 100, 0x40A00000), Num("DNAM", rating));
        // the slots are yes/no marks: each mod's own one stays
        Gives("ARMO", A(4, 1000, [0x900], [0x910, 0x911]), A(0x104, 2000, [0x900], [0x910, 0x911, 0x912]), A(6, 1000, [0x900, 0x901], [0x910, 0x911]),
            A(0x106, 2000, [0x900, 0x901], [0x910, 0x911, 0x912]));
    }

    [Test]
    public static void Clash_fix_ammo()
    {
        byte[] A(uint projectile, float damage, uint value) => All(Id("Arrow"), Full("Arrow"), Sub("DATA", All(U(projectile, 0), F(damage), U(value))));
        Gives("AMMO", A(0x900, 8, 1), A(0x901, 12, 1), A(0x900, 8, 3), A(0x901, 12, 3));
    }

    [Test]
    public static void Clash_fix_misc_key_soul_gem_apparatus()
    {
        byte[] V(uint value, float weight, params byte[][] more) => All([Id("Thing"), Full("Thing"), .. more, Sub("DATA", All(U(value), F(weight)))]);
        foreach (var type in new[] { "MISC", "KEYM" }) Gives(type, V(1, 1), V(50, 1), V(1, 0.5f), V(50, 0.5f));
        byte[] Gem(byte soul, uint value) => All(Id("Gem"), Full("Gem"), Sub("DATA", All(U(value), F(1))), Sub("SOUL", soul), Sub("SLCP", 5), Num("NAM0", 0x900));
        Gives("SLGM", Gem(0, 10), Gem(5, 10), Gem(0, 20), Gem(5, 20));
        byte[] Mortar(uint quality, uint value) => All(Id("Mortar"), Full("Mortar"), Num("QUAL", quality), Sub("DATA", All(U(value), F(1))));
        Gives("APPA", Mortar(0, 10), Mortar(3, 10), Mortar(0, 20), Mortar(3, 20));
    }

    [Test]
    public static void Clash_fix_potion_ingredient_scroll()
    {
        byte[] P(string name, uint value, params byte[][] effects) =>
            All([Id("Potion"), Full(name), Sub("DATA", F(0.5f)), Sub("ENIT", All(U(value, 1, 0x900), F(0), U(0x901))), .. effects]);
        Gives("ALCH", P("Potion", 10, Effect(0x910, 5)), P("Potion", 30, Effect(0x910, 5), Effect(0x911, 2)), P("Brew", 10, Effect(0x910, 5)),
            P("Brew", 30, Effect(0x910, 5), Effect(0x911, 2)));
        byte[] I(uint price, uint value) => All(Id("Herb"), Full("Herb"), Sub("DATA", All(U(value), F(0.1f))), Sub("ENIT", U(price, 0)), Effect(0x910, 5), Effect(0x911, 5));
        Gives("INGR", I(3, 1), I(9, 1), I(3, 2), I(9, 2));
        byte[] S(uint value, float time) => All(Id("Scroll"), Full("Scroll"), Num("ETYP", 0x920), Sub("DATA", All(U(value), F(0.5f))),
            Sub("SPIT", All(U(10, 0, 0), F(time), U(1, 0, 0, 0, 0x930))), Effect(0x910, 5));
        Gives("SCRL", S(10, 1), S(99, 1), S(10, 2), S(99, 2));
    }

    [Test]
    public static void Clash_fix_changes_one_effect_and_keeps_the_others()
    {
        byte[] P(params byte[][] effects) => All([Id("Potion"), Full("Potion"), Sub("DATA", F(0.5f)), Sub("ENIT", All(U(10, 1, 0x900), F(0), U(0x901))), .. effects]);
        Gives("ALCH", P(Effect(0x910, 5), Effect(0x911, 2)), P(Effect(0x910, 50), Effect(0x911, 2)), P(Effect(0x910, 5), Effect(0x911, 2), Effect(0x912, 1)),
            P(Effect(0x910, 50), Effect(0x911, 2), Effect(0x912, 1)), "an effect's size");
    }

    [Test]
    public static void Clash_fix_book()
    {
        byte[] B(byte flags, uint teaches, uint value, string text) =>
            All(Id("Book"), Full("Book"), Text("DESC", text), Sub("DATA", All([flags, 0, 0xFF, 0xFF], U(teaches, value), F(1))), Text("CNAM", "A short line"));
        Gives("BOOK", B(0, 0, 5, "old"), B(0, 0, 50, "old"), B(0, 0, 5, "new"), B(0, 0, 50, "new"));
        // "teaches a spell" and the spell go back together
        Gives("BOOK", B(0, 0, 5, "old"), B(4, 0x900, 5, "old"), B(0, 0, 7, "old"), B(4, 0x900, 7, "old"), "a book that teaches a spell");
    }

    [Test]
    public static void Clash_fix_outfit()
    {
        byte[] O(params uint[] items) => All(Id("Outfit"), Num("INAM", items));
        Gives("OTFT", O(0x900, 0x901), O(0x900, 0x901, 0x902), O(0x900, 0x901, 0x903), O(0x900, 0x901, 0x902, 0x903), "both additions stay");
        Gives("OTFT", O(0x900, 0x901), O(0x901), O(0x900, 0x901, 0x903), O(0x901, 0x903), "what the mod took out goes out again");
    }

    [Test]
    public static void Clash_fix_leveled_lists()
    {
        foreach (var type in new[] { "LVLI", "LVLN" })
        {
            byte[] L(byte none, byte count, params byte[][] entries) => All([Id("List"), Sub("OBND", new byte[12]), Sub("LVLD", none), Sub("LVLF", 1), Sub("LLCT", count), .. entries]);
            byte[] a = Entry(1, 0x900, 1), b = Entry(10, 0x901, 1), mine = Entry(5, 0x902, 1), later = Entry(1, 0x903, 1);
            Gives(type, L(0, 2, a, b), L(25, 3, a, mine, b), L(0, 3, a, later, b), L(25, 4, a, later, mine, b), type + ": added at its level, the counter goes along");
            Gives(type, L(0, 2, a, b), L(0, 1, a), L(0, 3, a, later, b), L(0, 2, a, later), type + ": taken out");
            Gives(type, L(0, 2, a, b), L(0, 2, a, Entry(10, 0x901, 3)), L(0, 3, a, later, b), L(0, 3, a, later, Entry(10, 0x901, 3)), type + ": an entry's number");
            Gives(type, L(0, 2, a, b), L(0, 4, a, mine, mine, b), L(0, 3, a, later, b), L(0, 5, a, later, mine, mine, b), type + ": the same entry twice");
        }
    }

    [Test]
    public static void Clash_fix_person()
    {
        static byte[] Skills(byte first) => Sub("DNAM", All([first, .. new byte[35]], U16(100, 50), U16(50, 0), new byte[8]));
        byte[] N(string name, uint marks, int level, byte aggression, byte confidence, byte skill, uint[] spells, params (uint Item, uint Count)[] items) => All(
        [
            Id("Guard"), Sub("OBND", new byte[12]), Sub("ACBS", All(U(marks), U16(0, 0, level, 0, 0, 100, 35, 0, 0, 0))), Num("RNAM", 0x910),
            .. spells.Length == 0 ? new byte[0][] : [Num("SPCT", (uint)spells.Length)], .. spells.Select(s => Num("SPLO", s)),
            .. items.Length == 0 ? new byte[0][] : [Num("COCT", (uint)items.Length)], .. items.Select(i => Num("CNTO", i.Item, i.Count)),
            Sub("AIDT", All([aggression, confidence, 50, 3], new byte[16])), Num("CNAM", 0x920), Full(name), Skills(skill), Num("DOFT", 0x930),
        ]);
        // aggression and confidence share four bytes, and so do level and the marks: each mod's part stays
        var plan = Gives("NPC_",
            N("Guard", 0x10, 5, 0, 2, 15, [], (0x940, 1)),
            N("Guard", 0x12, 5, 1, 2, 40, [0x950], (0x940, 5)),
            N("Watch", 0x30, 9, 0, 4, 15, [], (0x940, 1), (0x941, 1)),
            N("Watch", 0x32, 9, 1, 4, 40, [0x950], (0x940, 5), (0x941, 1)));
        Assert.False(plan.Notes.Any(n => n.Contains("face", StringComparison.OrdinalIgnoreCase)), "no word about faces when none changes");
    }

    [Test]
    public static void Clash_fix_keeps_a_level_and_its_meaning_together()
    {
        // mark 0x80: the level is a factor of the player's level (1000 = the same level)
        byte[] N(uint marks, ushort level, ushort health = 100) =>
            All(Id("Guard"), Sub("ACBS", All(U(marks), U16(0, 0, level, 0, 0, health, 0, 0, 0, 0))), Num("RNAM", 0x910));
        Gives("NPC_", N(0x10, 10), N(0x10, 14), N(0x90, 1000), N(0x10, 14), "a fixed level over a factor");
        Gives("NPC_", N(0x10, 1), N(0x90, 1000), N(0x12, 5), N(0x92, 1000), "a factor over a fixed level");
        Gives("NPC_", N(0x10, 10), N(0x11, 10, 50), N(0x90, 1000), N(0x91, 1000, 50), "a level the mod did not change stays");
    }

    [Test]
    public static void Clash_fix_takes_a_colour_as_a_whole()
    {
        byte[] N(float r, float g, float b) => All(Id("Guard"), Sub("ACBS", new byte[24]), Num("RNAM", 0x910), Sub("QNAM", F(r, g, b)));
        Gives("NPC_", N(0.1f, 0.2f, 0.3f), N(0.5f, 0.2f, 0.3f), N(0.1f, 0.7f, 0.8f), N(0.5f, 0.2f, 0.3f), "skin colour");
    }

    [Test]
    public static void Clash_fix_knows_borrowed_sounds_and_open_doors()
    {
        int[]? At(string type, string field, int length) => XfixFieldLayout.Fids(EspRecords.Sig(type), EspRecords.Sig(field), new byte[length]);
        Assert.Equal("0", string.Join(",", At("NPC_", "CSCR", 4)!), "the actor whose sounds are used");
        Assert.True(At("REFR", "ONAM", 0) is { Length: 0 }, "open by default is a mark without data");
        Assert.True(At("REFR", "ONAM", 4) == null, "with data it is something else");
    }

    [Test]
    public static void Clash_fix_warns_about_faces()
    {
        byte[] N(uint hair, string name) => All(Id("Guard"), Sub("ACBS", new byte[24]), Num("RNAM", 0x910), Full(name), Num("PNAM", 0x960), Num("PNAM", hair));
        var plan = Gives("NPC_", N(0x961, "Guard"), N(0x962, "Guard"), N(0x961, "Watch"), N(0x962, "Watch"));
        Assert.True(plan.Notes.Any(n => n.Contains("face", StringComparison.OrdinalIgnoreCase)), "says that the face files must fit");
    }

    // ---------------------------------------------------------------- placed objects

    private static byte[] Placed(float x, float size, uint? owner = null) =>
        All([Num("NAME", 0x900), .. owner is { } o ? new[] { Num("XOWN", o) } : [], .. size != 1 ? new[] { Sub("XSCL", F(size)) } : [], Sub("DATA", F(x, 0, 0, 0, 0, 0))]);

    [Test]
    public static void Clash_fix_puts_an_object_into_its_cell()
    {
        foreach (var type in new[] { "REFR", "ACHR" })
        {
            using var t = new Bench();
            byte[] Cell(string name) => All(Id("Room"), Full(name), Sub("DATA", 1, 0));
            void Room(string plugin, string[] masters, string room, byte[] body, uint flags = 0) =>
                t.Save(plugin, masters, b => b.Interior(0x801, Cell(room), EspBuilder.Record(type, 0x802, body, flags)));
            Room(Base, [], "Room", Placed(10, 1));
            Room(Mine, [Base], "Room", Placed(99, 1), 0x800);
            Room(Later, [Base], "Hall", Placed(10, 2));
            Assert.Equal(1, t.Choose(record: "000802:" + Base), "chosen");
            var plan = t.Good(type);
            var cell = One(plan, "CELL");
            var r = One(plan, type);
            Assert.Equal(Show(Placed(99, 2)), Show(r.Subs()), type + ": moved back, the later size stays");
            Assert.Equal(0x800u, r.Flags, "and it is switched off again");
            Assert.Equal((0x801u, 0u, 9), (r.ParentCell, r.ParentWorld, r.ChildGroup), "in its cell, with the temporary ones");
            Assert.Equal(Show(Cell("Hall")), Show(cell.Subs()), "the cell as it is used now");
        }
    }

    [Test]
    public static void Clash_fix_puts_an_object_outside_into_its_world()
    {
        using var t = new Bench();
        void Out(string plugin, string[] masters, string world, byte[] body) => t.Save(plugin, masters, b => b.Top("WRLD",
            EspBuilder.Record("WRLD", 0xA00, All(Id("Land"), Full(world))), EspBuilder.Group(0xA00, 1, EspBuilder.Record("CELL", 0xA01, Sub("DATA", 2, 0)),
                EspBuilder.Group(0xA01, 6, EspBuilder.Group(0xA01, 8, EspBuilder.Record("REFR", 0xA02, body, 0x400))))));
        Out(Base, [], "Land", Placed(1, 1));
        Out(Mine, [Base], "Land", Placed(1, 1, 0x950));
        Out(Later, [Base], "Realm", Placed(5, 1));
        Assert.Equal(1, t.Choose(record: "000A02:" + Base), "chosen");
        var plan = t.Good("outside");
        var r = One(plan, "REFR");
        Assert.Equal(Show(Placed(5, 1, 0x950)), Show(r.Subs()), "the owner is back, the later place stays");
        Assert.Equal((0xA01u, 0xA00u, 8, 0x400u), (r.ParentCell, r.ParentWorld, r.ChildGroup, r.Flags), "in its world and cell, with the persistent ones");
        Assert.Equal("Realm", One(plan, "WRLD").Text(EspRecords.Sig("FULL")), "the world as it is used now");
    }

    [Test]
    public static void Clash_fix_puts_outside_cells_where_the_game_looks()
    {
        using var t = new Bench();
        byte[] Cell(string name, int x, int y) => All(Id(name), Sub("DATA", 2, 0), Sub("XCLC", All(U((uint)x, (uint)y), U(0))));
        byte[] Bare() => All(Sub("DATA", 0, 0), Num("LTMP", 0));
        void Out(string plugin, string[] masters, bool partial, byte[] always, byte[] sometimes) => t.Save(plugin, masters, b => b.Top("WRLD",
            EspBuilder.Record("WRLD", 0xA00, Id("Land")), EspBuilder.Group(0xA00, 1,
                EspBuilder.Record("CELL", 0xA01, partial ? Bare() : Cell("Always", 0, 0), partial ? 0x4400u : 0x400u),
                EspBuilder.Group(0xA01, 6, EspBuilder.Group(0xA01, 8, EspBuilder.Record("REFR", 0xA02, always, 0x400))),
                EspBuilder.Group(0xFFFF0000, 4, EspBuilder.Group(0xFFFE0001, 5,
                    EspBuilder.Record("CELL", 0xA03, partial ? Bare() : Cell("Field", -12, 9), partial ? 0x4000u : 0),
                    EspBuilder.Group(0xA03, 6, EspBuilder.Group(0xA03, 9, EspBuilder.Record("REFR", 0xA04, sometimes))))))));
        Out(Base, [], false, Placed(1, 1), Placed(1, 1));
        Out(Mine, [Base], false, Placed(1, 1, 0x950), Placed(1, 1, 0x950));
        // the later plugin has the cells only to hold its objects
        Out(Later, [Base], true, Placed(500, 1), Placed(500, 1));
        t.Choose(record: "000A02:" + Base);
        t.Choose(record: "000A04:" + Base);
        var plan = t.Good("outside cells");
        var cells = Records(plan.Bytes).Where(r => r.Signature == "CELL").ToDictionary(r => r.FormId);
        Assert.Equal(Show(Cell("Always", 0, 0)), Show(cells[0xA01].Subs()), "the last whole version of the cell, not the empty one");
        Assert.Equal(Show(Cell("Field", -12, 9)), Show(cells[0xA03].Subs()), "of both cells");
        Assert.Equal((0x400u, 0u), (cells[0xA01].Flags, cells[0xA03].Flags), "with its own marks");
        var places = Places(plan.Bytes);
        Assert.Equal("0/00000A00:1", places[0xA01], "the cell of the persistent objects is right under the world, though it has a grid field");
        Assert.Equal("0/00000A00:1/FFFF0000:4/FFFE0001:5", places[0xA03], "the other one is in its block");
    }

    /// <summary>The groups around every cell, from the outside in.</summary>
    private static Dictionary<uint, string> Places(byte[] plugin)
    {
        var places = new Dictionary<uint, string>();
        void In(int at, int end, string path)
        {
            while (at < end)
            {
                var size = BitConverter.ToInt32(plugin, at + 4);
                if (Encoding.ASCII.GetString(plugin, at, 4) != "GRUP")
                {
                    if (Encoding.ASCII.GetString(plugin, at, 4) == "CELL") places[BitConverter.ToUInt32(plugin, at + 12)] = path;
                    size += 24;
                }
                else
                {
                    var kind = BitConverter.ToInt32(plugin, at + 12);
                    In(at + 24, at + size, kind == 0 ? "0" : $"{path}/{BitConverter.ToUInt32(plugin, at + 8):X8}:{kind}");
                }
                at += size;
            }
        }
        In(24 + BitConverter.ToInt32(plugin, 4), plugin.Length, "");
        return places;
    }

    [Test]
    public static void Clash_fix_keeps_a_door_and_its_other_side_together()
    {
        // where a door leads: the door, the place, the turn, marks
        byte[] D(float x, float y, float size) => All(Num("NAME", 0x900), Sub("XTEL", All(U(0x950), F(x, y, 0, 0, 0, 0), U(0))), Sub("XSCL", F(size)), Sub("DATA", F(1, 0, 0, 0, 0, 0)));
        using var t = new Bench();
        void Room(string plugin, string[] masters, byte[] body) => t.Save(plugin, masters, b => b.Interior(0x801, All(Id("Room"), Sub("DATA", 1, 0)), EspBuilder.Record("REFR", 0x802, body)));
        Room(Base, [], D(10, 10, 1));
        Room(Mine, [Base], D(70, 10, 1));
        Room(Later, [Base], D(80, 90, 2));
        t.Choose(record: "000802:" + Base);
        Assert.Equal(Show(D(70, 10, 2)), Show(One(t.Good("a door"), "REFR").Subs()), "the place is one mod's, not x from one and y from the other");
    }

    [Test]
    public static void Clash_fix_skips_parts_of_a_number_that_are_already_there()
    {
        // magicka and stamina share four bytes: the mod changed one, the later plugin has it and changed the other
        byte[] N(ushort magicka, ushort stamina, ushort level) => All(Id("Guard"), Sub("ACBS", All(U(0), U16(magicka, stamina, level, 0, 0, 0, 0, 0, 0, 0))), Num("RNAM", 0x910));
        Gives("NPC_", N(1, 1, 5), N(2, 1, 9), N(2, 7, 5), N(2, 7, 9), "one word is there already, the other is put back");
        using var t = new Bench();
        t.Three("NPC_", N(1, 1, 5), N(2, 1, 5), N(2, 7, 5));
        if (t.Choose() == 0) return;
        var plan = t.Build();
        Assert.True(plan.Refusal != null && plan.Bytes.Length == 0, "nothing to write");
        Assert.Contains("already in the game", plan.Skipped.Single().Why, "and it says so");
    }

    // ---------------------------------------------------------------- how plugins store things

    [Test]
    public static void Clash_fix_renumbers_what_it_writes()
    {
        using var t = new Bench();
        t.Save(Base, [], b => b.Top("OTFT", EspBuilder.Record("OTFT", 0x801, All(Id("Outfit"), Num("INAM", 0x900)))));
        t.Save("Extra.esm", [], b => b.Top("ARMO", EspBuilder.Record("ARMO", 0x801, Id("Hat"))));
        t.Save("Small.esp", [], b => b.Top("ARMO", EspBuilder.Record("ARMO", 0x812, Id("Glove"))), light: true);
        // Base is the third master of Mine and the second of Later; Small's object has digits above the three that count
        t.Save(Mine, ["Extra.esm", "Small.esp", Base], b => b.Top("OTFT", EspBuilder.Record("OTFT", 0x02000801, All(Id("Outfit"), Num("INAM", 0x02000900, 0x801, 0x01005812, 0x03000844)))));
        t.Save(Later, ["Extra.esm", Base], b => b.Top("OTFT", EspBuilder.Record("OTFT", 0x01000801, All(Id("Outfit"), Num("INAM", 0x01000900, 0x02000855)))));
        t.Choose();
        var plan = t.Good("renumbered");
        Assert.Equal("Base.esm,Extra.esm,Small.esp,Mine.esp,Later.esp", string.Join(",", plan.Masters), "every plugin an item comes from, in the list's order");
        Assert.Equal(Show(All(Id("Outfit"), Num("INAM", 0x900, 0x01000801, 0x02000812, 0x03000844, 0x04000855))), Show(One(plan, "OTFT").Subs()), "each number by the patch's own masters");
        Assert.Equal(0x801u, One(plan, "OTFT").FormId, "the record's own number");
        Assert.Equal(0x200u, BitConverter.ToUInt32(plan.Bytes, 8) & 0x200, "the patch takes no full slot");
    }

    /// <summary>Every file says 00000014 for the player, also one whose first master is not Skyrim.esm: that id belongs to the
    /// game itself, not to the first master. A first master that has such a record of its own keeps it.</summary>
    [Test]
    public static void Clash_fix_keeps_the_player_the_player()
    {
        foreach (var own in new[] { false, true })
        {
            using var t = new Bench();
            t.Save("Skyrim.esm", [], b => b.Top("ARMO", EspBuilder.Record("ARMO", 0x812, Id("Boots"))));
            t.Save("Extra.esm", [], b => b.Top("ARMO", own ? [EspBuilder.Record("ARMO", 0x14, Id("Low")), EspBuilder.Record("ARMO", 0x801, Id("Hat"))] : [EspBuilder.Record("ARMO", 0x801, Id("Hat"))]));
            t.Save(Base, ["Skyrim.esm"], b => b.Top("OTFT", EspBuilder.Record("OTFT", 0x01000801, All(Id("Outfit"), Num("INAM", 0x812)))));
            t.Save(Mine, ["Extra.esm", Base], b => b.Top("OTFT", EspBuilder.Record("OTFT", 0x01000801, All(Id("Outfit"), Num("INAM", 0x14)))));
            t.Save(Later, ["Skyrim.esm", Base], b => b.Top("OTFT", EspBuilder.Record("OTFT", 0x01000801, All(Id("Outfit"), Num("INAM", 0x812)))));
            t.Choose();
            var plan = t.Good("the player");
            var first = plan.Masters.ToList().IndexOf(own ? "Extra.esm" : "Skyrim.esm");
            Assert.True(first >= 0, "the owner is a master: " + string.Join(",", plan.Masters));
            Assert.Contains(Show(Num("INAM", (uint)first << 24 | 0x14)), Show(One(plan, "OTFT").Subs()), own ? "the plugin's own record" : "the player");
        }
    }

    [Test]
    public static void Clash_fix_reads_packed_records_and_very_long_fields()
    {
        using var t = new Bench();
        static byte[] Long(string sig, byte[] d) => All(Sub("XXXX", U((uint)d.Length)), Encoding.ASCII.GetBytes(sig), U16(0), d);
        var text = Encoding.ASCII.GetBytes(new string('x', 70_000) + "\0");
        byte[] B(uint value, string name) => All(Id("Book"), Full(name), Long("DESC", text), Sub("DATA", All(U(0, 0, value), F(1))));
        t.Three("BOOK", B(5, "Book"), B(50, "Book"), B(5, "Tome"), compress: true);
        t.Choose();
        var r = One(t.Good("packed and long"), "BOOK");
        Assert.Equal(Show(B(50, "Tome")), Show(r.Subs()), "read, merged and written in full");
        Assert.Equal(0u, r.Flags & EspRecord.FlagCompressed, "written unpacked");
    }

    [Test]
    public static void Clash_fix_writes_texts_not_their_numbers()
    {
        using var t = new Bench();
        Provider File(string name, params (uint Id, string Text)[] texts)
        {
            var data = new List<byte>();
            var dir = new List<uint>();
            foreach (var (id, text) in texts)
            {
                dir.AddRange([id, (uint)data.Count]);
                data.AddRange([.. Encoding.UTF8.GetBytes(text), 0]);
            }
            var path = Path.Combine(t.Dir, name);
            System.IO.File.WriteAllBytes(path, [.. U((uint)texts.Length, (uint)data.Count), .. U([.. dir]), .. data]);
            return new Provider("Texts", true, path, null);
        }
        byte[] M(byte[] name, uint value) => All(Id("Thing"), name, Sub("DATA", All(U(value), F(1))));
        t.Save(Base, [], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, M(Num("FULL", 7), 1)), EspBuilder.Record("MISC", 0x802, M(Num("FULL", 7), 1))),
            texts: [File("Base_English.STRINGS", (7, "Thing"))]);
        t.Save(Mine, [Base], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, M(Num("FULL", 3), 1)), EspBuilder.Record("MISC", 0x802, M(Num("FULL", 4), 50))),
            texts: [File("Mine_English.STRINGS", (3, "Épée"), (4, "Thing"))]);
        t.Save(Later, [Base], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, M(Num("FULL", 9), 2)), EspBuilder.Record("MISC", 0x802, M(Num("FULL", 9), 1))),
            texts: [File("Later_English.STRINGS", (9, "Thing"))]);
        Assert.Equal(2, t.Choose(), "chosen");
        var plan = t.Good("texts");
        Assert.Equal(0u, BitConverter.ToUInt32(plan.Bytes, 8) & EspHeader.FlagLocalized, "the patch holds its texts itself");
        var (name, value) = (Records(plan.Bytes).Single(r => r.FormId == 0x801), Records(plan.Bytes).Single(r => r.FormId == 0x802));
        Assert.Equal("Épée", ClashFields.Decode(name.Sub(EspRecords.Sig("FULL"))!.Value.ToArray()), "the mod's own text");
        Assert.Equal(Show(M(Full("Thing"), 50)), Show(value.Subs()), "a text nobody chose is written out as well");
    }

    [Test]
    public static void Clash_fix_refuses_a_text_no_file_has()
    {
        using var t = new Bench();
        byte[] M(byte[] name, uint value) => All(Id("Thing"), name, Sub("DATA", All(U(value), F(1))));
        t.Save(Base, [], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, M(Full("Thing"), 1))));
        t.Save(Mine, [Base], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, M(Full("Thing"), 50))));
        t.Save(Later, [Base], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, M(Num("FULL", 9), 1))), texts: []);
        t.Choose(record: "000801:" + Base);
        var plan = t.Build();
        Assert.NotNull(plan.Refusal, "nothing is written");
        Assert.Contains("text", plan.Skipped.Single().Why, "and it says why");
    }

    [Test]
    public static void Clash_fix_names_what_it_leaves_out()
    {
        byte[] W(uint value, float weight, params byte[][] script) => All([Id("Sword"), .. script, Full("Sword"), Sub("DATA", All(U(value), F(weight), U16(7)))]);
        byte[] S(int n) => Vmad([], Script("MyScript", 0, Whole("Number", n)));
        using (var t = new Bench())
        {
            t.Three("WEAP", W(10, 5, S(1)), W(25, 5, S(2)), W(10, 6, S(1)));
            t.Choose();
            var plan = t.Good("a script beside a value");
            Assert.Equal(Show(W(25, 6, S(1))), Show(One(plan, "WEAP").Subs()), "the value is back, the script is as it was");
            Assert.Contains("scripts", plan.Records.Single().LeftOut.Single(), "and the preview says so");
        }
        using (var t = new Bench())
        {
            // a field Concord does not know may hold a FormID
            t.Three("WEAP", W(10, 5), W(25, 5), All(W(10, 6), Sub("ZZZZ", 1, 2, 3, 4)));
            t.Choose(record: "000801:" + Base);
            var plan = t.Build();
            Assert.True(plan.Refusal != null && plan.Bytes.Length == 0, "nothing is written");
            Assert.Contains("ZZZZ", plan.Skipped.Single().Why, "names the unknown field");
        }
        using (var t = new Bench())
        {
            t.Three("SPEL", All(Id("Spell"), Full("a")), All(Id("Spell"), Full("b")), All(Id("Spell"), Full("a"), Num("ETYP", 0x900)));
            t.Choose();
            Assert.Contains("Concord cannot put back ", t.Build().Skipped.Single().Why, "a type outside the list");
        }
    }

    [Test]
    public static void Clash_fix_reads_back_what_is_really_in_the_file()
    {
        using var t = new Bench();
        t.Three("MISC", Misc("Thing", 0x11111111), Misc("Thing", 0x22222222), Misc("Thing", 0x11111111, 2));
        t.Choose();
        var plan = t.Good("whole");
        var file = Path.Combine(t.Dir, "broken.esp");
        void Fails(uint from, uint to, string what)
        {
            var bytes = plan.Bytes.ToArray();
            var at = bytes.AsSpan().LastIndexOf(BitConverter.GetBytes(from));
            BitConverter.GetBytes(to).CopyTo(bytes, at);
            File.WriteAllBytes(file, bytes);
            var (ok, lines) = ClashPatch.Verify(file, t.Index, plan);
            Assert.True(!ok && lines.Any(l => l.Contains("not as planned: MISC 000801:Base.esm DATA")), what + ": " + string.Join(" | ", lines));
        }
        Fails(0x22222222, 0x11111111, "the chosen value is not there");
        Fails(0x40000000, 0x3F800000, "a value nobody chose is another one");
    }

    // ---------------------------------------------------------------- choices

    private static byte[] Misc(string name, uint value, float weight = 1) => All(Id("Thing"), Full(name), Sub("DATA", All(U(value), F(weight))));

    [Test]
    public static void Clash_fix_takes_an_answer_from_the_other_card()
    {
        // lost to two plugins: the value to Later, a look to Last. A single lost look is no reason to look (rule 14), so the
        // record is on the card of Later
        using var t = new Bench();
        byte[] M(string model, uint value) => All(Id("Thing"), Text("MODL", model), Sub("DATA", All(U(value), F(1))));
        t.Three("MISC", M("a.nif", 1), M("b.nif", 50), M("b.nif", 1));
        t.Save("Last.esp", [Base], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, M("a.nif", 1))));
        t.Choose();
        Assert.Contains("|Later.esp", t.Decisions.Items.Single().Id, "on the card of the plugin that took the value");
        Assert.Equal(Show(M("b.nif", 50)), Show(One(t.Good("two plugins"), "MISC").Subs()), "nothing changed since, so it is written");
    }

    [Test]
    public static void Clash_fix_asks_again_when_something_changed()
    {
        using var t = new Bench();
        t.Three("MISC", Misc("Thing", 1), Misc("Thing", 50), Misc("Thing", 1, 2));
        t.Choose();
        t.Good("as chosen");
        t.Three("MISC", Misc("Thing", 1), Misc("Thing", 60), Misc("Thing", 1, 2));
        var s = t.Build().Skipped.Single();
        Assert.True(s.Changed && s.Why.Contains("Changed since you decided"), "the mod's own value is another one: " + s.Why);
        t.Three("MISC", Misc("Thing", 1), Misc("Thing", 50), Misc("Thing", 3, 2));
        Assert.True(t.Build().Skipped.Single().Changed, "the value used now is another one");
        t.Three("MISC", Misc("Thing", 1), Misc("Thing", 50), Misc("Other", 1, 2));
        t.Good("a change elsewhere in the record does not count");
        t.Three("MISC", Misc("Thing", 1), Misc("Thing", 50), Misc("Thing", 50, 2));
        s = t.Build().Skipped.Single();
        Assert.True(s.Changed && s.Why.Contains("already in the game"), "nothing is lost any more: " + s.Why);
    }

    [Test]
    public static void Clash_fix_joins_two_mods_and_the_later_answer_counts()
    {
        using var t = new Bench();
        void Put(string plugin, string[] masters, byte[] body) => t.Save(plugin, masters, b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, body)));
        Put(Base, [], Misc("Thing", 1));
        Put("One.esp", [Base], Misc("First", 1, 9));
        Put("Two.esp", [Base], Misc("Second", 50));
        Put(Later, [Base], Misc("Thing", 1));
        t.Choose("One");
        t.Choose("Two");
        var plan = t.Good("two mods");
        Assert.Equal(Show(Misc("Second", 50)), Show(One(plan, "MISC").Subs()), "the answer given last takes the name and the numbers' field");
        Assert.True(plan.Records.Single().LeftOut.Count > 0 || plan.Skipped.Count > 0, "and the other mod's share is named as not put back");
        t.Decisions.Items.RemoveAll(i => i.Id.StartsWith("Two|", StringComparison.Ordinal));
        Assert.Equal(Show(Misc("First", 1, 9)), Show(One(t.Good("one left"), "MISC").Subs()), "an answer taken back leaves nothing behind");
    }

    [Test]
    public static void Clash_fix_builds_under_a_generated_plugin()
    {
        using var t = new Bench();
        t.Three("MISC", Misc("Thing", 1), Misc("Thing", 50), Misc("Later", 1));
        t.Save("Synthesis.esp", [Base], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, Misc("Made", 1, 7))));
        t.Choose();
        var plan = t.Good("generated");
        Assert.Equal(Show(Misc("Later", 50)), Show(One(plan, "MISC").Subs()), "built on the last normal plugin, not on what a program made");
        Assert.True(plan.Notes.Any(n => n.Contains("before Synthesis.esp") && n.Contains("run Synthesis again")), "says where it goes and what to run: " + string.Join(" ", plan.Notes));

        using var u = new Bench();
        u.Save(Base, [], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, Misc("Thing", 1))));
        u.Save(Mine, [Base], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, Misc("Thing", 50))));
        u.Save("Synthesis.esp", [Base], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, Misc("Thing", 1))));
        u.Choose();
        Assert.Contains("already in the game", u.Build().Skipped.Single().Why, "the program built on the mod's own version: no patch");
    }

    [Test]
    public static void Clash_fix_stops_at_254_masters()
    {
        foreach (var count in new[] { 254, 255 })
        {
            using var t = new Bench();
            // one plugin cannot have more either, so both mods have two
            var half = Enumerable.Range(0, count).GroupBy(i => i / 200).Select(g => g.ToArray()).ToArray();
            for (var i = 0; i < count; i++) t.Save($"P{i:D3}.esm", [], b => b.Top("MISC", EspBuilder.Record("MISC", 0x801, Misc("Thing", 1))), light: true);
            foreach (var (mod, value) in new[] { ("Mine", 50u), ("Later", 1u) })
                for (var h = 0; h < half.Length; h++)
                    t.Save($"{mod}{h}.esp", [.. half[h].Select(i => $"P{i:D3}.esm")],
                        b => b.Top("MISC", [.. half[h].Select((_, n) => EspBuilder.Record("MISC", (uint)n << 24 | 0x801, Misc("Thing", value, value == 1 ? 2 : 1)))]), mod);
            Assert.Equal(count, t.Choose(), "chosen");
            if (count == 254) { Assert.Equal(254, t.Good("254").Masters.Count, "254 fit"); continue; }
            var plan = t.Build();
            Assert.Contains("254", plan.Refusal ?? "", "255 are refused, with the limit");
            Assert.Equal(0, plan.Records.Count, "and nothing is shown as written");
        }
    }

    // ---------------------------------------------------------------- writing

    [Test]
    public static void Clash_fix_is_written_replaced_and_undone() => WrittenReplacedUndone(false);

    [Test]
    public static void Clash_fix_is_replaced_and_undone_with_the_backups_on_another_drive() => WrittenReplacedUndone(true);

    private static void WrittenReplacedUndone(bool otherDrive)
    {
        using var t = new Bench();
        if (otherDrive) t.Backups = SafeMoveTests.OtherRoot(t.Backups);
        var now = new DateTime(2026, 12, 22, 20, 0, 0);
        byte[][] Two(uint value, float weight) => [EspBuilder.Record("MISC", 0x801, Misc("Thing", value, weight)), EspBuilder.Record("MISC", 0x802, Misc("Thing", value, weight))];
        t.Save(Base, [], b => b.Top("MISC", Two(1, 1)));
        t.Save(Mine, [Base], b => b.Top("MISC", Two(50, 1)));
        t.Save(Later, [Base], b => b.Top("MISC", Two(1, 2)));
        var before = new[] { Base, Mine, Later }.ToDictionary(n => n, n => File.ReadAllBytes(Path.Combine(t.Dir, n)));
        var folder = Path.Combine(t.Mods, "Concord - Record Choices Patch");
        var plugin = Path.Combine(folder, "Concord - Record Choices Patch.esp");

        t.Choose(record: "000801:" + Base);
        var plan = t.Good("first");
        var p = t.Preview(plan, now);
        Assert.Contains("50", string.Join("\n", ClashPatch.Lines(p)), "the lines show the value");
        Assert.False(Directory.Exists(folder), "a preview writes nothing");
        Throws(() => t.Apply(plan, p, now, running: "ModOrganizer"), "ModOrganizer", "MO2 is open");
        var one = t.Apply(plan, p, now)!;
        Assert.True(one.Verified && plan.Bytes.SequenceEqual(File.ReadAllBytes(plugin)), "written as shown, and read back");

        // a second choice: the patch is made anew in the same folder
        t.Choose(record: "000802:" + Base);
        plan = t.Good("second");
        Throws(() => t.Apply(plan, p, now.AddMinutes(1)), "changed since the preview", "the old preview does not count");
        Assert.True(File.Exists(plugin), "and the patch in place stays");
        p = t.Preview(plan, now.AddMinutes(1));
        Assert.Equal(one.Id, p.Replaces, "takes the place of the first");
        Throws(() => t.Apply(plan, p, now.AddMinutes(1), _ => (false, ["bad"])), "bad", "a failed read-back");
        Assert.Equal(1, Records(File.ReadAllBytes(plugin)).Count, "brings the first patch back");
        p = t.Preview(plan, now.AddMinutes(2));
        var two = t.Apply(plan, p, now.AddMinutes(2))!;
        Assert.Equal(2, Records(File.ReadAllBytes(plugin)).Count, "two records now");
        Assert.Equal(1, Directory.GetDirectories(t.Mods).Length, "one mod folder");

        // undo of the second gives the first back, undo of the first leaves nothing
        XfixWriteSession Undo(string id, int minute) => XfixWrite.Undo(t.State, t.Backups, t.LedgerFile, id, new HashSet<string>(), "user", now.AddMinutes(minute));
        Undo(two.Id, 3);
        Assert.Equal(1, Records(File.ReadAllBytes(plugin)).Count, "the first patch is back");
        Undo(ClashPatch.InPlace(t.State)!.Id, 4);
        Assert.False(Directory.Exists(folder), "nothing is left in MO2's mods");
        foreach (var (name, bytes) in before) Assert.True(bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(t.Dir, name))), name + " is untouched");
        Assert.True(Ledger.Read(t.LedgerFile).Count >= 5, "every step is in the ledger");
    }

    [Test]
    public static void A_clash_patch_stopped_at_any_point_can_be_taken_back()
    {
        var now = new DateTime(2026, 12, 23, 9, 0, 0);
        using var t = new Bench();
        byte[][] Two(uint value, float weight) => [EspBuilder.Record("MISC", 0x801, Misc("Thing", value, weight)), EspBuilder.Record("MISC", 0x802, Misc("Thing", value, weight))];
        t.Save(Base, [], b => b.Top("MISC", Two(1, 1)));
        t.Save(Mine, [Base], b => b.Top("MISC", Two(50, 1)));
        t.Save(Later, [Base], b => b.Top("MISC", Two(1, 2)));
        XfixWriteSession Undo(string id) => XfixWrite.Undo(t.State, t.Backups, t.LedgerFile, id, new HashSet<string>(), "user", now.AddMinutes(9));
        List<XfixWriteSession> Half() => XfixWrite.Changes(t.State).Where(s => XfixWrite.HalfDone(s) != null).ToList();
        string[] Mods() => Directory.GetFiles(t.Mods, "*", SearchOption.AllDirectories);

        // the first patch, into an empty place
        t.Choose(record: "000801:" + Base);
        var plan = t.Good("first");
        var p = t.Preview(plan, now);
        XfixWriteSession? one = null;
        var stops = Stops.Each(t.Dir, () => one = t.Apply(plan, p, now), i =>
        {
            foreach (var s in XfixWrite.Changes(t.State).Where(s => XfixWrite.Undoable(s).Ok)) Undo(s.Id);
            Assert.Equal(0, Directory.GetDirectories(t.Mods).Length, $"first patch, stop {i}: nothing is left that undo does not know");
            Assert.Equal(0, Half().Count, $"first patch, stop {i}: and nothing is half done");
        });
        Assert.True(stops >= 3, $"{stops} stops");
        // stopped before the folder was there, then another patch of that name: the good one is not taken for a half one
        var tried = 0;
        Stops.Each(t.Dir, () => t.Apply(plan, p, now), i =>
        {
            if (Directory.GetDirectories(t.Mods).Length > 0) return;
            tried++;
            t.Choose(record: "000802:" + Base);
            var other = t.Good("other");
            var good = t.Apply(other, t.Preview(other, now.AddMinutes(1)), now.AddMinutes(1));
            Assert.Equal(0, Half().Count, $"made again after stop {i}: nothing is half done");
            Assert.Equal(good!.Id, XfixWrite.Changes(t.State).Single(s => XfixWrite.Undoable(s).Ok).Id, $"made again after stop {i}: only the good one can be undone");
        });
        Assert.True(tried > 0, "a stop before the folder was there");
        foreach (var s in XfixWrite.Changes(t.State).Where(s => XfixWrite.Undoable(s).Ok)) Undo(s.Id);

        // a second one in its place
        Stops.Each(t.Dir, () => { t.Apply(plan, p, now); }, _ => { });
        t.Choose(record: "000802:" + Base);
        plan = t.Good("second");
        p = t.Preview(plan, now.AddMinutes(1));
        var first = File.ReadAllBytes(Mods().Single());
        XfixWriteSession? two = null;
        stops = Stops.Each(t.Dir, () => two = t.Apply(plan, p, now.AddMinutes(1)), i =>
        {
            var there = Mods();
            var good = there.Length == 1 && (File.ReadAllBytes(there[0]).SequenceEqual(first) || File.ReadAllBytes(there[0]).SequenceEqual(plan.Bytes));
            Assert.True(good || Half().Count > 0, $"second patch, stop {i}: a patch that is not in its place is said");
            foreach (var s in XfixWrite.Changes(t.State).Where(s => s.Replaces != null && XfixWrite.Undoable(s).Ok)) Undo(s.Id);
            Assert.True(Mods() is [var f] && File.ReadAllBytes(f).SequenceEqual(first), $"second patch, stop {i}: undo brings the first one back");
            Assert.Equal(0, Half().Count, $"second patch, stop {i}: nothing is half done after it");
            Assert.True(ClashPatch.InPlace(t.State) is { Replaces: null }, $"second patch, stop {i}: and it can be undone too");
        });
        Assert.True(stops >= 8, $"{stops} stops");

        // the undo of that one, stopped
        Stops.Each(t.Dir, () => Undo(ClashPatch.InPlace(t.State)!.Id), i =>
        {
            foreach (var s in XfixWrite.Changes(t.State).Where(s => XfixWrite.Undoable(s).Ok)) Undo(s.Id);
            Assert.True(Mods().Length == 0 && Half().Count == 0, $"undo, stop {i}: it goes on where it was stopped");
        });
    }

    [Test]
    public static void Clash_fix_takes_the_patch_out_with_the_last_answer_and_leaves_changed_files_alone()
    {
        using var t = new Bench();
        var now = new DateTime(2026, 12, 22, 20, 0, 0);
        t.Three("MISC", Misc("Thing", 1), Misc("Thing", 50), Misc("Thing", 1, 2));
        t.Choose();
        var plan = t.Good("first");
        t.Apply(plan, t.Preview(plan, now), now);
        t.Decisions.Items.Clear();
        plan = t.Build();
        var p = t.Preview(plan, now.AddMinutes(1));
        Assert.True(p.Remove && p.Patch.Refusal == null, "only taken out");
        Assert.Null(t.Apply(plan, p, now.AddMinutes(1)), "nothing written");
        Assert.Equal(0, Directory.GetDirectories(t.Mods).Length, "the folder is out of MO2's mods");
        Assert.Contains("not chosen anything", t.Preview(plan, now.AddMinutes(2)).Patch.Refusal ?? "", "and there is nothing more to do");

        t.Choose();
        plan = t.Good("again");
        var s = t.Apply(plan, t.Preview(plan, now.AddMinutes(3)), now.AddMinutes(3))!;
        File.AppendAllText(Path.Combine(s.ModDir, s.Plugin), "x");
        p = t.Preview(plan, now.AddMinutes(4));
        Assert.True(p.Replaces == null && p.Patch.ModName == "Concord - Record Choices Patch 2", "a patch changed by hand is kept: " + p.Patch.ModName);
        Assert.True(p.Patch.Notes.Any(n => n.Contains("Turn it off")), "with a word about it");
    }

    private static void Throws(Action act, string says, string what)
    {
        try { act(); }
        catch (InvalidOperationException e)
        {
            Assert.Contains(says, e.Message, what);
            return;
        }
        throw new Exception("not refused: " + what);
    }

    // ---------------------------------------------------------------- the command

    [Test]
    public static void Clash_fix_command_previews_writes_and_takes_back()
    {
        using var box = new Sandbox();
        var mod = Path.Combine(box.Root, "mods", "Config Mod");
        void Save(string name, string folder, string[] masters, params byte[][] records)
        {
            var b = new EspBuilder();
            foreach (var m in masters) b.Master(m);
            b.Top("MISC", records).Save(Path.Combine(box.Root, "mods", folder), name);
        }
        byte[][] Two(uint value, float weight) => [EspBuilder.Record("MISC", 0x801, Misc("Thing", value, weight)), EspBuilder.Record("MISC", 0x802, Misc("Thing", value, weight))];
        Save(Base, "Dll Mod", [], Two(1, 1));
        Save(Mine, "Config Mod", [Base], Two(50, 1));
        Save(Later, "Dll Mod", [Base], Two(1, 2));
        box.Write("profiles/Test/plugins.txt", "*Base.esm\n*Mine.esp\n*Later.esp\n");
        box.Write("profiles/Test/loadorder.txt", "Base.esm\nMine.esp\nLater.esp\n");
        var ws = Workspace.Open(box.Ws);
        var profile = ws.OpenProfile(new Instance(box.Root));
        using (var index = ClashIndex.Open(ws, ClashIndex.ActivePlugins(profile, VirtualData.Build(profile, new RunLog { Quiet = true })), HashCache.Load(ws)))
        {
            var judged = new ClashRules(index, ModGroups.None).Judge("Config Mod", index.Chains.SharedBy(index.PluginsOf("Config Mod")));
            ClashReport.WriteRows(ws, ClashReport.Summarize(index, judged), judged.Rows);
        }
        (int Code, string Text) Run(params string[] args)
        {
            var (o, e) = (Console.Out, Console.Error);
            var w = new StringWriter();
            Console.SetOut(w);
            Console.SetError(w);
            try
            {
                var opts = new Dictionary<string, string>();
                for (var i = 0; i < args.Length; i++)
                    opts[args[i]] = args[i] is "mod" or "card" or "record" ? args[++i] : "true";
                return (Concord.Cli.Program.RunClashFix(ws, ["fix"], opts), w.ToString());
            }
            finally { Console.SetOut(o); Console.SetError(e); }
        }
        var plugin = Path.Combine(box.Root, "mods", "Concord - Record Choices Patch", "Concord - Record Choices Patch.esp");
        var keep = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            Assert.Equal(1, Run("mod", "Config Mod").Code, "a mod without a card or record");
            Assert.Equal(1, Run("mod", "Config Mod", "record", "000999:Base.esm").Code, "no such record");
            var (code, text) = Run("mod", "Config Mod", "record", "000801:Base.esm", "yes");
            Assert.True(code == 1 && text.Contains("no preview yet"), "a look comes first: " + text);
            (code, text) = Run("mod", "Config Mod", "record", "000801:Base.esm");
            Assert.True(code == 0 && text.Contains("nothing is written yet"), "preview: " + text);
            Assert.True(!File.Exists(plugin) && ClashDecisions.Load(ws).Items.Count == 0, "changes nothing, not even the answers");
            (code, text) = Run("mod", "Config Mod", "record", "000802:Base.esm", "yes");
            Assert.True(code == 1 && text.Contains("changed since the preview"), "another record than shown: " + text);
            Run("mod", "Config Mod", "record", "000801:Base.esm");
            Concord.Cli.Program.RunningNow = () => new HashSet<string> { "ModOrganizer" };
            Assert.Equal(1, Run("mod", "Config Mod", "record", "000801:Base.esm", "yes").Code, "MO2 is open");
            Concord.Cli.Program.RunningNow = () => [];
            (code, text) = Run("mod", "Config Mod", "record", "000801:Base.esm", "yes");
            Assert.True(code == 0 && File.Exists(plugin), "written: " + text);
            var kept = ClashDecisions.Load(ws).Items.Single();
            Assert.Equal("Config Mod|000801:Base.esm|Later.esp mine", $"{kept.Id} {kept.Value}", "the answer is kept");
            Assert.Equal("record-conflict", DecisionLists.Collect(ws, null).Items.Single(i => i.Kind == "record-conflict").Kind, "and is in the list of decisions");

            var card = kept.Card;
            Run("mod", "Config Mod", "card", card);
            (code, text) = Run("mod", "Config Mod", "card", card, "yes");
            Assert.True(code == 0 && ClashDecisions.Load(ws).Items.Count == 2 && Records(File.ReadAllBytes(plugin)).Count == 2, "the whole card: " + text);
            Run("mod", "Config Mod", "record", "000801:Base.esm", "drop");
            (code, text) = Run("mod", "Config Mod", "record", "000801:Base.esm", "drop", "yes");
            Assert.True(code == 0 && Records(File.ReadAllBytes(plugin)).Single(r => r.Signature == "MISC").FormId == 0x802, "one taken back: " + text);
            Run("mod", "Config Mod", "card", card, "drop");
            (code, text) = Run("mod", "Config Mod", "card", card, "drop", "yes", "json");
            Assert.True(code == 0 && !File.Exists(plugin) && ClashDecisions.Load(ws).Items.Count == 0, "the last one takes the patch out: " + text);
            Assert.Equal(1, Run("mod", "Config Mod", "card", card, "drop").Code, "nothing to take back");
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }
}
