using System.Buffers.Binary;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.TestSupport;

namespace Concord.Tests;

/// <summary>Script settings a later plugin has emptied, and the four smaller checks beside it (lane lostset024). Every check has
/// made-up plugins that must be found and ones that must not.</summary>
public static class LostSettingsTests
{
    // ---------------------------------------------------------------- plugin bytes

    private const uint Light = 0x200, Deleted = 0x20;

    private static byte[] Sub(string sig, byte[] d) => [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((ushort)d.Length), .. d];
    private static byte[] Z(string s) => [.. Encoding.ASCII.GetBytes(s), 0];
    private static byte[] U(uint v) => BitConverter.GetBytes(v);
    private static byte[] H(int v) => BitConverter.GetBytes((ushort)v);
    private static byte[] W(string s) => [.. H(s.Length), .. Encoding.ASCII.GetBytes(s)];

    private static byte[] Flagged(string sig, uint flags, uint fid, params byte[][] subs)
    {
        byte[] body = [.. subs.SelectMany(s => s)];
        return [.. Encoding.ASCII.GetBytes(sig), .. U((uint)body.Length), .. U(flags), .. U(fid), .. new byte[4], .. H(44), .. new byte[2], .. body];
    }

    private static byte[] Rec(string sig, uint fid, params byte[][] subs) => Flagged(sig, 0, fid, subs);
    private static byte[] Edid(string name) => Sub("EDID", Z(name));
    private static byte[] Full(string name) => Sub("FULL", Z(name));

    private static byte[] Group(int type, uint label, params byte[][] content)
    {
        byte[] all = [.. content.SelectMany(c => c)];
        return [.. "GRUP"u8, .. U((uint)(24 + all.Length)), .. U(label), .. U((uint)type), .. new byte[8], .. all];
    }

    private static byte[] Versioned(float version, uint flags, string[] masters, params byte[][] records)
    {
        byte[][] head = [Sub("HEDR", [.. BitConverter.GetBytes(version), .. U(1), .. U(0x800)]),
            .. masters.SelectMany(m => new[] { Sub("MAST", Z(m)), Sub("DATA", new byte[8]) })];
        return [.. Flagged("TES4", flags, 0, head), .. Group(0, 0x54534551, records)];
    }

    private static byte[] Plugin(string[] masters, params byte[][] records) => Versioned(1.71f, 0, masters, records);

    // a script's property
    private static byte[] Obj(string name, uint form, short alias = -1) => [.. W(name), 1, 1, 0, 0, .. BitConverter.GetBytes(alias), .. U(form)];
    private static byte[] Int(string name, int v) => [.. W(name), 3, 1, .. BitConverter.GetBytes(v)];
    private static byte[] Objs(string name, params uint[] forms) =>
        [.. W(name), 11, 1, .. U((uint)forms.Length), .. forms.SelectMany(IEnumerable<byte> (f) => [0, 0, 0xFF, 0xFF, .. U(f)])];

    private static byte[] Scr(string name, params byte[][] props) => [.. W(name), 0, .. H(props.Length), .. props.SelectMany(p => p)];
    private static byte[] Scripts(params byte[][] scripts) => [.. H(5), .. H(2), .. H(scripts.Length), .. scripts.SelectMany(s => s)];
    private static byte[] Vmad(params byte[][] scripts) => Sub("VMAD", Scripts(scripts));

    /// <summary>A quest's: its scripts, which function runs at which stage, and the scripts of its aliases.</summary>
    private static byte[] QuestVmad(byte[][] scripts, (int Stage, string Script, string Function)[] fragments, params (short Alias, byte[] Script)[] aliases) =>
        Sub("VMAD", [.. Scripts(scripts), 2, .. H(fragments.Length), .. W(fragments.Length > 0 ? fragments[0].Script : ""),
            .. fragments.SelectMany(IEnumerable<byte> (f) => [.. H(f.Stage), 0, 0, 0, 0, 0, 0, 1, .. W(f.Script), .. W(f.Function)]),
            .. H(aliases.Length), .. aliases.SelectMany(IEnumerable<byte> (a) => [0, 0, .. BitConverter.GetBytes(a.Alias), .. U(0), .. Scripts(a.Script)])]);

    // ---------------------------------------------------------------- script bytes

    /// <summary>A compiled script with object properties; each function reads or sets some of them ("X" reads, "=X" sets,
    /// "Type.X" reads X on another object of that type, "=Type.X" sets it there, "?X" asks "if X", "!X" calls a function of X,
    /// ">X" hands X to a call on another object, "<X" to its own function, "~X" to a static one, "[X" sets an element of X). "A/F" is the function F of the state A. A property "Num.." is a number,
    /// "Its.." wants a thing that carries GuestScript.</summary>
    private static byte[] Pex(string name, string parent, string[] properties, params (string Function, string[] Touches)[] functions)
    {
        var strings = new List<string>();
        ushort At(string s) { var i = strings.IndexOf(s); if (i < 0) { strings.Add(s); i = strings.Count - 1; } return (ushort)i; }
        var body = new MemoryStream();
        void U16(Stream s, int x) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)x); s.Write(b); }
        void U32(Stream s, uint x) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, x); s.Write(b); }
        void Text(Stream s, string t) { U16(s, t.Length); s.Write(Encoding.Latin1.GetBytes(t)); }
        void Id(string t) { body.WriteByte(1); U16(body, At(t)); }
        static string Kind(string p) => p.StartsWith("Num", StringComparison.Ordinal) ? "int" : p.StartsWith("Its", StringComparison.Ordinal) ? "GuestScript" : "Form";
        U16(body, 0);                       // user flags
        U16(body, 1);                       // one object
        U16(body, At(name)); U32(body, 0); U16(body, At(parent)); U16(body, At("")); U32(body, 0); U16(body, At(""));
        U16(body, properties.Length);
        foreach (var p in properties)
        {
            U16(body, At($"::{p}_var")); U16(body, At(Kind(p))); U32(body, 0);
            if (Kind(p) == "int") { body.WriteByte(3); U32(body, 5); } else body.WriteByte(0);   // a number starts at 5
        }
        U16(body, properties.Length);
        foreach (var p in properties)
        {
            U16(body, At(p)); U16(body, At(Kind(p))); U16(body, At("")); U32(body, 0); body.WriteByte(7); U16(body, At($"::{p}_var"));
        }
        var states = functions.GroupBy(f => f.Function.Contains('/') ? f.Function.Split('/')[0] : "").ToList();
        U16(body, Math.Max(1, states.Count));
        if (states.Count == 0) { U16(body, At("")); U16(body, 0); }
        foreach (var state in states)
        foreach (var (i, (f, touches)) in state.Index())
        {
            if (i == 0) { U16(body, At(state.Key)); U16(body, state.Count()); }
            U16(body, At(f.Split('/')[^1])); U16(body, At("None")); U16(body, At("")); U32(body, 0); body.WriteByte(0); U16(body, 0);
            var others = touches.Where(t => t.Contains('.')).Select(t => t.TrimStart('=').Split('.')[0]).Distinct().ToList();
            U16(body, 1 + others.Count);
            U16(body, At("tmp")); U16(body, At("Form"));
            foreach (var o in others) { U16(body, At("on" + o)); U16(body, At(o)); }
            U16(body, touches.Length + touches.Count(t => t[0] == '!'));
            foreach (var t in touches)
            {
                var parts = t.TrimStart('=').Split('.');
                if (t[0] == '!') { body.WriteByte(14); Id("tmp"); Id($"::{t[1..]}_var"); body.WriteByte(23); Id("Do"); Id("tmp"); Id("tmp"); body.WriteByte(3); U32(body, 0); }
                else if (t[0] is '>' or '<') { body.WriteByte(23); Id("Count"); Id(t[0] == '<' ? "self" : "tmp"); Id("tmp"); body.WriteByte(3); U32(body, 1); Id($"::{t[1..]}_var"); }
                else if (t[0] == '~') { body.WriteByte(25); Id("Debug"); Id("Trace"); Id("tmp"); body.WriteByte(3); U32(body, 1); Id($"::{t[1..]}_var"); }
                else if (t[0] == '[') { body.WriteByte(33); Id($"::{t[1..]}_var"); body.WriteByte(3); U32(body, 0); Id("tmp"); }
                else if (parts.Length == 2) { body.WriteByte((byte)(t[0] == '=' ? 29 : 28)); Id(parts[1]); Id("on" + parts[0]); Id("tmp"); }
                else if (t[0] == '?') { body.WriteByte(22); Id($"::{t[1..]}_var"); body.WriteByte(3); U32(body, 1); }
                else if (t[0] == '=') { body.WriteByte(13); Id($"::{parts[0]}_var"); Id("tmp"); }
                else { body.WriteByte(13); Id("tmp"); Id($"::{parts[0]}_var"); }
            }
        }
        var all = new MemoryStream();
        U32(all, 0xFA57C0DE); all.WriteByte(3); all.WriteByte(2); U16(all, 1); U32(all, 0); U32(all, 0);
        Text(all, name + ".psc"); Text(all, "u"); Text(all, "m");
        U16(all, strings.Count);
        foreach (var s in strings) Text(all, s);
        all.WriteByte(0);
        body.WriteTo(all);
        return all.ToArray();
    }

    // ---------------------------------------------------------------- the made-up list

    private sealed record Made(string Name, byte[] Bytes, DateTime? Written = null, DateTime? Installed = null, string? Mod = null)
    {
        public string From => Mod ?? Name[..^4] + " mod";
    }

    private static LostReport Check(Made[] plugins, (string Mod, byte[] Pex)[]? scripts = null, string? log = null, Dictionary<string, string[]>? users = null)
    {
        var dir = Directory.CreateTempSubdirectory("concord-lost-").FullName;
        try
        {
            var data = new VirtualData();
            var order = plugins.Select(p =>
            {
                var f = Path.Combine(dir, p.Name);
                File.WriteAllBytes(f, p.Bytes);
                if (p.Installed is { } c) File.SetCreationTime(f, c);
                if (p.Written is { } w) File.SetLastWriteTime(f, w);
                return (p.Name, f, p.From);
            }).ToList();
            foreach (var (mod, pex) in scripts ?? [])
            {
                var name = Concord.Core.Formats.Pex.Parse(pex).Name.ToLowerInvariant();
                var f = Path.Combine(dir, $"{data.Files.Sum(x => x.Value.Count)}.pex");
                File.WriteAllBytes(f, pex);
                var rel = $"scripts/{name}.pex";
                if (!data.Files.TryGetValue(rel, out var list)) data.Files[rel] = list = [];
                list.Add(new Provider(mod, true, f, null));
            }
            string? logFile = null;
            if (log != null) File.WriteAllText(logFile = Path.Combine(dir, "Papyrus.0.log"), log);
            return LostSettings.Check(order, new LostInputs(data, new ScriptStore(data), s => users?.GetValueOrDefault(s) ?? [], null, logFile));
        }
        finally { Fence.Recycle(Path.GetTempPath(), dir); }
    }

    private static List<LostRow> Of(this LostReport r, string kind) => r.Rows.Where(x => x.Kind == kind).ToList();

    // the quest mod: quest 800 with two settings, and the things they are filled with
    private static readonly string[] WeddingProps = ["Priest", "Marker"];
    private static byte[] Wedding(params (string, string[])[] functions) => Pex("WeddingScript", "Quest", WeddingProps,
        functions.Length > 0 ? functions : [("OnInit", ["Priest", "Marker"])]);

    private static byte[] Quest(uint fid, params byte[][] props) => Rec("QUST", fid, Edid("Wedding"), Vmad(Scr("WeddingScript", props)), Full("A Winter Wedding"));

    private static byte[] Base(params byte[][] more) => Plugin([],
        [Quest(0x800, Obj("Priest", 0x801), Obj("Marker", 0x802)), Rec("NPC_", 0x801, Edid("PriestNpc")), Rec("ACTI", 0x802, Edid("AltarMarker")), .. more]);

    // ---------------------------------------------------------------- 1. emptied: found

    [Test]
    public static void Emptied_a_setting_the_winner_lacks_is_found_with_both_mods()
    {
        var r = Check([new("Wedding.esp", Base()), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))], [("Wedding mod", Wedding())]);
        var row = r.Of(LostSettings.Emptied).Single();
        Assert.True(row.Look, "to look at");
        Assert.Equal("Patch.esp", row.Plugin, "who emptied it");
        Assert.Equal("Wedding.esp", row.Other, "who filled it");
        Assert.Equal("Patch mod", row.Mod, "its mod");
        Assert.Contains("A Winter Wedding", row.What, "what it is");
        Assert.Contains("quest", row.What, "the kind of thing");
        Assert.Contains("Priest", string.Join("|", row.More), "the setting");
        Assert.False(string.Join("|", row.More).Contains("Marker"), "not the setting that is there");
        Assert.Equal("000800:Wedding.esp", row.Record, "record");
        Assert.Equal("unknown", row.Meant, "its author had the filled one before them");
        Assert.Contains("not known", row.Say, "and that is said");
        Assert.True(row.Todo.Length > 20, "what to do");
        Assert.Equal(1, r.Look[LostSettings.Emptied], "count");
    }

    [Test]
    public static void Emptied_an_empty_object_and_an_emptied_list_count_too()
    {
        var pex = Pex("WeddingScript", "Quest", ["Priest", "Guests"], ("OnInit", ["Priest", "Guests"]));
        var full = Plugin([], Quest(0x800, Obj("Priest", 0x801), Objs("Guests", 0x801, 0x802)), Rec("NPC_", 0x801), Rec("NPC_", 0x802));
        var r = Check([new("Wedding.esp", full), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Priest", 0), Objs("Guests"))))], [("Wedding mod", pex)]);
        var more = string.Join("|", r.Of(LostSettings.Emptied).Single().More);
        Assert.Contains("Priest", more, "an object set to nothing");
        Assert.Contains("Guests", more, "a list without entries");
    }

    [Test]
    public static void Emptied_by_a_plugin_that_does_not_know_the_filler_is_an_accident_of_the_order()
    {
        // the first plugin leaves Priest empty, a fix fills it, a third plugin made from the first carries the empty one on
        var first = Plugin([], Quest(0x800, Obj("Marker", 0x802)), Rec("ACTI", 0x802));
        var fix = Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802), Obj("Priest", 0x01000801)), Rec("NPC_", 0x01000801));
        var third = Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802)));
        var r = Check([new("Wedding.esp", first), new("Fix.esp", fix), new("Third.esp", third)], [("Wedding mod", Wedding())]);
        var row = r.Of(LostSettings.Emptied).Single();
        Assert.Equal("Fix.esp", row.Other, "filled by the fix");
        Assert.Equal("Third.esp", row.Plugin, "emptied by the third");
        Assert.Equal("no", row.Meant, "not on purpose");
        Assert.Contains("after Third.esp", row.Todo, "the order can help here");
    }

    [Test]
    public static void Emptied_the_first_plugin_that_did_it_is_named_when_the_winner_only_carries_it_on()
    {
        var r = Check([new("Wedding.esp", Base()), new("Cut.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802)))),
            new("Last.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))], [("Wedding mod", Wedding())]);
        var row = r.Of(LostSettings.Emptied).Single();
        Assert.Equal("Last.esp", row.Plugin, "the winner is judged");
        Assert.Contains("Cut.esp", row.Say, "the first one that emptied it");
    }

    [Test]
    public static void Emptied_on_a_quest_alias_is_found_and_the_alias_is_named()
    {
        byte[] Q(params byte[][] props) => Rec("QUST", 0x800, Edid("Hunt"), QuestVmad([], [], (3, Scr("GuestAlias", props))),
            Sub("ALST", U(3)), Sub("ALID", Z("TheGuest")));
        var pex = Pex("GuestAlias", "ReferenceAlias", ["Gift"], ("OnDeath", ["Gift"]));
        var r = Check([new("Hunt.esp", Plugin([], Q(Obj("Gift", 0x801)), Rec("MISC", 0x801))), new("Patch.esp", Plugin(["Hunt.esp"], Q()))], [("Hunt mod", pex)]);
        var row = r.Of(LostSettings.Emptied).Single();
        Assert.Contains("TheGuest", row.What, "alias name");
    }

    [Test]
    public static void Emptied_two_roles_of_one_quest_with_the_same_script_are_one_row()
    {
        byte[] Q(params byte[][] props) => Rec("QUST", 0x800, Edid("Hunt"), QuestVmad([], [], (3, Scr("GuestAlias", props)), (4, Scr("GuestAlias", props))),
            Sub("ALST", U(3)), Sub("ALID", Z("TheGuest")), Sub("ALST", U(4)), Sub("ALID", Z("TheHost")));
        var pex = Pex("GuestAlias", "ReferenceAlias", ["Gift"], ("OnDeath", ["Gift"]));
        var r = Check([new("Hunt.esp", Plugin([], Q(Obj("Gift", 0x801)), Rec("MISC", 0x801))), new("Patch.esp", Plugin(["Hunt.esp"], Q()))], [("Hunt mod", pex)]);
        var row = r.Of(LostSettings.Emptied).Single();
        Assert.True(row.What.Contains("TheGuest") && row.What.Contains("TheHost"), row.What);
        Assert.Equal(2, row.More.Count, "each role's setting in the details");
    }

    [Test]
    public static void Emptied_on_placed_objects_armour_and_dialogue_lines_is_found()
    {
        var pex = Pex("ThingScript", "ObjectReference", ["Gift"], ("OnActivate", ["Gift"]));
        byte[] V(params byte[][] p) => Vmad(Scr("ThingScript", p));
        var full = Plugin([], Rec("ACTI", 0x801, Edid("Lever")), Rec("REFR", 0x810, V(Obj("Gift", 0x801)), Sub("NAME", U(0x801))),
            Rec("ARMO", 0x811, Edid("Helm"), V(Obj("Gift", 0x801))), Rec("DIAL", 0x812, Edid("AskTopic"), Full("May I ask?")),
            Group(7, 0x812, Rec("INFO", 0x813, V(Obj("Gift", 0x801)))));
        var cut = Plugin(["Things.esp"], Rec("REFR", 0x810, V(), Sub("NAME", U(0x801))), Rec("ARMO", 0x811, Edid("Helm"), V()),
            Rec("DIAL", 0x812, Edid("AskTopic")), Group(7, 0x812, Rec("INFO", 0x813, V())));
        var what = Check([new("Things.esp", full), new("Cut.esp", cut)], [("Things mod", pex)]).Of(LostSettings.Emptied).Select(x => x.What).ToList();
        Assert.Equal(3, what.Count, "three finds");
        Assert.True(what.Any(w => w.Contains("Lever")), "the placed object by its base");
        Assert.True(what.Any(w => w.Contains("armour") && w.Contains("Helm")), "the armour");
        Assert.True(what.Any(w => w.Contains("May I ask?")), "the line by its topic");
    }

    [Test]
    public static void Emptied_a_quest_stage_that_uses_the_setting_is_named()
    {
        var pex = Pex("QF_Hunt", "Quest", ["Gift"], ("Fragment_2", ["Gift"]));
        byte[] Q(params byte[][] props) => Rec("QUST", 0x800, Edid("Hunt"), QuestVmad([Scr("QF_Hunt", props)], [(40, "QF_Hunt", "Fragment_2")]));
        var r = Check([new("Hunt.esp", Plugin([], Q(Obj("Gift", 0x801)), Rec("MISC", 0x801))), new("Patch.esp", Plugin(["Hunt.esp"], Q()))], [("Hunt mod", pex)]);
        Assert.Contains("40", string.Join("|", r.Of(LostSettings.Emptied).Single().More), "stage 40");
    }

    [Test]
    public static void Emptied_a_setting_only_another_script_reads_counts_too()
    {
        var pex = Pex("WeddingScript", "Quest", WeddingProps, ("OnInit", ["Marker"]));
        var other = Pex("GuestScript", "Actor", [], ("OnDeath", ["WeddingScript.Priest"]));
        var r = Check([new("Wedding.esp", Base()), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))],
            [("Wedding mod", pex), ("Wedding mod", other)], users: new() { ["WeddingScript"] = ["GuestScript"] });
        Assert.Equal(1, r.Of(LostSettings.Emptied).Count, "read from outside");
    }

    [Test]
    public static void Emptied_a_number_gone_back_to_the_scripts_own_start_value_counts()
    {
        var pex = Pex("WeddingScript", "Quest", ["Num"], ("OnInit", ["Num"]));
        var r = Check([new("Wedding.esp", Plugin([], Quest(0x800, Int("Num", 9)))), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800)))], [("Wedding mod", pex)]);
        Assert.Contains("9", string.Join("|", r.Of(LostSettings.Emptied).Single().More), "what it was");
        Assert.Contains("takes its own value instead", r.Of(LostSettings.Emptied).Single().Say, "a number is never empty");
        var same = Check([new("Wedding.esp", Plugin([], Quest(0x800, Int("Num", 5)))), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800)))], [("Wedding mod", pex)]);
        Assert.Equal(0, same.Rows.Count, "5 is what the script starts with: nothing is lost");
        var zero = Check([new("Wedding.esp", Plugin([], Quest(0x800, Int("Num", 9)))), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Int("Num", 0))))], [("Wedding mod", pex)]);
        Assert.Equal(0, zero.Rows.Count, "a number set to 0 is set, not emptied");
    }

    // ---------------------------------------------------------------- 1. emptied: not found

    [Test]
    public static void Emptied_only_the_winner_is_judged()
    {
        var r = Check([new("Wedding.esp", Base()), new("Cut.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802)))),
            new("Whole.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802), Obj("Priest", 0x801))))], [("Wedding mod", Wedding())]);
        Assert.Equal(0, r.Rows.Count, "a later plugin fills it again");
    }

    [Test]
    public static void Emptied_nothing_is_said_when_the_script_does_not_need_it()
    {
        LostReport With(byte[] pex, params byte[][] winner) => Check([new("Wedding.esp", Base()),
            new("Patch.esp", Plugin(["Wedding.esp"], winner.Length > 0 ? winner[0] : Quest(0x800, Obj("Marker", 0x802))))], [("Wedding mod", pex)]);
        Assert.Equal(0, With(Wedding(("OnInit", ["Marker"]))).Rows.Count, "no function reads it");
        Assert.Equal(0, With(Wedding(("OnInit", ["=Priest", "Priest"]))).Rows.Count, "the script fills it itself");
        Assert.Equal(0, With(Pex("WeddingScript", "Quest", ["Marker"], ("OnInit", ["Marker"]))).Rows.Count, "the script has no such setting any more");
        Assert.Equal(0, With(Wedding(), Rec("QUST", 0x800, Edid("Wedding"))).Rows.Count, "the script was taken off the record");
        Assert.Equal(0, With(Wedding(), Flagged("QUST", Deleted, 0x800, Vmad(Scr("WeddingScript")))).Rows.Count, "the record is deleted");
        Assert.Equal(1, With(Wedding()).Rows.Count, "and it is found when the script does need it");
    }

    [Test]
    public static void Emptied_a_setting_another_script_fills_in_the_game_is_left_out()
    {
        var other = Pex("StartScript", "Quest", [], ("OnInit", ["=WeddingScript.Priest"]));
        var r = Check([new("Wedding.esp", Base()), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))],
            [("Wedding mod", Wedding()), ("Wedding mod", other)], users: new() { ["WeddingScript"] = ["StartScript"] });
        Assert.Equal(0, r.Rows.Count, "set from outside");
    }

    [Test]
    public static void Emptied_a_stage_function_no_stage_runs_does_not_count()
    {
        var pex = Pex("QF_Hunt", "Quest", ["Gift"], ("Fragment_2", ["Gift"]), ("Fragment_3", []));
        byte[] Q((int, string, string) f, params byte[][] props) => Rec("QUST", 0x800, Edid("Hunt"), QuestVmad([Scr("QF_Hunt", props)], [f]));
        var r = Check([new("Hunt.esp", Plugin([], Q((40, "QF_Hunt", "Fragment_2"), Obj("Gift", 0x801)), Rec("MISC", 0x801))),
            new("Patch.esp", Plugin(["Hunt.esp"], Q((40, "QF_Hunt", "Fragment_3"))))], [("Hunt mod", pex)]);
        Assert.Equal(0, r.Rows.Count, "the patch runs another function at that stage");
    }

    [Test]
    public static void Emptied_a_placed_object_whose_base_fills_the_setting_is_fine()
    {
        var pex = Pex("ThingScript", "ObjectReference", ["Gift"], ("OnActivate", ["Gift"]));
        byte[] V(params byte[][] p) => Vmad(Scr("ThingScript", p));
        var full = Plugin([], Rec("ACTI", 0x801, Edid("Lever"), V(Obj("Gift", 0x801))), Rec("REFR", 0x810, V(Obj("Gift", 0x801)), Sub("NAME", U(0x801))));
        var cut = Plugin(["Things.esp"], Rec("REFR", 0x810, V(), Sub("NAME", U(0x801))));
        Assert.Equal(0, Check([new("Things.esp", full), new("Cut.esp", cut)], [("Things mod", pex)]).Rows.Count, "the base's setting counts");
    }

    [Test]
    public static void Emptied_by_the_unofficial_patch_is_quiet()
    {
        var r = Check([new("Wedding.esp", Base()), new("Unofficial Wedding Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))], [("Wedding mod", Wedding())]);
        var row = r.Of(LostSettings.Emptied).Single();
        Assert.False(row.Look, "a bug fix that takes a setting out");
        Assert.Equal("maybe", row.Meant, "meant");
        Assert.Equal(0, r.Look.GetValueOrDefault(LostSettings.Emptied), "not in the count");
    }

    [Test]
    public static void Emptied_a_value_a_bug_fix_had_taken_out_is_quiet()
    {
        var bare = Quest(0x800, Obj("Marker", 0x802));
        LostReport After(uint back) => Check([new("Wedding.esp", Base()), new("Unofficial Wedding Patch.esp", Plugin(["Wedding.esp"], bare)),
            new("Decor.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802), Obj("Priest", back)))), new("Last.esp", Plugin(["Wedding.esp"], bare))], [("Wedding mod", Wedding())]);
        var row = After(0x801).Of(LostSettings.Emptied).Single();
        Assert.False(row.Look, "the empty setting is the right one");
        Assert.Contains("Unofficial Wedding Patch.esp took the setting out as a bug fix", row.Say, "and why");
        Assert.True(After(0x802).Of(LostSettings.Emptied).Single().Look, "another value than the one the bug fix took out is a new setting");
    }

    [Test]
    public static void Emptied_a_setting_swapped_for_another_one_is_quiet_when_the_script_asks_first()
    {
        LostReport With(string touch, bool swap)
        {
            var pex = Pex("WeddingScript", "Quest", ["Reward", "Amount"], ("OnInit", touch.Length > 0 ? [touch, "Reward", "Amount"] : ["Reward", "Amount"]));
            return Check([new("Wedding.esp", Plugin([], Quest(0x800, Obj("Reward", 0x801)), Rec("MISC", 0x801), Rec("GLOB", 0x802))),
                new("Patch.esp", Plugin(["Wedding.esp"], swap ? Quest(0x800, Obj("Amount", 0x802)) : Quest(0x800)))], [("Wedding mod", pex)]);
        }
        var swapped = With("?Reward", true).Of(LostSettings.Emptied).Single();
        Assert.False(swapped.Look, "swapped, and the script can do without it");
        Assert.Contains("fills other settings", swapped.Say, "and why");
        Assert.True(With("", true).Of(LostSettings.Emptied).Single().Look, "the script does not ask: still a fault");
        var lone = With("?Reward", false).Of(LostSettings.Emptied).Single();
        Assert.True(lone.Look, "nothing in its place");
        Assert.Contains("leaves that part out", lone.Say, "and no stop is claimed");
    }

    [Test]
    public static void Emptied_a_value_the_game_refuses_anyway_is_no_loss()
    {
        (string, byte[])[] scripts = [("Wedding mod", Pex("WeddingScript", "Quest", ["ItsGuest"], ("OnInit", ["ItsGuest"]))),
            ("Wedding mod", Pex("GuestScript", "Quest", [])), ("Wedding mod", Pex("LateGuestScript", "GuestScript", [])), ("Wedding mod", Pex("Quest", "", []))];
        int With(byte[] guest) => Check([new("Wedding.esp", Plugin([], Quest(0x800, Obj("ItsGuest", 0x801)), guest)), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800)))], scripts)
            .Of(LostSettings.Emptied).Count;
        Assert.Equal(0, With(Rec("QUST", 0x801)), "the thing does not carry the script");
        Assert.Equal(1, With(Rec("QUST", 0x801, Vmad(Scr("GuestScript")))), "it does");
        Assert.Equal(1, With(Rec("QUST", 0x801, Vmad(Scr("LateGuestScript")))), "one that extends it");
        Assert.Equal(1, With(Rec("QUST", 0x801, Vmad(Scr("Unreadable")))), "not known: it is not kept back");
    }

    [Test]
    public static void Emptied_the_advice_follows_masters_of_masters_and_the_right_plugin_is_named()
    {
        var bare = Quest(0x800, Obj("Marker", 0x802));
        var r = Check([new("Wedding.esp", Base()), new("Off.esp", Plugin(["Wedding.esp"], Rec("QUST", 0x800, Edid("Wedding")))),
            new("Last.esp", Plugin(["Wedding.esp"], bare))], [("Wedding mod", Wedding())]);
        Assert.Contains("Last.esp, which loads later", r.Of(LostSettings.Emptied).Single().Say, "Off.esp has no such script at all");

        // the fix fills it; the winner needs the hall, and the hall needs the fix
        var first = Plugin([], bare, Rec("ACTI", 0x802), Rec("NPC_", 0x801));
        var fix = Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802), Obj("Priest", 0x801)));
        LostReport Order(string[] hall) => Check([new("Wedding.esp", first), new("Fix.esp", fix), new("Hall.esp", Plugin(hall)),
            new("Third.esp", Plugin(["Wedding.esp", "Hall.esp"], bare))], [("Wedding mod", Wedding())]);
        Assert.Contains("Moving plugins does not help", Order(["Wedding.esp", "Fix.esp"]).Of(LostSettings.Emptied).Single().Todo, "through the hall");
        Assert.Contains("Loading Fix.esp directly after Third.esp", Order(["Wedding.esp"]).Of(LostSettings.Emptied).Single().Todo, "nothing holds the order");
    }

    [Test]
    public static void Emptied_when_the_winner_carries_the_loss_on_both_mods_are_named()
    {
        // a newer Cut mod changes nothing as long as Last.esp has its own empty copy
        var bare = Quest(0x800, Obj("Marker", 0x802));
        var row = Check([new("Wedding.esp", Base()), new("Cut.esp", Plugin(["Wedding.esp"], bare), Mod: "Cut mod"), new("Last.esp", Plugin(["Wedding.esp"], bare), Mod: "Last mod")],
            [("Wedding mod", Wedding())]).Of(LostSettings.Emptied).Single();
        Assert.Contains("Look for a newer version of Cut mod and of Last mod. If there is none, tell their authors", row.Todo, "both have to change");
    }

    [Test]
    public static void Emptied_a_setting_filled_through_a_script_that_extends_this_one_is_left_out()
    {
        // the quest carries BigWeddingScript; another script knows it by that name only and fills what WeddingScript declares
        byte[] Q(params byte[][] props) => Rec("QUST", 0x800, Edid("Wedding"), Vmad(Scr("BigWeddingScript", props)));
        int With(byte[] parent, string touch) => Check([new("Wedding.esp", Plugin([], Q(Obj("Priest", 0x801)), Rec("NPC_", 0x801))), new("Patch.esp", Plugin(["Wedding.esp"], Q()))],
            [("Wedding mod", parent), ("Wedding mod", Pex("BigWeddingScript", "WeddingScript", [])), ("Wedding mod", Pex("StartScript", "Quest", [], ("OnInit", [touch])))],
            users: new() { ["BigWeddingScript"] = ["StartScript"] }).Of(LostSettings.Emptied).Count;
        Assert.Equal(0, With(Wedding(), "=BigWeddingScript.Priest"), "set from outside, through the longer script");
        Assert.Equal(1, With(Wedding(("OnInit", ["Marker"])), "BigWeddingScript.Priest"), "read from outside, through the longer script");
        Assert.Equal(0, With(Wedding(("OnInit", ["Marker"])), "BigWeddingScript.Marker"), "nobody reads it");
    }

    [Test]
    public static void Emptied_the_filler_is_not_moved_behind_a_plugin_that_needs_it()
    {
        var bare = Quest(0x800, Obj("Marker", 0x802));
        var first = Plugin([], bare, Rec("ACTI", 0x802), Rec("NPC_", 0x801));
        var fix = Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802), Obj("Priest", 0x801)));
        string Todo(params Made[] between) => Check([new("Wedding.esp", first), new("Fix.esp", fix), .. between, new("Third.esp", Plugin(["Wedding.esp"], bare))], [("Wedding mod", Wedding())])
            .Of(LostSettings.Emptied).Single().Todo;
        var held = Todo(new Made("Addon.esp", Plugin(["Fix.esp"])));
        Assert.False(held.Contains("Loading Fix.esp"), "Addon.esp would load before its master: " + held);
        Assert.Contains("Addon.esp needs Fix.esp", held, "and why");
        Assert.Contains("Far.esp needs Fix.esp", Todo(new Made("Hall.esp", Plugin([])), new Made("Far.esp", Plugin(["Hall.esp", "Fix.esp"]))), "not only the next one");
        Assert.Contains("directly after Third.esp", Todo(new Made("Hall.esp", Plugin(["Wedding.esp"]))), "nothing in between needs it");
    }

    [Test]
    public static void Emptied_what_a_save_keeps_is_said()
    {
        string Todo(byte[] full, byte[] cut, byte[] pex) => Check([new("Things.esp", Plugin([], full, Rec("MISC", 0x801))), new("Cut.esp", Plugin(["Things.esp"], cut))], [("Things mod", pex)])
            .Of(LostSettings.Emptied).Single().Todo;
        var quest = Todo(Quest(0x800, Obj("Priest", 0x801)), Quest(0x800), Wedding());
        Assert.Contains("only a new game is sure", quest, "a quest");
        byte[] Lever(params byte[][] p) => Rec("ACTI", 0x810, Edid("Lever"), Vmad(Scr("LeverScript", p)));
        Assert.Contains("only a new game is sure", Todo(Lever(Obj("Gift", 0x801)), Lever(), Pex("LeverScript", "ObjectReference", ["Gift"], ("OnActivate", ["Gift"]))), "an object");
        byte[] Info(params byte[][] p) => Rec("INFO", 0x810, Vmad(Scr("TIF_1", p)));
        Assert.False(Todo(Info(Obj("Gift", 0x801)), Info(), Pex("TIF_1", "TopicInfo", ["Gift"], ("Fragment_0", ["Gift"]))).Contains("new game"), "a line's script is not claimed to stay in a save");
    }

    [Test]
    public static void Emptied_when_it_may_be_on_purpose_the_page_comes_before_the_patch()
    {
        var unknown = Check([new("Wedding.esp", Base()), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))], [("Wedding mod", Wedding())]).Of(LostSettings.Emptied).Single();
        Assert.Equal("unknown", unknown.Meant, "not known");
        Assert.True(unknown.Todo.StartsWith("This may be on purpose", StringComparison.Ordinal), unknown.Todo);
    }

    [Test]
    public static void Emptied_a_master_file_noted_after_a_normal_plugin_still_loads_first()
    {
        // loadorder.txt has the master-flagged Patch.esp last; the game loads every master file first, so Whole.esp wins
        var bare = Quest(0x800, Obj("Marker", 0x802));
        byte[] Master(params byte[][] records) => Versioned(1.71f, 1, ["Wedding.esp"], records);
        var wedding = Versioned(1.71f, 1, [], Quest(0x800, Obj("Priest", 0x801), Obj("Marker", 0x802)), Rec("NPC_", 0x801), Rec("ACTI", 0x802));
        Made whole = new("Whole.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802), Obj("Priest", 0x801))));
        Assert.Equal(0, Check([new("Wedding.esp", wedding), whole, new("Patch.esp", Master(bare))], [("Wedding mod", Wedding())]).Rows.Count, "the normal plugin wins");
        Assert.Equal(1, Check([new("Wedding.esp", wedding), whole, new("Patch.esp", Plugin(["Wedding.esp"], bare))], [("Wedding mod", Wedding())]).Of(LostSettings.Emptied).Count, "without the flag the last one wins");
        Assert.Equal(1, Check([new("Wedding.esp", wedding), whole, new("Patch.esp", Versioned(1.71f, Light, ["Wedding.esp"], bare))], [("Wedding mod", Wedding())]).Of(LostSettings.Emptied).Count, "a light .esp keeps its place");
    }

    [Test]
    public static void Emptied_a_setting_the_script_uses_before_it_fills_it()
    {
        Made[] list = [new("Wedding.esp", Base()), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))];
        int Found(params (string, string[])[] functions) => Check(list, [("Wedding mod", Wedding(functions))]).Of(LostSettings.Emptied).Count;
        Assert.Equal(1, Found(("OnInit", ["!Priest"])), "a use alone is found");
        Assert.Equal(1, Found(("OnInit", ["!Priest", "?Priest", "=Priest"])), "the first use comes before the script looks");
        Assert.Equal(0, Found(("OnInit", ["?Priest", "=Priest", "!Priest"])), "the script fills it first");
        Assert.Equal(0, Found(("OnInit", ["=Priest"]), ("OnDeath", ["!Priest", "=Priest"])), "another function fills it");
        Assert.Equal(0, Found(("OnInit", ["?Marker", "!Priest", "=Priest"])), "the use hangs on a condition");
    }

    [Test]
    public static void Emptied_a_value_that_points_to_nothing_was_empty_before()
    {
        int With(uint priest, params byte[][] more) => Check([new("Wedding.esp", Plugin([], [Quest(0x800, Obj("Priest", priest), Obj("Marker", 0x802)), Rec("ACTI", 0x802), .. more])),
            new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))], [("Wedding mod", Wedding())]).Of(LostSettings.Emptied).Count;
        Assert.Equal(0, With(0x801), "no plugin has the record: the game had nothing there either");
        Assert.Equal(1, With(0x801, Rec("STAT", 0x801)), "a record of any kind");
        Assert.Equal(1, With(0x014), "numbers below 800 can be the game's own, such as the player");
    }

    [Test]
    public static void Emptied_a_normal_plugin_that_a_master_file_needs_loads_before_it()
    {
        var master = Versioned(1.71f, 1, ["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802)));
        // with a log: a check without one says that it could not look for the settings the game refused
        var r = Check([new("Wedding.esp", Base()), new("Patch.esp", master)], [("Wedding mod", Wedding())], log: "[12/24/2026 - 04:53:06PM] Papyrus log opened (PC-64)\n");
        Assert.Equal(1, r.Of(LostSettings.Emptied).Count, "the game takes Wedding.esp forward with it");
        Assert.Equal(0, r.NotChecked.Count, "nothing is missing: " + string.Join(" | ", r.NotChecked));
    }

    [Test]
    public static void Emptied_a_setting_only_handed_on_before_the_script_fills_it()
    {
        Made[] list = [new("Wedding.esp", Base()), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))];
        int Found(params (string, string[])[] functions) => Check(list, [("Wedding mod", Wedding(functions))]).Of(LostSettings.Emptied).Count;
        Assert.Equal(1, Found(("OnInit", [">Priest", "=Priest"])), "counted on somebody with nothing in hand");
        Assert.Equal(0, Found(("OnInit", ["~Priest", "=Priest"])), "only written to the log");
        Assert.Equal(0, Found(("OnInit", ["<Priest", "=Priest"])), "its own function may know what to do with nothing");
        // the same function in two states: each is looked at for itself, whichever comes first
        Assert.Equal(0, Found(("A/OnUpdate", ["!Priest", "=Priest"]), ("B/OnUpdate", ["=Priest", "!Priest"])), "the second state fills it");
        Assert.Equal(0, Found(("B/OnUpdate", ["=Priest", "!Priest"]), ("A/OnUpdate", ["!Priest", "=Priest"])), "the first state fills it");
    }

    [Test]
    public static void Emptied_a_list_is_not_filled_by_setting_one_element()
    {
        int Found(params string[] touches) => Check([new("Wedding.esp", Plugin([], Quest(0x800, Objs("Guests", 0x801)), Rec("NPC_", 0x801))), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800)))],
            [("Wedding mod", Pex("WeddingScript", "Quest", ["Guests"], ("OnInit", touches)))]).Of(LostSettings.Emptied).Count;
        Assert.Equal(1, Found("[Guests", "Guests"), "an empty list has no place for it");
        Assert.Equal(0, Found("=Guests", "[Guests", "Guests"), "the script makes the list first");
    }

    [Test]
    public static void Emptied_a_record_put_under_another_plugins_number_is_there()
    {
        var wedding = Plugin([], Quest(0x800, Obj("Priest", 0x901), Obj("Marker", 0x802)), Rec("ACTI", 0x802));
        int With(params Made[] first) => Check([.. first, new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))], [("Wedding mod", Wedding())]).Of(LostSettings.Emptied).Count;
        Assert.Equal(0, With(new Made("Wedding.esp", wedding)), "nobody has it");
        Assert.Equal(1, With(new("Wedding.esp", wedding), new("Inject.esp", Plugin(["Wedding.esp"], Rec("MISC", 0x901, Edid("Ring"))))), "another plugin brings it");
        Assert.Equal(1, With(new("Wedding.esp", wedding), new("Inject.esp", [.. Plugin(["Wedding.esp"], Rec("MISC", 0x902)), .. Group(0, 0x4353494D, Rec("MISC", 0x901))[..^8]])), "a plugin that may bring it breaks off");
        Assert.Equal(1, With(new Made("Wedding.esp", [.. wedding, .. Group(0, 0x4353494D, Rec("MISC", 0x903))[..^8]])), "the file breaks off: the record may be in the rest");
    }

    [Test]
    public static void Emptied_by_a_tools_plugin_has_no_author_to_ask()
    {
        var row = Check([new("Wedding.esp", Base()), new("Synthesis.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802))))], [("Wedding mod", Wedding())]).Of(LostSettings.Emptied).Single();
        Assert.True(row.Todo.StartsWith("A tool made Synthesis.esp. Run that tool again.", StringComparison.Ordinal), row.Todo);
        Assert.False(row.Say.Contains("author", StringComparison.Ordinal), row.Say);
    }

    [Test]
    public static void Emptied_a_master_file_noted_before_the_normal_plugin_it_needs()
    {
        var master = Versioned(1.71f, 1, ["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802)));
        Assert.Equal(1, Check([new("Patch.esp", master), new("Wedding.esp", Base())], [("Wedding mod", Wedding())]).Of(LostSettings.Emptied).Count, "the usual order of loadorder.txt");
    }

    [Test]
    public static void Emptied_a_winner_with_its_own_empty_copy_needs_a_repair_too_when_a_tool_did_it_first()
    {
        var bare = Quest(0x800, Obj("Marker", 0x802));
        var row = Check([new("Wedding.esp", Base()), new("Synthesis.esp", Plugin(["Wedding.esp"], bare)), new("Last.esp", Plugin(["Wedding.esp"], bare), Mod: "Last mod")],
            [("Wedding mod", Wedding())]).Of(LostSettings.Emptied).Single();
        Assert.Contains("Last.esp has its own empty copy", row.Todo, "running the tool again is not enough");
        Assert.Equal(row.Say.TrimEnd(), row.Say, "no space at the end");
    }

    [Test]
    public static void Emptied_good_reasons_are_told_from_faults()
    {
        List<LostRow> With(byte[] pex, byte[] full, byte[] cut) => Check([new("Wedding.esp", Plugin([], full, Rec("NPC_", 0x801), Rec("NPC_", 0x802))),
            new("Patch.esp", Plugin(["Wedding.esp"], cut))], [("Wedding mod", pex)]).Of(LostSettings.Emptied);
        // renamed: the winner's script knows the new name only
        Assert.Equal(0, With(Pex("WeddingScript", "Quest", ["Cleric"], ("OnInit", ["Cleric"])), Quest(0x800, Obj("Priest", 0x801)), Quest(0x800, Obj("Cleric", 0x801))).Count, "renamed");
        // a list the script only asks for: shown, but no stop is claimed
        var asked = With(Pex("WeddingScript", "Quest", ["Guests"], ("OnInit", ["?Guests", "Guests"])), Quest(0x800, Objs("Guests", 0x801)), Quest(0x800)).Single();
        Assert.Contains("leaves that part out", asked.Say, "a list it asks for first");
        // filled by a role of the quest: a role is a value
        Assert.Equal(0, With(Wedding(), Quest(0x800, Obj("Priest", 0x801)), Quest(0x800, Obj("Priest", 0x800, 3))).Count, "a role instead of a person");
        // another script in its place
        Assert.Equal(0, With(Wedding(), Quest(0x800, Obj("Priest", 0x801)), Rec("QUST", 0x800, Vmad(Scr("NewWeddingScript")))).Count, "another script");
    }

    [Test]
    public static void Lost_a_result_file_with_nothing_in_it_is_no_result()
    {
        var dir = Directory.CreateTempSubdirectory("concord-lost-").FullName;
        try
        {
            foreach (var text in new[] { "{}", "{\"format\":\"" + LostSettings.FormatName + "\"}" })
            {
                File.WriteAllText(LostSettings.FileFor(dir), text);
                Assert.True(LostSettings.Load(dir) == null, "nothing to read in: " + text);
            }
        }
        finally { Fence.Recycle(Path.GetTempPath(), dir); }
    }

    // ---------------------------------------------------------------- 2. a patch older than the mod it copies from

    private static readonly DateTime Early = new(2026, 12, 15, 10, 31, 0), Later = new(2026, 12, 15, 19, 34, 0), Archive = new(2026, 11, 2, 8, 0, 0);

    private static byte[] Staged(uint fid, params int[] stages) =>
        Rec("QUST", fid, [Edid("Wedding"), Full("A Winter Wedding"), .. stages.Select(s => Sub("INDX", U((uint)s)))]);

    [Test]
    public static void Oldpatch_made_here_before_the_mod_was_installed_again_is_found()
    {
        var r = Check([new("Wedding.esp", Plugin([], Staged(0x800, 10, 20, 30)), Archive, Later), new("My Patch.esp", Plugin(["Wedding.esp"], Staged(0x800, 10, 20)), Early, Early)]);
        var row = r.Of(LostSettings.OldPatch).Single();
        Assert.Equal("My Patch.esp", row.Plugin, "the patch");
        Assert.Equal("Wedding.esp", row.Other, "the mod");
        Assert.Contains("30", string.Join("|", row.More), "the stage it lacks");
        Assert.Contains("may", row.Say, "carefully worded");
    }

    [Test]
    public static void Oldpatch_downloaded_and_older_than_the_mods_file_is_found()
    {
        var npc = (uint fid, uint[] spells) => Rec("NPC_", fid, [Edid("Bride"), .. spells.Select(s => Sub("SPLO", U(s)))]);
        var r = Check([new("Wedding.esp", Plugin([], npc(0x800, [0x801, 0x802]), Rec("SPEL", 0x801), Rec("SPEL", 0x802)), Archive, Later),
            new("Patch.esp", Plugin(["Wedding.esp"], npc(0x800, [0x801])), Archive.AddDays(-90), Later)]);
        Assert.Equal(1, r.Of(LostSettings.OldPatch).Count, "a spell the patch does not know");
    }

    [Test]
    public static void Oldpatch_nothing_is_said_when_newer_or_when_nothing_is_missing()
    {
        Made mod = new("Wedding.esp", Plugin([], Staged(0x800, 10, 20, 30)), Archive, Early);
        Assert.Equal(0, Check([mod, new("Patch.esp", Plugin(["Wedding.esp"], Staged(0x800, 10, 20)), Later, Later)]).Rows.Count, "made after the mod was installed");
        Assert.Equal(0, Check([mod with { Installed = Later }, new("Patch.esp", Plugin(["Wedding.esp"], Staged(0x800, 10, 20, 30, 40)), Early, Early)]).Rows.Count, "old, but nothing is missing");
        Assert.Equal(0, Check([mod with { Installed = Later }, new("Patch.esp", Plugin(["Wedding.esp"], Staged(0x800, 10)), Early, Early),
            new("Whole.esp", Plugin(["Wedding.esp"], Staged(0x800, 10, 20, 30)), Later, Later)]).Rows.Count, "a later plugin wins the record");
        Assert.Equal(0, Check([mod with { Installed = Later }, new("Patch.esp", Plugin(["Wedding.esp"], Staged(0x800, 10)), Early, Early, "Wedding mod")]).Rows.Count, "both files of one mod");
        Assert.Equal(0, Check([mod with { Written = Later, Installed = Early }, new("Patch.esp", Plugin(["Wedding.esp"], Staged(0x800, 10)), Archive, Early)]).Rows.Count,
            "the mod's plugin was saved on this PC, so its date says nothing about its version");
    }

    // ---------------------------------------------------------------- 3. two mods with one script name

    private static byte[] Line(uint fid) => Rec("INFO", fid, Vmad(Scr("TIF__04121C09")));

    [Test]
    public static void Samename_two_mods_with_their_own_line_and_different_scripts_is_found()
    {
        var a = Pex("TIF__04121C09", "TopicInfo", ["Gift"], ("Fragment_0", ["Gift"]));
        var b = Pex("TIF__04121C09", "TopicInfo", ["Coin"], ("Fragment_0", ["Coin"]));
        var r = Check([new("First.esp", Plugin([], Line(0x121C09))), new("Second.esp", Plugin([], Line(0x121C09)))], [("First mod", a), ("Second mod", b)]);
        var row = r.Of(LostSettings.SameName).Single();
        Assert.True(row.Look, "certain");
        Assert.Equal("Second mod", row.Mod, "whose file wins");
        Assert.Equal("First.esp", row.Other, "whose line runs the wrong one");
    }

    [Test]
    public static void Samename_one_row_per_pair_of_mods()
    {
        byte[][] lines = [Line(0x121C09), Rec("INFO", 0x121C10, Vmad(Scr("TIF__04121C10")))];
        byte[] Of(string name, string gift) => Pex(name, "TopicInfo", [gift], ("Fragment_0", [gift]));
        var r = Check([new("First.esp", Plugin([], lines)), new("Second.esp", Plugin([], lines))],
            [("First mod", Of("TIF__04121C09", "Gift")), ("Second mod", Of("TIF__04121C09", "Coin")), ("First mod", Of("TIF__04121C10", "Gift")), ("Second mod", Of("TIF__04121C10", "Coin"))]);
        var row = r.Of(LostSettings.SameName).Single();
        Assert.True(row.What.EndsWith("and 1 more", StringComparison.Ordinal), row.What);
        Assert.True(row.More.Any(m => m.Contains("TIF__04121C10", StringComparison.OrdinalIgnoreCase)), "the second script is named");
    }

    [Test]
    public static void Samename_equal_files_patches_and_the_owners_own_win_are_fine()
    {
        var a = Pex("TIF__04121C09", "TopicInfo", ["Gift"], ("Fragment_0", ["Gift"]));
        var b = Pex("TIF__04121C09", "TopicInfo", ["Coin"], ("Fragment_0", ["Coin"]));
        Made first = new("First.esp", Plugin([], Line(0x121C09))), second = new("Second.esp", Plugin([], Line(0x121C09)));
        Assert.Equal(0, Check([first, second], [("First mod", a), ("Second mod", a)]).Rows.Count, "the same content");
        var patch = new Made("Patch.esp", Plugin(["First.esp"], Line(0x121C09)));
        Assert.Equal(0, Check([first, patch], [("First mod", a), ("Patch mod", b)]).Rows.Count(x => x.Look), "a patch of that mod");
        Assert.Equal(0, Check([first], [("Other mod", b), ("First mod", a)]).Rows.Count, "the owner's file wins");
        Assert.Equal(0, Check([first], [("First mod", a), ("Script fix", b)]).Rows.Count(x => x.Look), "a mod of scripts alone replaces it on purpose, as far as is known");
    }

    [Test]
    public static void Fingerprint_ignores_when_a_script_was_compiled_and_sees_its_code()
    {
        var a = Pex("S", "Quest", ["Gift"], ("OnInit", ["Gift"]));
        var later = (byte[])a.Clone();
        later[8] = 0x42;   // the time stamp
        Assert.Equal(Concord.Core.Formats.Pex.Fingerprint(a), Concord.Core.Formats.Pex.Fingerprint(later), "compiled later");
        Assert.True(Concord.Core.Formats.Pex.Fingerprint(a) != Concord.Core.Formats.Pex.Fingerprint(Pex("S", "Quest", ["Gift"], ("OnInit", ["=Gift"]))), "other code");
        // seen in a real list: the same follower script compiled twice, with its settings and functions listed in another order
        Assert.Equal(Concord.Core.Formats.Pex.Fingerprint(Pex("S", "Quest", ["Gift", "Coin"], ("A", ["Gift"]), ("B", ["Coin"]))),
            Concord.Core.Formats.Pex.Fingerprint(Pex("S", "Quest", ["Coin", "Gift"], ("B", ["Coin"]), ("A", ["Gift"]))), "another order");
    }

    // ---------------------------------------------------------------- 4. plugin version 1.70 with low record numbers

    [Test]
    public static void Header_170_with_low_numbers_of_a_171_master_is_found()
    {
        var master = Versioned(1.71f, Light, [], Rec("STAT", 0x001, Edid("Fence")), Rec("STAT", 0x7FF), Rec("STAT", 0x800));
        var r = Check([new("Fences.esp", master), new("Patch.esp", Versioned(1.70f, 0, ["Fences.esp"], Rec("STAT", 0x001), Rec("STAT", 0x7FF), Rec("STAT", 0x800)))]);
        var row = r.Of(LostSettings.Header).Single();
        Assert.Equal("Patch.esp", row.Plugin, "the patch");
        Assert.Equal("Fences.esp", row.Other, "the master");
        Assert.Contains("2 records", row.Say, "two of the three");
        Assert.Contains("1.71", row.Todo, "what to set");
    }

    [Test]
    public static void Header_other_versions_and_numbers_are_fine()
    {
        var master = Versioned(1.71f, Light, [], Rec("STAT", 0x001), Rec("STAT", 0x800));
        byte[] Patch(float v, uint id) => Versioned(v, 0, ["Fences.esp"], Rec("STAT", id));
        Assert.Equal(0, Check([new("Fences.esp", master), new("Patch.esp", Patch(1.71f, 0x001))]).Rows.Count, "1.71 may");
        Assert.Equal(0, Check([new("Fences.esp", master), new("Patch.esp", Patch(1.70f, 0x800))]).Rows.Count, "800 and up is fine in 1.70");
        var game = Versioned(1.71f, 0, [], Rec("STAT", 0x007));
        Assert.Equal(0, Check([new("Skyrim.esm", game), new("Patch.esp", Versioned(1.70f, 0, ["Skyrim.esm"], Rec("STAT", 0x007)))]).Rows.Count, "the game's own low numbers");
    }

    // ---------------------------------------------------------------- 5. "is not the right type" from the Papyrus log

    private static string LogLine(string id) => "[12/24/2026 - 04:53:06PM] Papyrus log opened (PC-64)\n" +
        $"[12/24/2026 - 04:53:07PM] error: Property Priest on script WeddingScript attached to Wedding (00000800) cannot be bound because AltarMarker ({id}) is not the right type\n";

    [Test]
    public static void Wrongtype_from_the_log_names_the_plugin_that_set_it()
    {
        Made[] list = [new("Wedding.esp", Base()), new("Patch.esp", Plugin(["Wedding.esp"], Quest(0x800, Obj("Marker", 0x802), Obj("Priest", 0x802))))];
        var row = Check(list, [("Wedding mod", Wedding())], LogLine("00000802")).Of(LostSettings.WrongType).Single();
        Assert.Equal("Patch.esp", row.Plugin, "the plugin whose value the game refused");
        Assert.Contains("A Winter Wedding", row.What, "the quest");
        Assert.Contains("AltarMarker", string.Join("|", row.More), "what is in the setting");
        Assert.Contains("fits the version of Wedding.esp mod".Replace(".esp", ""), row.Todo, "the other mod's version counts");
    }

    [Test]
    public static void Wrongtype_in_one_mod_or_outside_any_mod_folder_reads_well()
    {
        var wrong = Plugin([], Quest(0x800, Obj("Marker", 0x802), Obj("Priest", 0x802)), Rec("STAT", 0x802, Edid("AltarMarker")));
        foreach (var mod in new[] { "Wedding mod", VirtualData.GameLayer, VirtualData.OverwriteLayer })
        {
            var row = Check([new("Wedding.esp", wrong, Mod: mod)], [("Wedding mod", Wedding())], LogLine("00000802")).Of(LostSettings.WrongType).Single();
            Assert.False(row.Todo.Contains("fits the version"), "one mod has no second version to fit: " + row.Todo);
            Assert.False((row.Say + row.Todo + row.Mod + row.OtherMod).Contains('<'), "no layer name as a mod: " + row.Todo);
        }
    }

    [Test]
    public static void Wrongtype_a_log_from_before_a_repair_and_a_list_without_log_say_nothing()
    {
        Made[] fixedNow = [new("Wedding.esp", Base())];
        Assert.Equal(0, Check(fixedNow, [("Wedding mod", Wedding())], LogLine("00000802")).Rows.Count, "today the setting holds something else");
        Assert.Equal(0, Check(fixedNow, [("Wedding mod", Wedding())]).Rows.Count, "no log");
        Assert.Equal(0, Check(fixedNow, [("Wedding mod", Wedding())], LogLine("7F000802")).Rows.Count, "a plugin that is not in the list");
    }
}
