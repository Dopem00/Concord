using System.Text.Json.Nodes;
using Concord.Core.Clash;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Vfs;
using Concord.Core.Verify;
using Concord.Core.Work;
using Concord.Core.Xfix;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>"Put lost land back": which ground is lost, who has to choose, which edges meet, and the patch. Small plugins built
/// byte by byte: a game with three cells in a row (0, 0 to 2, 0), and mods that change their ground.</summary>
public static class LandBackTests
{
    private const uint Tamriel = 0x3C, Grass = 0x3000, Snow = 0x3001, Rock = 0x2000;
    private const string Game = "Skyrim.esm", A = "Alpha.esp", B = "Bravo.esp", Old = "Old Copy.esp";
    private static readonly DateTime Now = new(2026, 12, 25, 12, 0, 0);

    private static uint CellId(int x) => 0x1000 + (uint)x;
    private static uint LandId(int x) => 0x4000 + (uint)x;
    private static string Id(int x) => $"{CellId(x):X6}:{Game}";

    private sealed class Bench : IDisposable
    {
        public readonly string Dir = Directory.CreateTempSubdirectory("concord-landback-").FullName;
        public string Mods => Path.Combine(Dir, "mods");
        public string State => Path.Combine(Dir, "state");
        public string LedgerFile => Path.Combine(Dir, "ledger", "changes.jsonl");
        public string Backups => Path.Combine(Dir, "backups");
        public readonly LandBackChoices Choices = new();
        /// <summary>Plugins that are in the mod of another one.</summary>
        public readonly Dictionary<string, string> In = [];
        private readonly List<string> _names = [];
        private PlaceIndex? _open;

        public Bench()
        {
            Directory.CreateDirectory(Mods);
            Add(Game, [], Cells(Plain, Plain, Plain), e => e.Top("LTEX", Record("LTEX", Grass, Sub("EDID", Z("Grass"))), Record("LTEX", Snow, Sub("EDID", Z("Snow"))))
                .Top("STAT", Record("STAT", Rock, Sub("EDID", Z("Rock")))));
        }

        /// <summary>A plugin at the end of the list, or a new version of one that is there.</summary>
        public Bench Add(string name, string[] masters, Action<EspBuilder> cells, Action<EspBuilder>? more = null)
        {
            _open?.Dispose();
            _open = null;
            var b = new EspBuilder();
            foreach (var m in masters) b.Master(m);
            more?.Invoke(b);
            cells(b);
            b.Save(Dir, name);
            if (!_names.Contains(name)) _names.Add(name);
            return this;
        }

        /// <summary>A mod that needs only the game.</summary>
        public Bench Mod(string name, params byte[]?[] lands) => Add(name, [Game], Cells(lands));

        public PlaceIndex Index => _open ??= new PlaceIndex([.. _names.Select(n =>
            new ClashIndex.Active(n, n == Game ? VirtualData.GameLayer : Path.GetFileNameWithoutExtension(In.GetValueOrDefault(n, n)), Path.Combine(Dir, n)))], null);

        public LandBackPlan Plan() => LandBack.Build(Index, Choices);

        /// <summary>The patch, which must be writable and pass the read-back from a file.</summary>
        public LandBackPlan Good(string what)
        {
            var plan = Plan();
            Assert.Null(plan.Refusal, what + " " + string.Join(" ", plan.Cells.Select(c => $"{c.X}:{c.State} {c.Why}")) + string.Join(" ", plan.Patch.Skipped.Select(s => s.Why)));
            var file = Path.Combine(Dir, "check.esp");
            File.WriteAllBytes(file, plan.Patch.Bytes);
            var (ok, lines) = LandBack.Verify(file, Index, plan);
            Assert.True(ok, what + ": " + string.Join(" | ", lines));
            return plan;
        }

        public LandBackPreview Preview(LandBackPlan plan) => LandBack.Preview(plan, Mods, State, _ => false, [], false, Now);

        public int Pick(string? mod, int? cell, string? use) =>
            LandBack.Pick(Preview(Plan()), Choices, mod, cell is { } x ? [Id(x)] : [], use, Now).Count;

        public XfixWriteSession? Apply(LandBackPlan plan, LandBackPreview seen, int minute = 0, Func<string, (bool, List<string>)>? verify = null, string running = "") =>
            LandBack.Apply(Preview(plan), seen, plan.Patch.Bytes, Mods, State, LedgerFile, Backups, running == "" ? new HashSet<string>() : new HashSet<string> { running },
                verify ?? (p => LandBack.Verify(p, Index, plan)), "user", Now.AddMinutes(minute));

        public void Undo(string id, int minute) => XfixWrite.Undo(State, Backups, LedgerFile, id, new HashSet<string>(), "user", Now.AddMinutes(minute));

        public void Dispose()
        {
            _open?.Dispose();
            Directory.Delete(Dir, true);
        }
    }

    // ------------------------------------------------------------ records

    private static float Flat(int row, int col) => 800;
    /// <summary>A hill in the middle; the edges stay.</summary>
    private static float Hill(int row, int col) => row is > 8 and < 24 && col is > 8 and < 24 ? 880 : 800;
    private static float Pit(int row, int col) => row is > 8 and < 24 && col is > 8 and < 24 ? 720 : 800;
    /// <summary>The whole cell, edges too.</summary>
    private static float High(int row, int col) => 1000;

    private static byte[] Plain(uint id) => Ground(id, Flat);
    private static byte[] Plain(int x) => Plain(LandId(x));

    private static byte[] Ground(uint id, Func<int, int, float> height, byte colour = 0, uint texture = 0, byte light = 0)
    {
        var d = new byte[4 + 33 * 33 + 3];
        BitConverter.GetBytes(height(0, 0) / 8f).CopyTo(d, 0);
        for (var r = 0; r < 33; r++)
            for (var c = 0; c < 33; c++)
                d[4 + r * 33 + c] = r == 0 && c == 0 ? (byte)0 : (byte)(sbyte)((height(r, c) - (c > 0 ? height(r, c - 1) : height(r - 1, 0))) / 8);
        var layer = texture == 0 ? [] : Cat(Sub("BTXT", Cat(U32(texture), [0, 0, 0xFF, 0xFF])), Sub("ATXT", Cat(U32(texture), [1, 0, 0, 0])),
            Sub("VTXT", Cat([5, 0, 0, 0], F32(0.5f))));
        return Record("LAND", id, Cat(Sub("DATA", U32(colour != 0 ? 3u : 1u)), Sub("VNML", [.. Enumerable.Repeat(light, 33 * 33 * 3)]), Sub("VHGT", d),
            colour != 0 ? Sub("VCLR", [.. Enumerable.Repeat(colour, 33 * 33 * 3)]) : [], layer));
    }

    private static byte[] Hills(int x) => Ground(LandId(x), Hill, light: 7);

    private static byte[] Cell(uint id, int x) => Record("CELL", id, Cat(Sub("DATA", [2, 0]), Sub("XCLC", [.. U32((uint)x, 0), 0, 0, 0, 0])));

    private static Action<EspBuilder> Cells(params Func<int, byte[]>[] lands) => Cells([.. lands.Select((l, x) => (byte[]?)l(x))]);
    /// <summary>The ground of the cells from 0, 0 on; null: the plugin does not have that cell.</summary>
    private static Action<EspBuilder> Cells(params byte[]?[] lands) => World([.. lands.Select((l, x) => (l, x)).Where(c => c.l != null).Select(c => (Cell(CellId(c.x), c.x), new[] { c.l! }))]);

    private static Action<EspBuilder> World(params (byte[] Cell, byte[][] Kids)[] cells) => b =>
        b.Top("WRLD", Record("WRLD", Tamriel, Cat(Sub("EDID", Z("Tamriel")), Sub("FULL", Z("Skyrim")))), Group(Tamriel, 1, Group(0, 4, Group(0, 5,
            [.. cells.SelectMany(c => new[] { c.Cell, Group(BitConverter.ToUInt32(c.Cell, 12), 6, Group(BitConverter.ToUInt32(c.Cell, 12), 9, c.Kids)) })]))));

    private static List<EspRecord> Written(LandBackPlan plan)
    {
        var l = new List<EspRecord>();
        Assert.True(EspRecords.Walk(plan.Patch.Bytes, null, l.Add), "a whole plugin");
        return [.. l.Where(r => r.Signature == "LAND")];
    }

    private static float Middle(EspRecord r) => PlaceLand.Heights(r.Sub(EspRecords.Sig("VHGT"))!.Value.Span)![16 * 33 + 16];
    private static string States(LandBackPlan p) => string.Join(' ', p.Cells.OrderBy(c => c.X).Select(c => $"{c.X}:{c.State}"));

    private static void Throws(Action act, string says, string what)
    {
        try { act(); }
        catch (InvalidOperationException e) { Assert.Contains(says, e.Message, what); return; }
        throw new AssertException(what + ": nothing was thrown");
    }

    // ------------------------------------------------------------ what is lost

    [Test]
    public static void Land_an_old_copy_hides_comes_back()
    {
        using var t = new Bench();
        t.Mod(A, Hills(0)).Mod(Old, Plain(0), Plain(1));
        var plan = t.Good("old copy");
        var c = plan.Cells.Single();
        Assert.Equal($"{Id(0)} back Skyrim 0,0", $"{c.Id} {c.State} {c.World} {c.X},{c.Y}", "the cell");
        Assert.Equal("ground shape: Alpha lost to Old Copy, on purpose False, now the game",
            string.Join(";", c.Parts.Select(p => $"{p.Part}: {string.Join(",", p.Lost)} lost to {p.TakenBy}, on purpose {p.OnPurpose}, now {p.Now}")), "the part");
        Assert.Contains("(225 of 1,089 points, up to 1.1 m)", c.Parts[0].Say, "how much");
        Assert.Contains("the shape of Alpha", c.Say, "what comes back");
        var r = Written(plan).Single();
        Assert.Equal(880f, Middle(r), "Alpha's hill");
        Assert.Equal(7, (int)r.Sub(EspRecords.Sig("VNML"))!.Value.Span[0], "with its light");
        Assert.Equal(Game, string.Join(',', plan.Patch.Masters), "it needs only the game");
    }

    [Test]
    public static void Land_nothing_is_lost_when_the_last_mod_wins_or_nobody_changed_it()
    {
        using var t = new Bench();
        t.Mod(Old, Plain(0)).Mod(A, Hills(0));
        var plan = t.Plan();
        Assert.Equal(0, plan.Cells.Count, "Alpha is last");
        Assert.Equal("no land is lost", plan.Refusal, "and there is nothing to write");
        Assert.Contains("No mod's ground is lost in the 3 cells", t.Preview(plan).Say, "says so");
    }

    /// <summary>The later mod was made on the earlier one and put the old ground back: that is its own change, not an old copy.</summary>
    [Test]
    public static void Land_of_a_mod_the_later_one_needs_is_not_lost()
    {
        using var t = new Bench();
        t.Mod(A, Hills(0)).Add(B, [Game, A], Cells(Plain));
        var plan = t.Plan();
        Assert.Equal("0 1", $"{plan.Cells.Count} {plan.BuiltOn}", "nothing lost, counted as built on");
        // a third plugin with that mod's ground says the same
        t.Mod(Old, Plain(0));
        Assert.Equal(0, t.Plan().Cells.Count, "Bravo wanted the plain ground");
    }

    /// <summary>The real list, cell -35, 0: a patch repeats the ground of the big mod it needs, and another patch, made on that
    /// big mod, changed it further and wins. Nothing is lost, and the newer ground must not go back to the older one.</summary>
    [Test]
    public static void Land_a_patch_only_repeats_is_not_put_over_the_newer_one()
    {
        const string onA = "Alpha Bridge.esp", repeats = "Alpha Grass.esp", last = "Alpha Bridge Grass.esp";
        foreach (var together in new[] { true, false })
        {
            using var b = new Bench().Mod(A, Ground(LandId(0), Hill)).Add(onA, [Game, A], Cells(Ground(LandId(0), Pit)))
                .Add(B, [Game], Cells(Plain)).Add(repeats, [Game, A, B], Cells(Ground(LandId(0), Hill))).Add(last, [Game, A, onA], Cells(Ground(LandId(0), Pit)));
            if (together) b.In[onA] = b.In[repeats] = b.In[last] = "Alpha Patches.esp";
            Assert.Equal(0, b.Plan().Cells.Count, together ? "three patches in one mod" : "three mods");
        }
    }

    /// <summary>Two plugins of one mod that do not need each other have different ground: the player is asked.</summary>
    [Test]
    public static void Land_of_two_plugins_in_one_mod_is_asked()
    {
        const string two = "Alpha 2.esp", last = "Alpha 1 Patch.esp";
        using var b = new Bench().Mod(A, Ground(LandId(0), Hill)).Mod(two, Ground(LandId(0), Pit)).Add(last, [Game, A], Cells(Ground(LandId(0), Hill)));
        b.In[two] = A;
        Assert.Equal(LandBackCell.Ask, b.Plan().Cells.Single().State, "not put back unasked");
    }

    /// <summary>Both hidden by an old copy, and they have to be told apart: by the plugin, for the mod's name is the same.</summary>
    [Test]
    public static void Land_of_two_plugins_in_one_mod_is_chosen_by_the_plugin()
    {
        const string two = "Alpha 2.esp";
        using var t = new Bench().Mod(A, Hills(0)).Mod(two, Ground(LandId(0), Pit)).Mod(Old, Plain(0));
        t.In[two] = A;
        var c = t.Plan().Cells.Single();
        Assert.Equal("ask Alpha 2.esp,Alpha.esp,keep", $"{c.State} {string.Join(',', c.Options.Select(o => o.Id).Order())}", "both, asked");
        Assert.Contains("the shape of Alpha (Alpha 2.esp)", c.Options.Single(o => o.Id == two).Say, "told apart");
        Throws(() => t.Pick("Alpha", null, LandBack.Use), "more than one ground", "the mod's name does not say which");
        Assert.Equal(1, t.Pick(two, null, LandBack.Use), "the plugin does");
        Assert.Equal(720f, Middle(Written(t.Good("the second")).Single()), "its pit");
        Assert.Equal(1, t.Pick("Alpha", null, null), "taking back needs no plugin");
        // one of them is used now
        t.Mod(Old, null, Ground(LandId(1), Flat));
        Throws(() => t.Pick("Alpha", null, LandBack.Use), "more than one ground", "used now and lost at once");
        // another place where the name is enough is still answered
        t.Mod(A, Hills(0), Hills(1)).Mod(B, null, Ground(LandId(1), Pit));
        var unclear = new List<LandBackCell>();
        Assert.Equal("1", string.Join(',', LandBack.Pick(t.Preview(t.Plan()), t.Choices, "Alpha", [], LandBack.Use, Now, unclear).Select(x => x.X)), "answered");
        Assert.Equal("0", string.Join(',', unclear.Select(x => x.X)), "named as open");
    }

    /// <summary>Bravo needs a plugin of Alpha that has no ground here, and that one needs Alpha's main file.</summary>
    [Test]
    public static void Land_of_a_mod_needed_over_a_step_is_not_lost()
    {
        const string two = "Alpha 2.esp";
        using var t = new Bench().Mod(A, Hills(0)).Add(two, [Game, A], Cells(null, Plain(1))).Add(B, [Game, two], Cells(Plain));
        var plan = t.Plan();
        Assert.Equal("0 1", $"{plan.Cells.Count} {plan.BuiltOn}", "Bravo knew Alpha's ground");
    }

    /// <summary>A copy of a copy, each rounded a little: every step is too small to be seen, so nobody changed it.</summary>
    [Test]
    public static void Land_rounded_twice_is_no_change()
    {
        using var t = new Bench().Mod(A, Ground(LandId(0), Flat, 254)).Add("Alpha Patch.esp", [Game, A], Cells(Ground(LandId(0), Flat, 252))).Mod(Old, Plain(0));
        Assert.Equal(0, t.Plan().Cells.Count, "no lost colours");
        t.Add("Alpha Patch.esp", [Game, A], Cells(Ground(LandId(0), Flat, 250)));
        Assert.Equal(1, t.Plan().Cells.Count, "a step that can be seen is a change");
    }

    /// <summary>Bravo needs Alpha, a plugin made on Bravo has the game's ground, and the last one has Alpha's ground: the game's
    /// ground is not put over a mod's work without a question.</summary>
    [Test]
    public static void Land_of_the_game_over_a_mod_is_asked()
    {
        using var t = new Bench().Mod(A, Hills(0)).Add(B, [Game, A], Cells(null, Plain(1))).Add("Charlie.esp", [Game, B], Cells(Plain)).Add("Delta.esp", [Game, A], Cells(Hills));
        var c = t.Plan().Cells.Single();
        Assert.Equal("ask", c.State, "asked");
        Assert.Contains("Charlie has the shape of the game here", c.Why ?? "", "says why");
        Assert.Equal("Charlie.esp,keep", string.Join(',', c.Options.Select(o => o.Id).Order()), "and the player can choose");
        // another mod's colour is lost there too: to take it does not flatten the hill
        t.Mod("Echo.esp", Ground(LandId(0), Flat, 90)).Add("Last.esp", [Game, A], Cells(Hills));
        c = t.Plan().Cells.Single();
        Assert.Equal("ask Charlie.esp,Echo.esp,keep", $"{c.State} {string.Join(',', c.Options.Select(o => o.Id).Order())}", "one more to choose from");
        t.Pick("Echo", null, LandBack.Use);
        Assert.Equal(880f, Middle(Written(t.Good("the colour")).Single()), "the hill stays");
        t.Pick("Charlie", null, LandBack.Use);
        Assert.Equal(800f, Middle(Written(t.Good("the game's shape")).Single()), "flat only when the player takes Charlie's");
        // the colour is fought over: the same
        t.Pick("Charlie", null, null);
        t.Mod("Foxtrot.esp", Ground(LandId(0), Flat, 160)).Add("Very Last.esp", [Game, A], Cells(Hills));
        t.Pick("Foxtrot", null, LandBack.Use);
        Assert.Equal(880f, Middle(Written(t.Good("the other colour")).Single()), "the hill stays here too");
    }

    /// <summary>A mod with a colour of its own on ground in doubt: the colour alone, or both.</summary>
    [Test]
    public static void Land_in_doubt_is_a_choice_of_its_own()
    {
        using var t = new Bench().Mod(A, Hills(0)).Add("Charlie.esp", [Game, A], Cells(Ground(LandId(0), Flat, 90))).Add("Delta.esp", [Game, A], Cells(Hills));
        var c = t.Plan().Cells.Single();
        Assert.Equal("ask Charlie.esp|Charlie.esp (shape and colour)|keep", $"{c.State} {string.Join('|', c.Options.Select(o => o.Id))}", "two choices");
        Assert.Contains("the shape of Alpha", c.Options[^1].Say, "what stays is named");
        Throws(() => t.Pick("Charlie", null, LandBack.Use), "Charlie.esp (shape and colour)", "the mod's name is no answer");
        t.Pick("Charlie.esp", null, LandBack.Use);
        Assert.Equal(880f, Middle(Written(t.Good("the colour alone")).Single()), "the hill stays");
        t.Pick("Charlie.esp (shape and colour)", null, LandBack.Use);
        Assert.Equal(800f, Middle(Written(t.Good("both")).Single()), "and it goes when the player says so");
        // the answer is taken back: the reason is there again
        var p = t.Preview(t.Plan());
        LandBack.Pick(p, t.Choices, null, [Id(0)], null, Now);
        Assert.Contains("Charlie has the shape of the game here", p.Cells.Single().Why ?? "", "why it is asked");
    }

    /// <summary>The mod whose ground is used now is not named for what another one lost.</summary>
    [Test]
    public static void Land_of_another_mod_is_not_offered_under_the_name_of_the_one_used_now()
    {
        using var t = new Bench().Mod(A, Hills(0)).Add("Charlie.esp", [Game, A], Cells(Plain)).Mod("Echo.esp", Ground(LandId(0), Flat, 90))
            .Add("Golf.esp", [Game, A], Cells(Ground(LandId(0), Hill, texture: Snow, light: 7)));
        var c = t.Plan().Cells.Single();
        Assert.Equal("Charlie.esp,Echo.esp,keep", string.Join(',', c.Options.Select(o => o.Id).Order()), "no choice of Golf");
        Assert.Contains("What stays: ", c.Options.Single(o => o.Id == "Echo.esp").Say, "its ground stays");
        Assert.Equal(0, t.Pick("Golf", null, LandBack.Use), "nothing of Golf's is asked about");
        // now the colour is fought over: Golf's stays, and what nobody fights over comes back with it
        t.Mod("Echo.esp", Ground(LandId(0), Flat, 90, Snow)).Add("Golf.esp", [Game, A], Cells(Ground(LandId(0), Hill, 160, light: 7)));
        Assert.Contains("Use the textures of Echo. What stays: the shape of Alpha and the colour of Golf", t.Plan().Cells.Single().Options.Single(o => o.Id == "Golf.esp").Say, "said in the choice");
    }

    /// <summary>The same with the older ground of a mod that the one used now was built on.</summary>
    [Test]
    public static void Land_of_an_older_mod_over_the_newer_is_asked()
    {
        using var t = new Bench().Mod(A, Ground(LandId(0), Pit)).Add(B, [Game, A], Cells(Hills)).Add("Charlie.esp", [Game, A, B], Cells(Ground(LandId(0), Pit)))
            .Add("Delta.esp", [Game, A, B], Cells(Hills));
        var c = t.Plan().Cells.SingleOrDefault();
        Assert.Equal("ask", c?.State, "asked");
        Assert.Contains("Charlie has the shape of Alpha here, and the ground used now has the shape of Bravo", c!.Why ?? "", "says why");
        t.In[B] = A;
        t.Add("Delta.esp", [Game, A, B], Cells(Hills));
        Assert.Contains("the shape of Alpha (Alpha.esp) here, and the ground used now has the shape of Alpha (Bravo.esp)", t.Plan().Cells.Single().Why ?? "", "two plugins of one mod");
        // the first with the hill knew nothing of the pit, the second did
        using var two = new Bench().Mod("Delta.esp", Ground(LandId(0), Pit)).Mod(A, Hills(0)).Add(B, [Game, "Delta.esp"], Cells(Hills))
            .Add("Charlie.esp", [Game, "Delta.esp", A, B], Cells(Ground(LandId(0), Pit))).Add("Last.esp", [Game, B], Cells(Hills));
        Assert.Equal("ask", two.Plan().Cells.Single().State, "one of two is enough");
    }

    [Test]
    public static void Land_of_the_games_own_update_comes_back()
    {
        using var t = new Bench();
        t.Mod("Update.esm", Hills(0)).Mod(Old, Plain(0));
        var c = t.Good("update").Cells.Single();
        Assert.Equal("back the game", $"{c.State} {string.Join(',', c.Parts[0].Lost)}", "the game's own ground");
    }

    // ------------------------------------------------------------ the player chooses

    [Test]
    public static void Land_two_mods_changed_on_purpose_is_asked()
    {
        using var t = new Bench();
        t.Mod(A, Hills(0)).Mod(B, Ground(LandId(0), Pit));
        var plan = t.Plan();
        var c = plan.Cells.Single();
        Assert.Equal("ask Alpha.esp,keep", $"{c.State} {string.Join(',', c.Options.Select(o => o.Id))}", "both are shown");
        Assert.Contains("Alpha", c.Options[0].Say, "one");
        Assert.Contains("the shape of Bravo", c.Options[1].Say, "and the other");
        Assert.Contains("Alpha and Bravo each changed the shape here on purpose", c.Why ?? "", "why");
        Assert.Contains("before you choose", plan.Refusal ?? "", "nothing is written unasked");

        Assert.Equal(1, t.Pick("Alpha", null, LandBack.Use), "by the mod's name");
        Assert.Equal(880f, Middle(Written(t.Good("Alpha chosen")).Single()), "Alpha's hill");
        Assert.Equal(1, t.Pick("Bravo", null, LandBack.Use), "the one in the game now");
        plan = t.Plan();
        Assert.Equal("kept keep", $"{plan.Cells.Single().State} {plan.Cells.Single().Pick}", "stays");
        Assert.Equal("you chose to keep all land as it is now", plan.Refusal, "nothing to write");
        Assert.Equal(1, t.Pick(null, 0, null), "taken back");
        Assert.Equal("0:ask", States(t.Plan()), "asked again");
        Assert.Equal(0, t.Pick("Nobody", null, LandBack.Use), "a mod that is not there");
    }

    [Test]
    public static void Land_an_answer_counts_only_for_the_ground_it_was_given_for()
    {
        using var t = new Bench();
        t.Mod(A, Hills(0)).Mod(B, Ground(LandId(0), Pit));
        t.Pick("Alpha", null, LandBack.Use);
        t.Mod(Old, Plain(0));
        var c = t.Plan().Cells.Single();
        Assert.Equal("ask True", $"{c.State} {c.Changed}", "another ground is used now");
        Assert.Contains("changed since you chose", c.Why ?? "", "said so");
        Assert.Equal("Alpha.esp,Bravo.esp,keep", string.Join(',', c.Options.Select(o => o.Id).Order()), "both mods' grounds are lost now");
        t.Pick("Bravo", null, LandBack.Use);
        Assert.Equal(720f, Middle(Written(t.Good("Bravo")).Single()), "Bravo's pit");
        t.Mod(B, Ground(LandId(0), (r, c) => Pit(r, c) == 720 ? 640 : 800));
        Assert.Equal("ask", t.Plan().Cells.Single().State, "Bravo got a new version");
    }

    [Test]
    public static void Land_an_answer_is_asked_again_when_other_things_stand_there()
    {
        using var t = new Bench();
        byte[] Rocks(uint id, float x) => Record("REFR", id, Cat(Sub("NAME", U32(Rock)), Sub("DATA", F32(x, 2048, 800, 0, 0, 0))));
        t.Mod(A, Hills(0)).Mod(B, Ground(LandId(0), Pit)).Add(Old, [Game], World((Cell(CellId(0), 0), [Rocks(0x01000900, 2048)])));
        t.Pick("Alpha", null, LandBack.Use);
        Assert.Equal("0:back", States(t.Good("with one rock")), "chosen with a rock on it");
        t.Add(Old, [Game], World((Cell(CellId(0), 0), [Rocks(0x01000900, 2048), Rocks(0x01000901, 2100)])));
        var c = t.Plan().Cells.Single();
        Assert.Equal("ask True", $"{c.State} {c.Changed}", "one more");
    }

    [Test]
    public static void Land_a_cell_number_in_two_worlds_is_not_guessed()
    {
        using var t = new Bench();
        t.Mod(A, Hills(0)).Mod(B, Ground(LandId(0), Pit));
        var p = t.Preview(t.Plan());
        p.Cells.Add(new LandBackCell { Id = "000900:Other.esm", World = "Otherland", Options = p.Cells[0].Options, State = LandBackCell.Ask });
        Throws(() => LandBack.Pick(p, t.Choices, null, ["0,0"], LandBackChoices.Keep, Now), "more than one world", "which one");
        Assert.Equal(1, LandBack.Pick(p, t.Choices, null, [Id(0)], LandBackChoices.Keep, Now).Count, "by its ID");
    }

    /// <summary>Only the colours come back: the rest is the ground used now to the last byte, its light too.</summary>
    [Test]
    public static void Land_what_stays_is_taken_from_the_ground_used_now()
    {
        using var t = new Bench();
        t.Mod(A, Ground(LandId(0), Flat, colour: 90, light: 5)).Mod(Old, Ground(LandId(0), Flat, light: 3));
        var r = Written(t.Good("colours")).Single();
        Assert.Equal("90 3", $"{r.Sub(EspRecords.Sig("VCLR"))!.Value.Span[0]} {r.Sub(EspRecords.Sig("VNML"))!.Value.Span[0]}", "Alpha's colours, the light of now");
    }

    /// <summary>One mod changed the shape, the other the colours: putting both in one record is a guess, so it asks.</summary>
    [Test]
    public static void Land_different_parts_of_two_mods_go_together_when_the_player_says_so()
    {
        using var t = new Bench();
        t.Mod(A, Hills(0)).Mod(B, Ground(LandId(0), Flat, colour: 90, light: 3)).Mod(Old, Plain(0));
        var c = t.Plan().Cells.Single();
        Assert.Equal("ask 2 parts", $"{c.State} {c.Parts.Count} parts", "asks");
        t.Mod(B, Ground(LandId(0), Pit)).Mod(Old, Ground(LandId(0), Flat, colour: 90));
        Assert.True(t.Plan().Cells.Single().Options.Any(o => o.Say == "Use the shape of Alpha. What stays: the colour of Old Copy."), "an option says what stays: " + string.Join(" ", t.Plan().Cells.Single().Options.Select(o => o.Say)));
        t.Mod(B, Ground(LandId(0), Flat, colour: 90, light: 3)).Mod(Old, Plain(0));
        t.Pick(null, 0, LandBackChoices.Keep);
        Assert.Equal("0:kept", States(t.Plan()), "keep");
        t.Pick("Alpha", 0, LandBack.Use);
        var r = Written(t.Good("both")).Single();
        Assert.Equal("880 7 90 3", $"{Middle(r)} {r.Sub(EspRecords.Sig("VNML"))!.Value.Span[0]} {r.Sub(EspRecords.Sig("VCLR"))!.Value.Span[0]} {r.Sub(EspRecords.Sig("DATA"))!.Value.Span[0]}",
            "Alpha's hill with its light, Bravo's colours, and the record says it has both");
    }

    /// <summary>Bravo was made on Alpha's ground and added its own colours: its whole record is what comes back.</summary>
    [Test]
    public static void Land_of_two_mods_that_know_each_other_comes_back_unasked()
    {
        using var t = new Bench();
        t.Mod(A, Hills(0)).Add(B, [Game, A], Cells(Ground(LandId(0), Hill, colour: 90, light: 9))).Mod(Old, Plain(0));
        var plan = t.Good("both");
        Assert.Equal("0:back", States(plan), "no question");
        var r = Written(plan).Single();
        Assert.Equal("880 9 90", $"{Middle(r)} {r.Sub(EspRecords.Sig("VNML"))!.Value.Span[0]} {r.Sub(EspRecords.Sig("VCLR"))!.Value.Span[0]}", "Bravo's record");
    }

    [Test]
    public static void Land_with_things_of_another_mod_on_it_is_asked()
    {
        using var t = new Bench();
        byte[] Thing(float x) => Record("REFR", 0x01000900, Cat(Sub("NAME", U32(Rock)), Sub("DATA", F32(x, 2048, 800, 0, 0, 0))));
        foreach (var (x, state) in new[] { (2048f, "ask"), (100f, "back") })
        {
            t.Mod(A, Hills(0)).Add(Old, [Game], World((Cell(CellId(0), 0), [Plain(0), Thing(x)])));
            Assert.Equal("0:" + state, States(t.Plan()), $"a rock at {x}");
        }
        t.Add(Old, [Game], World((Cell(CellId(0), 0), [Plain(0), Thing(2048)])));
        Assert.Contains("1 thing that Old Copy placed", t.Plan().Cells.Single().Why ?? "", "says whose");
    }

    /// <summary>Alpha moved the game's rock away and made a hill there; the later mod holds the rock at the game's place.</summary>
    [Test]
    public static void Land_under_a_thing_put_back_to_the_games_place_is_asked()
    {
        using var t = new Bench();
        Action<EspBuilder> With(byte[] land, uint id, float x, uint flags = 0) => World((Cell(CellId(0), 0), [land, Record("REFR", id, Cat(Sub("NAME", U32(Rock)), Sub("DATA", F32(x, 2048, 800, 0, 0, 0))), flags)]));
        t.Add(Game, [], With(Plain(0), 0x5000, 2048), e => e.Top("STAT", Record("STAT", Rock, Sub("EDID", Z("Rock")))));
        t.Mod(A, Hills(0)).Add(Old, [Game], With(Plain(0), 0x5000, 2048));
        Assert.Equal("0:back", States(t.Plan()), "Alpha knew the rock and left it there");
        foreach (var (what, flags, x) in new[] { ("moved", 0u, 100f), ("switched off", 0x800u, 2048f), ("deleted", 0x20u, 2048f) })
        {
            t.Add(A, [Game], With(Hills(0), 0x5000, x, flags)).Add(Old, [Game], With(Plain(0), 0x5000, 2048));
            var c = t.Plan().Cells.Single();
            Assert.Equal("ask", c.State, what + " by Alpha, put back by the later mod");
            Assert.Contains("1 thing that Old Copy placed", c.Why ?? "", "says whose");
        }
        t.Mod(Old, Plain(0));
        Assert.Equal("0:back", States(t.Plan()), "nobody put it back");

        // Alpha carried the rock into the next cell
        var rock = Record("REFR", 0x5000, Cat(Sub("NAME", U32(Rock)), Sub("DATA", F32(5000, 2048, 800, 0, 0, 0))));
        t.Add(A, [Game], World((Cell(CellId(0), 0), [Hills(0)]), (Cell(CellId(1), 1), [rock]))).Add(Old, [Game], With(Plain(0), 0x5000, 2048));
        Assert.Equal("0:ask", States(t.Plan()), "moved into another cell by Alpha, put back by the later mod");

        // Alpha's own patch put it back before: that one knew the ground
        t.Add(A, [Game], With(Hills(0), 0x5000, 100)).Add("Alpha Patch.esp", [Game, A], With(Hills(0), 0x5000, 2048));
        t.Add("Older Copy.esp", [Game], With(Plain(0), 0x5000, 2048));
        Assert.Equal("0:back", States(t.Plan()), "it stood there for Alpha too");
    }

    /// <summary>Alpha needs Base, which has the rock too. What counts is the newest of the plugins that belong together, in any cell.</summary>
    [Test]
    public static void Land_asks_what_the_newest_plugin_of_the_grounds_maker_did()
    {
        const string Base = "Base.esm", Patch = "Alpha Patch.esp";
        byte[] Stone(uint id, float x) => Record("REFR", id, Cat(Sub("NAME", U32(Rock)), Sub("DATA", F32(x, 2048, 800, 0, 0, 0))));
        Action<EspBuilder> Two(byte[][] first, params byte[][] second) => World((Cell(CellId(0), 0), first), (Cell(CellId(1), 1), second));
        Action<EspBuilder> stat = e => e.Top("STAT", Record("STAT", Rock, Sub("EDID", Z("Rock"))));
        foreach (var (what, id, make, state) in new (string, uint, Action<Bench, uint>, string)[]
        {
            ("Alpha carried it into the next cell, Base has it here", 0x5000, (t, id) => t.Add(Base, [Game], Two([Stone(id, 2048)])).Add(A, [Game, Base], Two([Hills(0)], Stone(id, 5000))), "ask"),
            ("Alpha's patch carried it away", 0x5000, (t, id) => t.Add(Base, [Game], Two([Stone(id, 2048)])).Add(A, [Game, Base], Two([Hills(0), Stone(id, 2048)])).Add(Patch, [Game, A], Two([Hills(0)], Stone(id, 5000))), "ask"),
            ("only Alpha's patch has it, in the next cell", 0x5000, (t, id) => t.Add(Base, [Game], Two([Plain(0)])).Add(A, [Game, Base], Two([Hills(0)])).Add(Patch, [Game, A], Two([Hills(0)], Stone(id, 5000))), "ask"),
            ("Base placed it, Alpha moved it", 0x01000900, (t, id) => t.Add(Base, [Game], Two([Stone(id, 2048)])).Add(A, [Game, Base], Two([Hills(0), Stone(id, 100)])), "ask"),
            ("Base placed it, Alpha left it", 0x01000900, (t, id) => t.Add(Base, [Game], Two([Stone(id, 2048)])).Add(A, [Game, Base], Two([Hills(0)])), "back"),
        })
        {
            using var t = new Bench();
            t.Add(Game, [], Two([Plain(0), .. id == 0x5000 ? new[] { Stone(id, 2048) } : []], Plain(1)), stat);
            make(t, id);
            t.Add(Old, [Game, Base], Two([Plain(0), Stone(id, 2048)]));
            Assert.Equal("0:" + state, States(t.Plan()), what);
            if (state == "back") continue;
            Assert.Contains("1 thing that Old Copy placed", t.Plan().Cells.Single().Why ?? "", what + ": says whose");
            // a mod after it has the rock in the next cell: nothing stands here any more
            t.Add("Last.esp", [Game, Base], Two([], Stone(id, 5000)));
            Assert.Equal("0:back", States(t.Plan()), what + ", but a later mod took it away again");
        }
    }

    /// <summary>A thing at no real place is in no cell, and must not stop the look.</summary>
    [Test]
    public static void Land_with_a_thing_at_a_broken_place_is_still_looked_at()
    {
        using var t = new Bench();
        foreach (var x in new[] { float.NaN, float.PositiveInfinity })
        {
            t.Mod(A, Hills(0)).Add(Old, [Game], World((Cell(CellId(0), 0), [Plain(0), Record("REFR", 0x01000900, Cat(Sub("NAME", U32(Rock)), Sub("DATA", F32(x, 2048, 800, 0, 0, 0))))])));
            Assert.Equal("0:back", States(t.Plan()), $"a thing at {x}");
        }
    }

    /// <summary>The middle of a house stands on ground that stays, its corner on the hill.</summary>
    [Test]
    public static void Land_under_the_corner_of_a_house_is_asked()
    {
        using var t = new Bench();
        const uint house = 0x01000800;
        foreach (var (size, scale, turn, state) in new[] { (600, 1f, 0f, "back"), (1400, 1f, 0f, "ask"), (700, 2f, 0f, "ask"), (1400, 1f, MathF.PI / 2, "back"),
            (1400, float.NaN, 0f, "ask"), (1400, 0f, 0f, "ask"), (1400, float.PositiveInfinity, 0f, "ask"), (1400, 1f, float.NaN, "ask"), (1400, 1f, float.PositiveInfinity, "ask") })
        {
            var bounds = new[] { -size, -10, 0, size, 10, 200 }.SelectMany(v => BitConverter.GetBytes((short)v)).ToArray();
            t.Mod(A, Hills(0)).Add(Old, [Game], World((Cell(CellId(0), 0), [Plain(0), Record("REFR", 0x01000900, Cat(Sub("NAME", U32(house)), Sub("XSCL", F32(scale)), Sub("DATA", F32(100, 2048, 800, 0, 0, turn))))])),
                e => e.Top("STAT", Record("STAT", house, Cat(Sub("EDID", Z("House")), Sub("OBND", bounds)))));
            Assert.Equal("0:" + state, States(t.Plan()), $"{size} long, {scale} times, turned {turn}");
        }
        // a house that reaches only to one side: the game turns it clockwise, so its north side points to the hill in the east
        foreach (var (turn, state) in new[] { (MathF.PI / 2, "ask"), (-MathF.PI / 2, "back") })
        {
            var bounds = new[] { -10, 0, 0, 10, 1400, 200 }.SelectMany(v => BitConverter.GetBytes((short)v)).ToArray();
            t.Add(Old, [Game], World((Cell(CellId(0), 0), [Plain(0), Record("REFR", 0x01000900, Cat(Sub("NAME", U32(house)), Sub("DATA", F32(100, 2048, 800, 0, 0, turn))))])),
                e => e.Top("STAT", Record("STAT", house, Cat(Sub("EDID", Z("House")), Sub("OBND", bounds)))));
            Assert.Equal("0:" + state, States(t.Plan()), $"one-sided, turned {turn}");
        }
    }

    /// <summary>Alpha's texture grows grass, and a later mod that did not know it put a floor there.</summary>
    [Test]
    public static void Land_with_new_grass_through_things_of_another_mod_is_asked()
    {
        using var t = new Bench();
        byte[] Floor(float at) => Record("REFR", 0x01000900, Cat(Sub("NAME", U32(0x01000801)), Sub("DATA", F32(at, at, 800, 0, 0, 0))));
        foreach (var (grass, at, model, state) in new[] { (true, 1000f, "roads/floor.nif", "ask"), (true, 3000f, "roads/floor.nif", "back"), (false, 1000f, "roads/floor.nif", "back"), (true, 1000f, "landscape/rocks/RockL01.nif", "back") })
        {
            t.Add(A, [Game], Cells(Ground(LandId(0), Flat, texture: 0x01000800)), e => e.Top("LTEX", Record("LTEX", 0x01000800, Cat(Sub("EDID", Z("Meadow")), grass ? Sub("GNAM", U32(0x3100)) : []))))
                .Add(Old, [Game], World((Cell(CellId(0), 0), [Plain(0), Floor(at)])), e => e.Top("STAT", Record("STAT", 0x01000801, Cat(Sub("EDID", Z("Thing")), Sub("MODL", Z(model))))));
            var c = t.Plan().Cells.Single();
            Assert.Equal(state, c.State, $"grass {grass}, {model} at {at}");
            if (state == "ask") Assert.Contains("Grass would grow through 1 thing that Old Copy placed", c.Why ?? "", "says what");
        }
        // grass around a tree is as it should be, on a street it is not
        t.Add(A, [Game], Cells(Ground(LandId(0), Flat, texture: 0x01000800)), e => e.Top("LTEX", Record("LTEX", 0x01000800, Cat(Sub("EDID", Z("Meadow")), Sub("GNAM", U32(0x3100))))));
        foreach (var (model, state) in new[] { ("Landscape/Trees/TreePine01.nif", "back"), ("Architecture/Streets/Street01.nif", "ask"), ("Clutter/Planter01.nif", "ask"), ("Plants/Fern01.nif", "back"),
            ("Clutter/Crockery01.nif", "ask"), ("Furniture/RockingChair.nif", "ask"), (@"RockyCove\House.nif", "ask"), (@"MountainCabin\Floor.nif", "ask"), ("Architecture/TreeHouse01.nif", "ask"),
            ("Architecture/Plantation.nif", "ask"), ("Clutter/PlantPot01.nif", "ask"), (@"Landscape\Trees\Aspen01.nif", "back"), ("Landscape/MountainPeak01.nif", "back"), (@"mymod\BigRock01.nif", "back") })
        {
            t.Add(Old, [Game], World((Cell(CellId(0), 0), [Plain(0), Record("REFR", 0x01000900, Cat(Sub("NAME", U32(0x01000801)), Sub("DATA", F32(1000, 1000, 800, 0, 0, 0))))])),
                e => e.Top("STAT", Record("STAT", 0x01000801, Cat(Sub("EDID", Z("Thing")), Sub("MODL", Z(model))))));
            Assert.Equal("0:" + state, States(t.Plan()), model);
        }
    }

    /// <summary>Alpha dug a hollow and lowered the water, or cut a hole for its cellar. The cell record of the last mod is used
    /// all the same, so the shape alone would be a flooded hollow.</summary>
    [Test]
    public static void Land_whose_water_or_holes_do_not_come_back_is_asked()
    {
        using var t = new Bench();
        byte[] With(byte[] more, byte hide = 0) => Record("CELL", CellId(0), Cat(Sub("DATA", [2, 0]), Sub("XCLC", [.. U32(0, 0), hide, 0, 0, 0]), more));
        foreach (var (what, mine, says) in new[] { ("water", With(Sub("XCLW", F32(500))), "the height of the water"), ("hole", With([], 4), "the holes in the ground") })
        {
            t.Add(A, [Game], World((mine, [Ground(LandId(0), Pit)]))).Mod(Old, Plain(0));
            var c = t.Plan().Cells.Single();
            Assert.Equal("ask", c.State, what);
            Assert.Contains(says, c.Why ?? "", "says what");
            Assert.Contains(says, c.Options[0].Say, "in the choice too");
            t.Add(Old, [Game], World((mine, [Plain(0)])));
            Assert.Equal("0:back", States(t.Plan()), what + " is used already");
        }
    }

    // ------------------------------------------------------------ edges

    [Test]
    public static void Land_that_would_not_meet_the_next_cell_is_left_out()
    {
        using var t = new Bench();
        t.Mod(A, Ground(LandId(0), High), Hills(1)).Mod(Old, Plain(0), Plain(1));
        var plan = t.Good("one of two");
        Assert.Equal("0:left 1:back", States(plan), "only the hill that meets its neighbours");
        Assert.Contains("a step of 2.9 m on the east side, at 1, 0", plan.Cells.Single(c => c.X == 0).Why ?? "", "says how high and where");
        Assert.Equal(1, Written(plan).Count, "one record");

        // all three raised: they meet each other
        t.Mod(A, [.. Enumerable.Range(0, 3).Select(x => Ground(LandId(x), High))]).Mod(Old, Plain(0), Plain(1), Plain(2));
        Assert.Equal("0:back 1:back 2:back", States(t.Good("together")), "together");
        // the third is not changed: the second does not meet it, and then the first has nothing to meet
        t.Mod(A, Ground(LandId(0), High), Ground(LandId(1), High)).Mod(Old, Plain(0), Plain(1));
        plan = t.Plan();
        Assert.Equal("0:left 1:left", States(plan), "none");
        Assert.Equal("none of the lost land can be put back", plan.Refusal, "nothing to write");
    }

    /// <summary>The ground of the next cell seems to fit, but Concord cannot tell that the game uses it.</summary>
    [Test]
    public static void Land_next_to_a_cell_that_cannot_be_judged_is_left_out()
    {
        using var t = new Bench();
        t.Mod(A, Ground(LandId(0), High)).Mod(Old, Plain(0)).Add(B, [Game], World((Cell(0x01000800, 1), [Ground(0x01000801, High)])));
        var c = t.Plan().Cells.Single(c => c.X == 0);
        Assert.Equal("left", c.State, "two cell records next to it");
        Assert.Contains("cannot tell which ground the next cell has, on the east side, at 1, 0", c.Why ?? "", "says where");
        t.Mod(A, Hills(0));
        Assert.Equal("back", t.Plan().Cells.Single(c => c.X == 0).State, "a hill that leaves the edge as it is may come back");
        t.Mod(A, Ground(LandId(0), High)).Add(B, [Game], World((Cell(CellId(1), 1), [Record("LAND", LandId(1), [], 0x20)])));
        Assert.Contains("cannot tell which ground the next cell has", t.Plan().Cells.Single(c => c.X == 0).Why ?? "", "deleted ground next to it");
        t.Mod(B, null, Ground(LandId(1), High)).Mod("Concord - Placed Objects Patch.esp", null, Plain(1));
        Assert.Equal("left", t.Plan().Cells.Single(c => c.X == 0).State, "another patch by Concord next to it");
    }

    /// <summary>Two mods made the cell behind the last one anew, and neither ground has a shape Concord could read.</summary>
    [Test]
    public static void Land_next_to_an_unknown_edge_is_left_out()
    {
        using var t = new Bench();
        var strange = World((Cell(0x01000800, 3), [Record("LAND", 0x01000801, Sub("DATA", U32(1)))]));
        t.Mod(A, null, null, Ground(LandId(2), High)).Mod(Old, null, null, Plain(2)).Add(B, [Game], strange).Add("Charlie.esp", [Game], strange);
        Assert.Contains("on the east side, at 3, 0", t.Plan().Cells.Single(c => c.X == 2).Why ?? "", "its edge may not move");
        t.Mod(A, null, null, Hills(2));
        Assert.Equal("back", t.Plan().Cells.Single(c => c.X == 2).State, "a hill leaves it where it is");
        using var one = new Bench().Mod(A, null, null, Ground(LandId(2), High)).Mod(Old, null, null, Plain(2)).Add(B, [Game], strange);
        Assert.Contains("on the east side, at 3, 0", one.Plan().Cells.Single(c => c.X == 2).Why ?? "", "ground without a shape that only one mod has");
    }

    /// <summary>A step that is there already, or one a mod hides under a cave mouth, does not count.</summary>
    [Test]
    public static void Land_edges_no_worse_than_now_or_not_drawn_are_fine()
    {
        using var t = new Bench();
        // Alpha raised both cells, the old copy took one back: the edge is open now and closes
        t.Mod(A, Ground(LandId(0), High), Ground(LandId(1), High), Ground(LandId(2), High)).Mod(Old, Plain(0));
        Assert.Equal("0:back", States(t.Good("closes a step")), "closes it");
        var hidden = Record("CELL", CellId(1), Cat(Sub("DATA", [2, 0]), Sub("XCLC", [.. U32(1, 0), 15, 0, 0, 0])));
        t.Mod(A, Ground(LandId(0), High)).Add(Old, [Game], World((Cell(CellId(0), 0), [Plain(0)]), (hidden, [Plain(1)])));
        Assert.Equal("0:back", States(t.Good("hidden")), "the next cell's ground is not drawn");
    }

    [Test]
    public static void Land_that_only_fits_together_is_chosen_together()
    {
        using var t = new Bench();
        t.Mod(A, [.. Enumerable.Range(0, 3).Select(x => Ground(LandId(x), High))]).Mod(B, [.. Enumerable.Range(0, 3).Select(x => Ground(LandId(x), Pit))]);
        var plan = t.Plan();
        Assert.Equal("together,together,together", string.Join(',', plan.Cells.Select(c => c.Options[0].Fits)), "says so before the choice");
        t.Pick("Alpha", 0, LandBack.Use);
        plan = t.Plan();
        Assert.Equal("0:left 1:ask 2:ask", States(plan), "one alone does not meet the next");
        Assert.Contains("That cell needs your choice first", plan.Cells.Single(c => c.X == 0).Why ?? "", "says what to do");
        t.Pick("Alpha", null, LandBack.Use);
        Assert.Equal("0:back 1:back 2:back", States(t.Good("all")), "all of Alpha's");
        t.Pick("Bravo", 1, LandBack.Use);
        Assert.Equal("0:left 1:kept 2:left", States(t.Plan()), "the middle stays: the others cannot come back");
    }

    // ------------------------------------------------------------ what it leaves alone

    [Test]
    public static void Land_of_a_generated_plugin_never_counts()
    {
        using var t = new Bench();
        t.Mod(A, Hills(0)).Mod(Old, Plain(0)).Mod("DynDOLOD.esp", Ground(LandId(0), Pit));
        var plan = t.Good("under a generated plugin");
        Assert.Equal("0:back", States(plan), "judged without it");
        Assert.False(plan.Patch.Masters.Contains("DynDOLOD.esp"), "not needed by the patch");
        Assert.True(plan.Notes.Any(n => n.Contains("before DynDOLOD.esp")), "and where the patch has to be: " + string.Join(" ", plan.Notes));
        t.Mod("Groundskeeper.esp", Ground(LandId(0), Pit));
        plan = t.Good("under a tool that evens out the ground");
        Assert.True(plan.Notes.Any(n => n.Contains("before Groundskeeper.esp in MO2, then run Groundskeeper again")), string.Join(" ", plan.Notes));
        t.Mod("Bashed Patch, 0.esp", Hills(0));
        Assert.Equal("0:back", States(t.Plan()), "a merged patch has no wish of its own");
    }

    [Test]
    public static void Land_cells_are_not_copied_from_a_merged_patch()
    {
        using var t = new Bench();
        var merged = Record("CELL", CellId(0), Cat(Sub("EDID", Z("Merged")), Sub("DATA", [2, 0]), Sub("XCLC", [.. U32(0, 0), 0, 0, 0, 0])));
        t.Mod(A, Hills(0)).Mod(Old, Plain(0)).Add("Bashed Patch, 0.esp", [Game], World((merged, [Plain(0)])));
        var plan = t.Good("under a merged patch");
        var cells = new List<EspRecord>();
        EspRecords.Walk(plan.Patch.Bytes, null, r => { if (r.Signature == "CELL") cells.Add(r); });
        Assert.Null(cells.Single().Sub(EspRecords.Sig("EDID")), "the cell of the mods");
        Assert.True(plan.Notes.Any(n => n.Contains("then run Wrye Bash again")), string.Join(" ", plan.Notes));
        Assert.True(plan.Notes.Any(n => n.Contains("make the patch again")), "it is a copy");
        Assert.True(plan.Sources.Contains(A) && plan.Sources.Contains(Old), "copied from: " + string.Join(", ", plan.Sources));
    }

    /// <summary>The patch comes after Concord's other patches: what the player chose there for the cell must stay.</summary>
    [Test]
    public static void Land_keeps_the_cell_of_another_concord_patch()
    {
        using var t = new Bench();
        var chosen = Record("CELL", CellId(0), Cat(Sub("DATA", [2, 0]), Sub("XCLC", [.. U32(0, 0), 0, 0, 0, 0]), Sub("XCLW", F32(123))));
        t.Mod(A, Hills(0)).Mod(Old, Plain(0)).Add("Concord - Record Choices Patch.esp", [Game], World((chosen, [])));
        var plan = t.Good("after another patch");
        var cells = new List<EspRecord>();
        EspRecords.Walk(plan.Patch.Bytes, null, r => { if (r.Signature == "CELL") cells.Add(r); });
        Assert.Equal(123f, cells.Single().Sub(EspRecords.Sig("XCLW")) is { } w ? BitConverter.ToSingle(w.Span) : 0, "the water chosen there");
        Assert.Equal(Game, string.Join(',', plan.Patch.Masters), "the other patch is not needed");
        const string again = "Look for lost land again after you change or undo Concord - Record Choices Patch.esp";
        Assert.True(plan.Notes.Any(n => n.StartsWith(again, StringComparison.Ordinal)), "it holds a copy of that choice: " + string.Join(" ", plan.Notes));
        t.Mod("Later.esp", Plain(0));
        Assert.False(t.Good("a later mod has the cell").Notes.Any(n => n.StartsWith(again, StringComparison.Ordinal)), "the copy is of the later mod's cell");
        t.Mod("Later.esp").Add("Concord - Record Choices Patch.esp", [Game], b => b.Top("STAT", Record("STAT", Rock, Sub("EDID", Z("Rock")))));
        Assert.False(t.Good("the choice is gone").Notes.Any(n => n.StartsWith(again, StringComparison.Ordinal)), "nothing copied from it");
    }

    [Test]
    public static void Land_of_a_light_plugin_comes_back()
    {
        using var t = new Bench();
        t.Add(A, [Game], Cells(Ground(LandId(0), Hill, texture: 0x01000800)), e => e.Top("LTEX", Record("LTEX", 0x01000800, Sub("EDID", Z("Moss"))))).Mod(Old, Plain(0));
        var file = Path.Combine(t.Dir, A);
        var bytes = File.ReadAllBytes(file);
        bytes[9] |= 2;   // 0x200: light
        File.WriteAllBytes(file, bytes);
        var plan = t.Good("light");
        Assert.Equal($"0:back {Game},{A}", $"{States(plan)} {string.Join(',', plan.Patch.Masters)}", "with its texture");
        Assert.True((plan.Patch.Bytes[9] & 2) != 0, "the patch is light too");
    }

    [Test]
    public static void Land_nothing_is_written_or_taken_out_while_a_plugin_cannot_be_read()
    {
        using var t = new Bench();
        t.Mod(A, Hills(0)).Mod(Old, Plain(0));
        var plan = t.Good("before");
        t.Apply(plan, t.Preview(plan));
        // Alpha changes nothing any more, but another file is damaged
        t.Mod(A, Plain(0)).Mod(B, Plain(0));
        File.WriteAllBytes(Path.Combine(t.Dir, B), [1, 2, 3]);
        var p = t.Preview(t.Plan());
        Assert.Contains("Bravo.esp could not be read", p.Patch.Refusal ?? "", "says which");
        Assert.False(p.Remove, "the patch stays");
        t.Mod(A, Hills(0));
        File.WriteAllBytes(Path.Combine(t.Dir, B), [1, 2, 3]);
        Assert.Contains("could not be read", t.Plan().Refusal ?? "", "nor is one written");
    }

    [Test]
    public static void Land_it_cannot_judge_is_left_out_with_the_reason()
    {
        string Why(Action<Bench> fill)
        {
            using var t = new Bench();
            fill(t);
            var plan = t.Plan();
            Assert.Equal("0:left", States(plan), "left out");
            Assert.Equal(0, plan.Patch.Bytes.Length, "not written");
            return plan.Cells.Single().Why ?? "";
        }
        Assert.Contains("each made this cell anew", Why(t => t.Mod(A, Hills(0)).Add(B, [Game], World((Cell(0x01000800, 0), [Ground(0x01000801, Pit)])))), "two cell records");
        Assert.Contains("Bravo takes the ground", Why(t => t.Mod(A, Hills(0)).Add(B, [Game], World((Cell(CellId(0), 0), [Record("LAND", LandId(0), [], 0x20)])))), "deleted");
        Assert.Contains("ground texture that is not in your list", Why(t => t.Mod(A, Ground(LandId(0), Hill, texture: 0x3FFF)).Mod(Old, Plain(0))), "missing texture");
        Assert.Contains("another patch by Concord", Why(t => t.Mod(A, Hills(0)).Mod(Old, Plain(0)).Mod("Concord - Placed Objects Patch.esp", Plain(0))), "in another patch");
    }

    [Test]
    public static void Land_textures_and_their_plugins_come_back()
    {
        using var t = new Bench();
        // Alpha paints its own texture; Bravo changes nothing but numbers its layer differently
        t.Add(A, [Game], Cells(Ground(LandId(0), Flat, texture: 0x01000800)), e => e.Top("LTEX", Record("LTEX", 0x01000800, Sub("EDID", Z("Moss"))))).Mod(Old, Plain(0));
        var plan = t.Good("textures");
        Assert.Equal("ground textures", plan.Cells.Single().Parts.Single().Part, "the part");
        Assert.Equal($"{Game},{A}", string.Join(',', plan.Patch.Masters), "it needs Alpha for the texture");
        t.Mod(A, Ground(LandId(0), Flat, texture: Grass)).Mod(B, Ground(LandId(0), Flat, texture: Snow));
        Assert.Equal("0:ask", States(t.Plan()), "two textures");
    }

    [Test]
    public static void Land_stops_at_254_masters()
    {
        foreach (var count in new[] { 253, 254 })
        {
            using var t = new Bench();
            var all = Enumerable.Range(0, count).ToList();
            t.Add(Game, [], Cells([.. all.Select(x => (byte[]?)Plain(x))]));
            foreach (var x in all)
                t.Add($"M{x:000}.esp", [Game], Cells([.. Enumerable.Repeat<byte[]?>(null, x), Ground(LandId(x), Flat, texture: 0x01000800)]),
                    e => e.Top("LTEX", Record("LTEX", 0x01000800, Sub("EDID", Z("Own")))));
            t.Mod(Old, [.. all.Select(x => (byte[]?)Plain(x))]);
            if (count == 253) { Assert.Equal(254, t.Good("254").Patch.Masters.Count, "254 fit"); continue; }
            Assert.Contains("254", t.Plan().Refusal ?? "", "255 are refused, with the limit");
        }
    }

    // ------------------------------------------------------------ writing

    [Test]
    public static void Land_patch_is_written_made_again_and_undone()
    {
        using var t = new Bench();
        t.Mod(A, Hills(0), Hills(1)).Mod(Old, Plain(0)).Mod(B, null, Ground(LandId(1), Pit));
        var before = new[] { Game, A, Old, B }.ToDictionary(n => n, n => File.ReadAllBytes(Path.Combine(t.Dir, n)));
        var folder = Path.Combine(t.Mods, LandBack.PatchName);
        var plugin = Path.Combine(folder, LandBack.PatchName + ".esp");
        int Records() { using var _ = new MemoryStream(); var n = 0; EspRecords.Walk(File.ReadAllBytes(plugin), null, r => n += r.Signature == "LAND" ? 1 : 0); return n; }

        var plan = t.Good("first");
        var p = t.Preview(plan);
        Assert.Equal("1 1 0 0", $"{p.Back} {p.Ask} {p.Kept} {p.Left}", "counts");
        Assert.Equal("Alpha 2/1/1", $"{p.Mods[0].Mod} {p.Mods[0].Lost}/{p.Mods[0].Back}/{p.Mods[0].Ask}", "by mod");
        Assert.False(Directory.Exists(folder), "a preview writes nothing");
        Throws(() => t.Apply(plan, p, running: "ModOrganizer"), "ModOrganizer", "MO2 is open");
        var one = t.Apply(plan, p)!;
        Assert.True(one.Verified && plan.Patch.Bytes.SequenceEqual(File.ReadAllBytes(plugin)), "written as shown, and read back");
        p = t.Preview(plan);
        Assert.True(p.Done && p.Patch.Refusal != null, "the same again: nothing to do");

        // the second cell is chosen: made anew in the same folder
        t.Pick("Alpha", null, LandBack.Use);
        plan = t.Good("second");
        Throws(() => t.Apply(plan, p, 1), "changed since the preview", "the old preview does not count");
        p = t.Preview(plan);
        Assert.Equal(one.Id, p.Replaces, "takes the place of the first");
        Throws(() => t.Apply(plan, p, 1, _ => (false, ["bad"])), "bad", "a failed read-back");
        Assert.Equal(1, Records(), "brings the first patch back");
        p = t.Preview(plan);
        var two = t.Apply(plan, p, 2)!;
        Assert.Equal("2 1", $"{Records()} {Directory.GetDirectories(t.Mods).Length}", "two grounds in one mod folder");
        t.Undo(two.Id, 3);
        Assert.Equal(1, Records(), "undo gives the first one back");

        // an answer taken back is a question again at once
        p = t.Preview(t.Plan());
        LandBack.Pick(p, t.Choices, null, [Id(1)], null, Now);
        Assert.Equal("1 1 ask", $"{p.Back} {p.Ask} {p.Cells.Single(c => c.X == 1).State}", "counted as open");
        LandBack.Pick(t.Preview(t.Plan()), t.Choices, null, [Id(0)], LandBackChoices.Keep, Now);
        p = t.Preview(t.Plan());
        Assert.Equal("kept", p.Cells.Single(c => c.X == 0).State, "kept as it is");
        LandBack.Pick(p, t.Choices, null, [Id(0)], null, Now);
        Assert.Equal("back", p.Cells.Single(c => c.X == 0).State, "without the answer it comes back unasked, as before");
        Assert.True(Ledger.Read(t.LedgerFile).All(e => !System.Text.Json.JsonSerializer.Serialize(e).Contains("xEdit check")), "the ledger calls it a lost land patch");

        // Alpha is gone: nothing is lost any more, the patch goes
        t.Mod(A, Plain(0), Plain(1));
        plan = t.Plan();
        p = t.Preview(plan);
        Assert.True(p.Remove && p.Patch.Refusal == null, "only taken out: " + p.Patch.Refusal);
        Assert.Null(t.Apply(plan, p, 4), "no new patch");
        Assert.False(Directory.Exists(folder), "nothing is left in MO2's mods");
        foreach (var (name, bytes) in before.Where(b => b.Key != A)) Assert.True(bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(t.Dir, name))), name + " is untouched");
        Assert.True(Ledger.Read(t.LedgerFile).Count >= 4, "every step is in the ledger");
    }

    // ------------------------------------------------------------ the command

    [Test]
    public static void Land_command_looks_asks_writes_and_undoes()
    {
        var dir = Directory.CreateTempSubdirectory("concord-landcmd-").FullName;
        var keep = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            File.WriteAllText(Path.Combine(dir, "ModOrganizer.ini"), $"[General]\ngamePath={Path.Combine(dir, "Game").Replace('\\', '/')}\nselected_profile=Test\n");
            void Save(string where, string name, string[] masters, params byte[]?[] lands)
            {
                var b = new EspBuilder();
                foreach (var m in masters) b.Master(m);
                Cells(lands)(b);
                if (name == A) b.Top("LTEX", Record("LTEX", 0x01000800, Sub("EDID", Z("Moss"))));
                b.Save(Path.Combine(dir, where), name);
            }
            Save("Game/Data", Game, [], Plain(0), Plain(1));
            Save("mods/Alpha", A, [Game], Ground(LandId(0), Hill, texture: 0x01000800, light: 7), Hills(1));
            Save("mods/Bravo", B, [Game], null, Ground(LandId(1), Pit));
            Save("mods/Old Copy", Old, [Game], Plain(0));
            var profile = Path.Combine(dir, "profiles", "Test");
            foreach (var d in new[] { profile, Path.Combine(dir, "overwrite") }) Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(profile, "modlist.txt"), "+Old Copy\n+Bravo\n+Alpha\n");
            File.WriteAllText(Path.Combine(profile, "plugins.txt"), $"*{Game}\n*{A}\n*{B}\n*{Old}\n");
            File.WriteAllText(Path.Combine(profile, "loadorder.txt"), $"{Game}\n{A}\n{B}\n{Old}\n");
            var root = Path.Combine(dir, "ws");
            Workspace.Init(new Instance(dir), "Test", root);
            (int Code, string Out, string Err) Run(params string[] args)
            {
                var (o, e) = (Console.Out, Console.Error);
                var (so, se) = (new StringWriter(), new StringWriter());
                Console.SetOut(so);
                Console.SetError(se);
                try { return (Concord.Cli.Program.Dispatch([.. args, "--workspace", root]), so.ToString(), se.ToString()); }
                finally { Console.SetOut(o); Console.SetError(e); }
            }
            JsonNode Read(params string[] args)
            {
                var r = Run([.. args, "--json"]);
                Assert.Equal(0, r.Code, string.Join(' ', args) + ": " + r.Err);
                return JsonNode.Parse(r.Out)!;
            }

            Assert.Contains("run concord land first", Run("land", "--yes").Err, "nobody looked yet");
            Assert.Contains("not looked at yet", Run("land", "pick", "--mod", "Alpha", "--use").Err, "nor is there anything to choose");
            Assert.Contains("[ask] Skyrim 1, 0", Run("land").Out, "the lines name the cell");
            Assert.True(Read("land", "status")["patch"] == null, "nothing written");
            Assert.Equal(1, (int)Read("land", "pick", "--mod", "Alpha", "--cell", Id(1), "--use")["answered"]!, "answered");
            Assert.Contains("your choices changed", Run("land", "--yes").Err + JsonNode.Parse(File.ReadAllText(Path.Combine(root, "state", "land-back.json")))!["patch"]!["refusal"], "look again first");
            var p = Read("land")["preview"]!;
            Assert.Equal("2 0", $"{p["back"]} {p["ask"]}", "both come back");
            Concord.Cli.Program.RunningNow = () => ["ModOrganizer"];
            Assert.Equal(1, Run("land", "--yes").Code, "not while MO2 is open");
            Concord.Cli.Program.RunningNow = () => [];
            var id = (string)Read("land", "--yes")["id"]!;
            Assert.True(File.Exists(Path.Combine(dir, "mods", LandBack.PatchName, LandBack.PatchName + ".esp")), "written");
            var shown = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "state", "land-back.json")))!;
            Assert.Equal($"{id} true ", $"{shown["replaces"]} {shown["done"]} {shown["patch"]!["refusal"]}", "and the page knows");
            var s = Read("land", "status")["patch"]!;
            Assert.Equal($"{id} 2 False", $"{s["id"]} {s["records"]} {(bool)s["on"]!}", "in place, switched off");

            // turned on in MO2: the patch itself is not a mod whose ground counts
            File.WriteAllText(Path.Combine(profile, "modlist.txt"), $"+{LandBack.PatchName}\n" + File.ReadAllText(Path.Combine(profile, "modlist.txt")));
            foreach (var (file, star) in new[] { ("plugins.txt", "*"), ("loadorder.txt", "") }) File.AppendAllText(Path.Combine(profile, file), star + LandBack.PatchName + ".esp\n");
            Assert.True((bool)Read("land", "status")["patch"]!["on"]!, "turned on");
            p = Read("land")["preview"]!;
            Assert.True((bool)p["done"]!, "it holds all of it already");
            Assert.Equal(0, Read("land", "status")["patch"]!["missing"]!.AsArray().Count, "all it needs is there");
            // a mod it needs is switched off: the game would not start
            var active = File.ReadAllText(Path.Combine(profile, "plugins.txt"));
            File.WriteAllText(Path.Combine(profile, "plugins.txt"), active.Replace($"*{A}\n", ""));
            Assert.Equal(A, string.Join(',', Read("land", "status")["patch"]!["missing"]!.AsArray()), "names what is missing");
            Assert.Contains($"needs {A}", Run("land", "status").Out, "in the command's words too");
            File.WriteAllText(Path.Combine(profile, "plugins.txt"), active);
            Assert.Equal(0, Read("land", "pick", "--cell", Id(1), "--keep")["cells"]!.AsArray().Count - 1, "keep takes no value");
            Assert.Equal(1, (int)Read("land")["preview"]!["patch"]!["records"]!, "one cell less");
            Assert.Equal(0, Run("xfix", "undo", id, "--apply").Code, "undo");
            Assert.True(Read("land", "status")["patch"] == null, "gone");
            Assert.Equal(1, Run("land", "sideways").Code, "a word it does not know");
            Assert.Contains("--cells is not an option", Run("land", "pick", "--cells", Id(1), "--keep").Err, "an option it does not know");
            Assert.Contains("--mod needs a value", Run("land", "pick", "--keep", "--mod").Err, "a word is missing");
            Assert.Contains("--use takes no value", Run("land", "pick", "--cell", Id(1), "--use", "Alpha").Err, "a word too many");
        }
        finally
        {
            Concord.Cli.Program.RunningNow = keep;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
