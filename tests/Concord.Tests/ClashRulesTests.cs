using System.Text;
using Concord.Core.Clash;
using Concord.Core.Formats;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Tests;

/// <summary>A small made-up load order in memory for the record clash tests: plugins with masters, and record bodies.
/// An object is named by the plugin that made it and its number, and gets the right master number in every plugin.</summary>
internal sealed class ClashLab : IClashSource
{
    private readonly List<ClashPlugin> _plugins = [];
    private readonly Dictionary<ulong, List<ClashLink>> _chains = [];
    private readonly Dictionary<(int, ulong), EspRecord> _records = [];
    public Dictionary<(int, uint), string> Texts { get; } = [];
    public Dictionary<ulong, string> Names { get; } = [];
    public List<ClashProblem> Problems { get; } = [];

    public IReadOnlyList<ClashPlugin> Plugins => _plugins;
    public IReadOnlyCollection<ClashProblem> NotChecked => Problems;
    public IEnumerable<ClashChain> Chains => _chains.Select(c => new ClashChain(c.Key, [.. c.Value]));

    /// <summary>A plugin at the end of the order, in a mod of the same name unless one is given.</summary>
    public int Add(string name, string[] masters, string? mod = null, bool localized = false)
    {
        var at = _plugins.Count;
        _plugins.Add(new ClashPlugin(at, name, mod ?? Path.GetFileNameWithoutExtension(name), "", false, localized, masters,
            [.. masters.Select(m => _plugins.FindIndex(p => p.Name == m))], 0, "", 0, true));
        return at;
    }

    /// <summary>The number of an object as it is written in a plugin.</summary>
    public uint Fid(int plugin, int maker, uint number)
    {
        var at = Array.IndexOf(_plugins[plugin].MasterIndexes, maker);
        if (at < 0 && maker != plugin) throw new ArgumentException($"{_plugins[maker].Name} is no master of {_plugins[plugin].Name}");
        return (uint)(at < 0 ? _plugins[plugin].Masters.Length : at) << 24 | number;
    }

    public ulong Put(int plugin, int maker, uint number, string type, uint flags, params byte[][] subs)
    {
        var key = XfixLoadOrder.Key(maker, number);
        var fid = Fid(plugin, maker, number);
        var sig = EspRecords.Sig(type);
        _records[(plugin, key)] = new EspRecord { Sig = sig, Flags = flags, FormId = fid, Body = [.. subs.SelectMany(s => s)] };
        if (!_chains.TryGetValue(key, out var chain)) _chains[key] = chain = [];
        chain.Add(new ClashLink(plugin, new ClashHead(fid, sig, flags, 0, 0, 0, 0, 0)));
        return key;
    }

    public ClashChain Chain(ulong key) => new(key, [.. _chains[key]]);

    public ulong Resolve(int plugin, uint raw)
    {
        var p = _plugins[plugin];
        var high = (int)(raw >> 24);
        if (raw == 0) return XfixLoadOrder.None;
        var maker = high < p.Masters.Length ? p.MasterIndexes[high] : plugin;
        return maker < 0 ? XfixLoadOrder.None : XfixLoadOrder.Key(maker, raw);
    }

    public string? Name(ulong key) => Names.GetValueOrDefault(key);
    public string Id(ulong key) => $"{key & 0xFFFFFF:X6}:{_plugins[(int)(key >> 32)].Name}";
    public string FormId(ulong key) => $"{key >> 32:X2}{key & 0xFFFFFF:X6}";
    public EspRecord? Read(ClashLink link) => _records.GetValueOrDefault((link.Plugin, Resolve(link.Plugin, link.Head.FormId)));
    public ClashLink? Find(ulong key) => All(key) is { Length: > 0 } all ? all[^1] : null;
    public ClashLink[] All(ulong key) => _chains.TryGetValue(key, out var chain) ? [.. chain] : [];
    public IEnumerable<ClashLink> OfType(int plugin, string type) =>
        _chains.Values.SelectMany(c => c).Where(l => l.Plugin == plugin && l.Head.Sig == EspRecords.Sig(type));
    public string? Text(int plugin, uint stringId) => stringId == 0 ? "" : Texts.GetValueOrDefault((plugin, stringId));

    // ---------------------------------------------------------------- bytes

    public static byte[] Sub(string sig, params byte[] d) => [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((ushort)d.Length), .. d];
    public static byte[] Text(string sig, string s) => Sub(sig, [.. Encoding.Latin1.GetBytes(s), 0]);
    public static byte[] Num(string sig, params uint[] words) => Sub(sig, [.. words.SelectMany(BitConverter.GetBytes)]);
    public static byte[] Dec(string sig, params float[] words) => Sub(sig, [.. words.SelectMany(BitConverter.GetBytes)]);

    private static byte[] Str(string s) => [.. BitConverter.GetBytes((ushort)s.Length), .. Encoding.ASCII.GetBytes(s)];

    /// <summary>Script data, version 5, object format 2; each script is made by <see cref="Script"/>.</summary>
    public static byte[] Vmad(byte[] after, params byte[][] scripts) =>
        Sub("VMAD", [5, 0, 2, 0, .. BitConverter.GetBytes((ushort)scripts.Length), .. scripts.SelectMany(s => s), .. after]);

    public static byte[] Script(string name, byte status, params byte[][] properties) =>
        [.. Str(name), status, .. BitConverter.GetBytes((ushort)properties.Length), .. properties.SelectMany(p => p)];

    public static byte[] Object(string name, uint fid, byte status = 1, ushort unused = 0) =>
        [.. Str(name), 1, status, .. BitConverter.GetBytes(unused), 0xFF, 0xFF, .. BitConverter.GetBytes(fid)];

    public static byte[] Whole(string name, int value, byte status = 1) => [.. Str(name), 3, status, .. BitConverter.GetBytes(value)];
}

/// <summary>Record clashes: the field comparison (which bytes mean something).</summary>
public static class ClashFieldsTests
{
    private const string Sky = "Skyrim.esm";

    /// <summary>Skyrim, A (master Skyrim), B (masters Update and Skyrim, so Skyrim's objects have another number in B).</summary>
    private static ClashLab Lab(bool localized = false)
    {
        var lab = new ClashLab();
        lab.Add(Sky, []);
        lab.Add("Update.esm", [Sky]);
        lab.Add("A.esp", [Sky], localized: localized);
        lab.Add("B.esp", ["Update.esm", Sky]);
        return lab;
    }

    private const int A = 2, B = 3;

    private static ClashVersion Version(ClashLab lab, int plugin, string type, byte[][] subs, uint flags = 0) =>
        new ClashFields(lab).Read(plugin, EspRecords.Sig(type), flags, [.. subs.SelectMany(s => s)]);

    /// <summary>Is one field of a record the same in A and in B?</summary>
    private static bool Same(ClashLab lab, string type, string field, byte[][] a, byte[][] b) =>
        new ClashFields(lab).SameField(Version(lab, A, type, a), Version(lab, B, type, b), field);

    private static bool Same(string type, string field, byte[] a, byte[] b) => Same(Lab(), type, field, [a], [b]);

    /// <summary>Two values of size bytes that differ only at the given places are the same, and differ when the byte at
    /// real is changed.</summary>
    private static void Unused(string type, string field, int size, int[] unused, int real)
    {
        byte[] a = new byte[size], b = new byte[size], c = new byte[size];
        foreach (var i in unused) b[i] = 0xCD;
        c[real] = 0x41;
        Assert.True(Same(type, field, ClashLab.Sub(field, a), ClashLab.Sub(field, b)), $"{type} {field}: unused bytes are not compared");
        Assert.False(Same(type, field, ClashLab.Sub(field, a), ClashLab.Sub(field, c)), $"{type} {field}: byte {real} is compared");
    }

    // ---- unused bytes (prototype v3, v4, v5b)

    [Test]
    public static void UnusedBytesAreNotCompared()
    {
        Unused("PERK", "CTDA", 32, [1, 2, 3, 10, 11], 0);
        Unused("WEAP", "CRDT", 24, [2, 3, 9, 15, 20, 23], 8);
        Unused("REFR", "XESP", 8, [5, 6, 7], 4);
        Unused("LAND", "VTXT", 16, [2, 3, 10, 11], 8);
        Unused("LAND", "ATXT", 8, [5], 4);
        Unused("LAND", "BTXT", 8, [5], 4);
        Unused("LAND", "VHGT", 1096, [1093, 1094, 1095], 1092);
        Unused("NPC_", "DNAM", 52, [42, 43, 49, 51], 48);
        Unused("NPC_", "AIDT", 20, [7], 6);
        Unused("REFR", "XLOC", 20, [1, 3, 9, 11], 8);
        Unused("LVLI", "LVLO", 12, [2, 3, 10, 11], 0);
        Unused("NPC_", "SNAM", 8, [5, 6, 7], 4);
        Unused("NPC_", "PRKR", 8, [5, 6, 7], 4);
        Unused("PACK", "PSDT", 12, [5, 6, 7], 3);
        Unused("PACK", "PKDT", 12, [7, 10, 11], 4);
    }

    [Test]
    public static void PackageInterruptBitWithoutMeaningIsNotCompared()
    {
        byte[] a = new byte[12], b = new byte[12], c = new byte[12];
        b[9] = 1;
        c[9] = 2;
        Assert.True(Same("PACK", "PKDT", ClashLab.Sub("PKDT", a), ClashLab.Sub("PKDT", b)), "bit 0 of byte 9 has no known meaning");
        Assert.False(Same("PACK", "PKDT", ClashLab.Sub("PKDT", a), ClashLab.Sub("PKDT", c)), "the bit next to it counts");
    }

    [Test]
    public static void FlagsAreNotShownAsARecord()
    {
        var lab = Lab();
        byte[] package = new byte[12], spell = new byte[36];
        package[8] = package[9] = 0xFE;   // interrupt flags, the number of 00FEFE:Skyrim.esm
        spell[5] = 0x10;
        spell[33] = 0x10;                 // the perk of a spell is a record
        var f = new ClashFields(lab);
        Assert.Equal("65278", f.ShowWord(Version(lab, A, "PACK", [ClashLab.Sub("PKDT", package)]), "PKDT", 8), "interrupt flags");
        Assert.Equal("4096", f.ShowWord(Version(lab, A, "SPEL", [ClashLab.Sub("SPIT", spell)]), "SPIT", 4), "spell flags");
        Assert.Equal("001000:Skyrim.esm", f.ShowWord(Version(lab, A, "SPEL", [ClashLab.Sub("SPIT", spell)]), "SPIT", 32), "the perk of a spell");
    }

    // ---- numbers

    [Test]
    public static void MinusZeroAndRoundingAreTheSame()
    {
        Assert.True(Same("REFR", "XSCL", ClashLab.Dec("XSCL", 0f), ClashLab.Dec("XSCL", -0f)), "0 and -0");
        Assert.True(Same("REFR", "DATA", ClashLab.Dec("DATA", 1000f, 2, 3, 0, 0, 0), ClashLab.Dec("DATA", 1000.05f, 2, 3, -0f, 0, 0)), "a rounding difference");
        Assert.False(Same("REFR", "DATA", ClashLab.Dec("DATA", 1000f, 2, 3, 0, 0, 0), ClashLab.Dec("DATA", 1001f, 2, 3, 0, 0, 0)), "one unit is a move");
    }

    [Test]
    public static void ADifferenceIsFoundByItsWord()
    {
        var lab = Lab();
        var f = new ClashFields(lab);
        var a = Version(lab, A, "NPC_", [ClashLab.Num("ACBS", 1, 2, 3, 4, 5, 6)]);
        var b = Version(lab, B, "NPC_", [ClashLab.Num("ACBS", 1, 9, 3, 4, 8, 6)]);
        Assert.Equal("4,16", string.Join(",", f.Diff(A, a["ACBS"][0], B, b["ACBS"][0])), "words 1 and 4 differ");
    }

    // ---- FormIDs

    [Test]
    public static void AFormIdIsComparedByTheRecordItNames()
    {
        var lab = Lab();
        uint a = lab.Fid(A, 0, 0x1234), b = lab.Fid(B, 0, 0x1234);
        Assert.False(a == b, "the two plugins write it differently");
        Assert.True(Same(lab, "REFR", "NAME", [ClashLab.Num("NAME", a)], [ClashLab.Num("NAME", b)]), "the same object");
        Assert.False(Same(lab, "REFR", "NAME", [ClashLab.Num("NAME", a)], [ClashLab.Num("NAME", a)]), "the same number, another plugin's object");
        // a field nobody described: equal when it can be the same object
        Assert.True(Same(lab, "REFR", "ZZZZ", [ClashLab.Num("ZZZZ", 7, a)], [ClashLab.Num("ZZZZ", 7, b)]), "unknown layout, same object");
        Assert.False(Same(lab, "REFR", "ZZZZ", [ClashLab.Num("ZZZZ", 7, a)], [ClashLab.Num("ZZZZ", 8, b)]), "unknown layout, another number");
    }

    [Test]
    public static void AWaterHeightIsNeverAFormId()
    {
        // 0x01000000 and 0x00000000 plus an object number: as FormIDs of A and B they could be one object
        var lab = Lab();
        byte[][] Cell(uint height) => [ClashLab.Sub("DATA", 2, 0), ClashLab.Num("XCLW", height)];
        Assert.False(Same(lab, "CELL", "XCLW", Cell(lab.Fid(A, 0, 0x1234)), Cell(lab.Fid(B, 0, 0x1234))), "two heights");
    }

    // ---- cells (prototype v4)

    [Test]
    public static void CellGridKeepsOnlyItsFourHiddenGroundBits()
    {
        byte[] Grid(byte b8, byte b9, byte x = 5) => ClashLab.Sub("XCLC", x, 0, 0, 0, 7, 0, 0, 0, b8, b9, 0x12, 0x34);
        Assert.True(Same("CELL", "XCLC", Grid(0x03, 0), Grid(0xF3, 0x99)), "leftover bits and bytes");
        Assert.False(Same("CELL", "XCLC", Grid(0x03, 0), Grid(0x01, 0)), "a hidden quarter of the ground");
        Assert.False(Same("CELL", "XCLC", Grid(0, 0), Grid(0, 0, 6)), "the grid position");
    }

    [Test]
    public static void ADryCellHasNoWaterHeight()
    {
        byte[][] Cell(byte settings, float height) => [ClashLab.Sub("DATA", settings, 0), ClashLab.Dec("XCLW", height)];
        Assert.True(Same(Lab(), "CELL", "XCLW", Cell(1, 5), Cell(1, 900)), "no water: the height means nothing");
        Assert.False(Same(Lab(), "CELL", "XCLW", Cell(2, 5), Cell(2, 900)), "with water it does");
    }

    // ---- text and paths (prototype v3)

    [Test]
    public static void TextIsComparedAsWords()
    {
        var lab = Lab(localized: true);
        lab.Texts[(A, 0x77)] = "Iron Sword";
        byte[] stored = ClashLab.Num("FULL", 0x77);
        Assert.True(Same(lab, "WEAP", "FULL", [stored], [ClashLab.Text("FULL", "Iron sword")]), "string file against plain text, without case");
        Assert.False(Same(lab, "WEAP", "FULL", [stored], [ClashLab.Text("FULL", "Iron Blade")]), "other words");
        Assert.Contains("not found", Version(lab, A, "WEAP", [ClashLab.Num("FULL", 0x78)]).Name, "a missing text says so");
        Assert.True(Same("WEAP", "FULL", ClashLab.Text("FULL", "Café"), ClashLab.Sub("FULL", [.. "Café"u8, 0])), "Windows-1252 against UTF-8");
    }

    [Test]
    public static void PathsAreComparedAsTheGameOpensThem()
    {
        Assert.True(Same("STAT", "MODL", ClashLab.Text("MODL", @"Clutter\Pot.nif"), ClashLab.Text("MODL", "data/clutter/pot.nif")), "slashes, case and data\\");
        Assert.True(Same("WEAP", "MODL", ClashLab.Text("MODL", @"Weapons\Iron.nif"), ClashLab.Text("MODL", @"weapons\iron.nif")), "a weapon's model too");
        Assert.False(Same("STAT", "MODL", ClashLab.Text("MODL", @"Clutter\Pot.nif"), ClashLab.Text("MODL", @"Clutter\Pot01.nif")), "another file");
    }

    // ---- scripts (prototype v3)

    [Test]
    public static void ScriptsAreComparedPropertyByProperty()
    {
        var lab = Lab();
        uint a = lab.Fid(A, 0, 0x1234), b = lab.Fid(B, 0, 0x1234);
        byte[] one = ClashLab.Vmad([], ClashLab.Script("Door", 0, ClashLab.Object("Key", a, 1), ClashLab.Whole("Level", 3, 1)), ClashLab.Script("Lamp", 0));
        byte[] two = ClashLab.Vmad([], ClashLab.Script("lamp", 1), ClashLab.Script("door", 1, ClashLab.Whole("level", 3, 3), ClashLab.Object("key", b, 3, 0xBEEF)));
        Assert.True(Same(lab, "REFR", "VMAD", [one], [two]), "order, case, status bytes, unused bytes and master numbers do not matter");
        byte[] other = ClashLab.Vmad([], ClashLab.Script("Door", 0, ClashLab.Object("Key", b), ClashLab.Whole("Level", 4)), ClashLab.Script("Lamp", 0));
        var f = new ClashFields(lab);
        ClashVersion x = Version(lab, A, "REFR", [one]), y = Version(lab, B, "REFR", [other]);
        Assert.Equal("Door.Level", string.Join(",", f.Minus(A, x["VMAD"], B, y["VMAD"]).Select(i => i.Name)), "only the changed property is named");
        Assert.Contains("Door.Level = 3", f.Show(x, "VMAD"), "and shown with its value");
    }

    [Test]
    public static void TheTwoWaysToStoreAScriptLinkAreTheSame()
    {
        // Skyrim.esm writes FormID, role, unused (format 1); the Creation Kit writes unused, role, FormID (format 2)
        var lab = Lab();
        uint a = lab.Fid(A, 0, 0x1234), b = lab.Fid(B, 0, 0x1234), other = lab.Fid(B, 0, 0x1235);
        static byte[] Words(params uint[] w) => [.. w.SelectMany(BitConverter.GetBytes)];
        static byte[] Name(string s) => [.. BitConverter.GetBytes((ushort)s.Length), .. Encoding.ASCII.GetBytes(s)];
        byte[] Old(short version, uint fid) => ClashLab.Sub("VMAD", [(byte)version, 0, 1, 0, 1, 0, .. Name("Door"), .. version >= 4 ? new byte[] { 0 } : [], 2, 0,
            .. Name("Quest"), 1, .. version >= 4 ? new byte[] { 1 } : [], .. Words(fid, 0xFFFF),
            .. Name("All"), 11, .. version >= 4 ? new byte[] { 1 } : [], .. Words(1, fid, 0xFFFF)]);
        byte[] New(uint fid) => ClashLab.Vmad([], ClashLab.Script("Door", 0, [.. Name("Quest"), 1, 1, .. Words(0xFFFF0000, fid)], [.. Name("All"), 11, 1, .. Words(1, 0xFFFF0000, fid)]));
        Assert.True(Same(lab, "REFR", "VMAD", [Old(4, a)], [New(b)]), "the same link");
        Assert.True(Same(lab, "REFR", "VMAD", [Old(3, a)], [New(b)]), "also from before the edited byte");
        Assert.False(Same(lab, "REFR", "VMAD", [Old(4, a)], [New(other)]), "another link");

        // the scripts of a quest's roles have the same two ways
        byte[] Role(uint fid, bool old, byte level) => [2, 0, 0, 0, 0, 1, 0, .. old ? Words(fid, 7) : Words(7 << 16, fid), 5, 0, (byte)(old ? 1 : 2), 0, 1, 0,
            .. ClashLab.Script("Guard", 0, [.. Name("Quest"), 1, 1, .. old ? Words(fid, 0xFFFF) : Words(0xFFFF0000, fid)], ClashLab.Whole("Level", level))];
        Assert.True(Same(lab, "QUST", "VMAD", [ClashLab.Vmad(Role(a, true, 3))], [ClashLab.Vmad(Role(b, false, 3))]), "a role");
        Assert.False(Same(lab, "QUST", "VMAD", [ClashLab.Vmad(Role(a, true, 3))], [ClashLab.Vmad(Role(b, false, 4))]), "a role with another value");
    }

    [Test]
    public static void FragmentNamesAreComparedWithoutCase()
    {
        var script = ClashLab.Script("QF_One", 0);
        byte[] Quest(string fragment) => ClashLab.Vmad([2, 1, 0, .. Encoding.ASCII.GetBytes(fragment)], script);
        Assert.True(Same("QUST", "VMAD", Quest("Fragment_0"), Quest("fragment_0")), "case");
        Assert.False(Same("QUST", "VMAD", Quest("Fragment_0"), Quest("Fragment_1")), "another piece of script");
    }

    [Test]
    public static void ScriptDataThatDoesNotReadIsStillCompared()
    {
        byte[] Broken(byte tail) => ClashLab.Sub("VMAD", 5, 0, 2, 0, 1, 0, 0xFF, 0x7F, tail);
        Assert.True(Same("REFR", "VMAD", Broken(1), Broken(1)), "the same bytes");
        Assert.False(Same("REFR", "VMAD", Broken(1), Broken(2)), "a difference is not dropped");
    }

    // ---- lists

    [Test]
    public static void ListsAreComparedByContent()
    {
        var lab = Lab();
        byte[] Words(int plugin, params uint[] keys) => ClashLab.Num("KWDA", [.. keys.Select(k => lab.Fid(plugin, 0, k))]);
        Assert.True(Same(lab, "WEAP", "KWDA", [Words(A, 1, 2, 3)], [Words(B, 3, 1, 2)]), "another order");
        Assert.False(Same(lab, "WEAP", "KWDA", [Words(A, 1, 1, 2)], [Words(B, 1, 2, 2)]), "an entry that is there twice counts twice");
    }

    [Test]
    public static void WhatBelongsToAnEntryIsPartOfIt()
    {
        var lab = Lab();
        byte[][] Effect(int p, float strength, byte check) => [ClashLab.Num("EFID", lab.Fid(p, 0, 9)), ClashLab.Dec("EFIT", strength, 0, 0), ClashLab.Sub("CTDA", [check, .. new byte[31]])];
        Assert.True(Same(lab, "SPEL", "EFID", Effect(A, 5, 0), Effect(B, 5, 0)), "the same effect");
        Assert.False(Same(lab, "SPEL", "EFID", Effect(A, 5, 0), Effect(B, 6, 0)), "another strength");
        Assert.False(Same(lab, "SPEL", "EFID", Effect(A, 5, 0), Effect(B, 5, 0x20)), "another condition");
        Assert.Equal(1, Version(lab, A, "SPEL", Effect(A, 5, 0)).Fields.Count, "strength and condition are no fields of their own");
        byte[][] Item(int p, uint count, uint owner) => [ClashLab.Num("CNTO", lab.Fid(p, 0, 9), count), ClashLab.Num("COED", lab.Fid(p, 0, owner), 0, 0)];
        Assert.True(Same(lab, "CONT", "CNTO", Item(A, 2, 5), Item(B, 2, 5)), "an item with its owner");
        Assert.False(Same(lab, "CONT", "CNTO", Item(A, 2, 5), Item(B, 2, 6)), "another owner");
    }

    // ---- words for the page

    [Test]
    public static void FieldsHavePlainNames()
    {
        Assert.Equal("Where it stands", ClashFields.Label("REFR", "DATA"), "a described field");
        Assert.Equal("Other data (ZZZZ)", ClashFields.Label("REFR", "ZZZZ"), "an unknown one says so");
        Assert.Equal("where it stands", ClashFields.Family("REFR", "DATA+12"), "one word of a value is in its field's group");
        var lab = Lab();
        var v = Version(lab, A, "REFR", [ClashLab.Dec("DATA", 10, 20.5f, -3, 0, 0, MathF.PI / 2)]);
        Assert.Equal("x 10, y 20.5, z -3, turned 0 / 0 / 90", new ClashFields(lab).Show(v, "DATA"), "a place in words");
        Assert.Equal("switched off", ClashFields.ShowState(EspRecord.FlagInitiallyDisabled), "a switched off object");
    }

    private static string Shown(ClashLab lab, string type, string field, params byte[][] subs) => new ClashFields(lab).Show(Version(lab, A, type, subs), field);

    [Test]
    public static void ValuesAreShownInWords()
    {
        var lab = Lab();
        lab.Names[XfixLoadOrder.Key(0, 0x13BA0)] = "Belethor";
        uint npc = lab.Fid(A, 0, 0x13BA0);
        string Hours(uint first, uint minutes) => Shown(lab, "PACK", "PSDT", ClashLab.Num("PSDT", first, 0, minutes));
        Assert.Equal("any time", Hours(4278255615, 0), "a schedule that always runs");
        Assert.Equal("07:00 to 03:00", Hours(117506047, 1200), "a schedule over midnight");
        Assert.Equal("Belethor (013BA0:Skyrim.esm)", Shown(lab, "REFR", "NAME", ClashLab.Num("NAME", npc)), "a record by its name");
        Assert.Equal("Belethor", new ClashFields(lab).PlacedName(Version(lab, A, "ACHR", [ClashLab.Num("NAME", npc)])), "a placed person has the name of the person");
        Assert.Equal("the player (000014:Skyrim.esm)", Shown(lab, "REFR", "NAME", ClashLab.Num("NAME", lab.Fid(A, 0, 0x14))), "the player, who is in no plugin");
        Assert.Equal("x 0, y 0, z 0, turned 0 / 0 / 0", Shown(lab, "REFR", "DATA", ClashLab.Num("DATA", 0, 0, 0, 0, 0x80000000, 0)), "no minus zero");
        Assert.Equal("Belethor (013BA0:Skyrim.esm), ×3", Shown(lab, "CONT", "CNTO", ClashLab.Num("CNTO", npc, 3)), "how many of it");
        Assert.Equal("value 40, weight 2.5", Shown(lab, "ARMO", "DATA", ClashLab.Sub("DATA", [40, 0, 0, 0, .. BitConverter.GetBytes(2.5f)])), "value and weight");
        Assert.Contains("a start spell of the player", Shown(lab, "SPEL", "SPIT", ClashLab.Num("SPIT", 0, 0x20000, 0, 0, 0, 0, 0, 0, 0)), "a spell's setting");
        Assert.Contains("ignores resistance", Shown(lab, "SPEL", "SPIT", ClashLab.Num("SPIT", 0, 0x100000, 0, 0, 0, 0, 0, 0, 0)), "another one");
        Assert.Contains("off by default", Shown(lab, "LIGH", "DATA", ClashLab.Num("DATA", 0, 0, 0, 0x20, 0, 0, 0, 0, 0, 0, 0, 0)), "a light's setting");
        Assert.Equal("light armor", Shown(lab, "ARMO", "BOD2", ClashLab.Num("BOD2", 4, 0)).Split(", ")[1], "kind of armor");
        Assert.Equal("is Belethor (013BA0:Skyrim.esm)", Shown(lab, "PACK", "CTDA", ClashLab.Num("CTDA", 0, 0x3F800000, 72, npc, 0, 0, 0, uint.MaxValue)), "a condition in words");
        // the flags and the comparison, the number asked for, the function, its two values, run on whom, whose number
        string If(uint flags, float limit, uint function, uint first = 0, uint second = 0, uint on = 0, uint role = uint.MaxValue) =>
            Shown(lab, "PACK", "CTDA", ClashLab.Num("CTDA", flags, BitConverter.SingleToUInt32Bits(limit), function, first, second, on, 0, role));
        const uint not = 0x20;
        Assert.Equal("level is 1", If(0, 1, 80), "a number asked for is shown");
        Assert.Equal("level is not 0", If(not, 0, 80), "and is not the same as any number");
        Assert.True(If(0, 1, 47, npc) != If(not, 0, 47, npc), "carries exactly one, or carries it at all");
        Assert.Equal("not: sleeps", If(0, 0, 49), "none is still said in words");
        Assert.Equal(If(0, 1, 46), If(not, 0, 46), "a yes or no asked in two ways is the same");
        Assert.True(If(0, 1, 46, on: 5, role: 1) != If(0, 1, 46, on: 5, role: 2), "two quest roles");
        Assert.True(If(0, 1, 46, on: 6) != If(0, 1, 46, on: 7), "from the schedule, or from the event");
        Assert.True(If(0, 5, 597, 0) != If(0, 5, 597, 1), "what the left or the right hand holds");
        Assert.True(If(0x10, 1, 45, npc) != If(0, 1, 45, npc), "asked the other way round");
        Assert.Equal("20 × 30 × 40 units", Shown(lab, "MISC", "OBND", ClashLab.Sub("OBND", 0xF6, 0xFF, 0xF1, 0xFF, 0, 0, 10, 0, 15, 0, 40, 0)), "a size");
        Assert.False(Shown(lab, "REFR", "ZZZZ", ClashLab.Sub("ZZZZ", 1, 2, 3, 4, 5, 6, 7, 8, 9)).Contains("0102"), "no bytes in hex");
        Assert.True(Shown(lab, "REFR", "ZZZZ", ClashLab.Sub("ZZZZ", 1, 2, 3, 4, 5, 6)) != Shown(lab, "REFR", "ZZZZ", ClashLab.Sub("ZZZZ", 1, 2, 3, 4, 5, 7)), "but two values still look different");
    }

    [Test]
    public static void WordsNeverEnterTheFingerprintOfADecision()
    {
        var lab = Lab();
        var v = Version(lab, A, "REFR", [ClashLab.Num("NAME", lab.Fid(A, 0, 0x13BA0))]);
        var before = new ClashFields(lab).ShowWord(v, "NAME", 0);
        lab.Names[XfixLoadOrder.Key(0, 0x13BA0)] = "Belethor";
        Assert.Equal(before, new ClashFields(lab).ShowWord(v, "NAME", 0), "a renamed object does not ask the player again");
    }
}

/// <summary>Record clashes: one test per rule of the table, and one per mistake the prototype made on a real list. Skyrim.esm made
/// the record, Mine.esp is the picked mod, Late.esp loads after it and does not know it.</summary>
public static class ClashRulesTests
{
    private const string Sky = "Skyrim.esm", Tool = "Synthesis.esp";
    private const int Maker = 0, Mine = 1, Late = 2, After = 3;

    /// <summary>Skyrim, Mine, Late, and a fourth plugin when one is named. Every master list starts with Skyrim.esm, so a Skyrim
    /// object has the same number in all of them.</summary>
    private static ClashLab Lab(string? fourth = null, string[]? masters = null)
    {
        var lab = new ClashLab();
        lab.Add(Sky, []);
        lab.Add("Mine.esp", [Sky]);
        lab.Add("Late.esp", [Sky]);
        if (fourth != null) lab.Add(fourth, masters ?? [Sky]);
        return lab;
    }

    private static List<ClashRow> Rows(ClashLab lab, ModGroups? groups = null, ClashSide side = ClashSide.Loses, string mod = "Mine") =>
        [.. new ClashRules(lab, groups ?? ModGroups.None).Judge(mod, lab.Chains).Rows.Where(r => r.Side == side)];

    /// <summary>One record: a body per plugin in load order. Null: nothing was lost.</summary>
    private static ClashRow? Row(ClashLab lab, string type, params byte[][][] bodies)
    {
        for (var p = 0; p < bodies.Length; p++) lab.Put(p, Maker, 0x100, type, 0, bodies[p]);
        return Rows(lab).SingleOrDefault();
    }

    private static ClashRow? Row(string type, params byte[][][] bodies) => Row(Lab(), type, bodies);

    /// <summary>The verdict of a record that lost one field.</summary>
    private static void Is(int rule, ClashVerdict verdict, string why, ClashRow? row)
    {
        Assert.NotNull(row, "something was lost");
        Assert.Equal(1, row!.Fields.Count, $"one field ({string.Join(", ", row.Fields.Select(f => f.Field))})");
        Assert.Equal($"{rule} {verdict} {why}", $"{row.Fields[0].Rule} {row.Fields[0].Verdict} {row.Fields[0].Why}", "rule, verdict and reason");
        Assert.Equal(verdict, row.Verdict, "the record has the verdict of its worst field");
    }

    private static byte[] Keys(params uint[] keys) => ClashLab.Num("KWDA", keys);
    private static byte[] Place(float x, float turn = 0) => ClashLab.Dec("DATA", x, 0, 0, 0, 0, turn);
    private static byte[] Is(uint number) => ClashLab.Num("NAME", number);
    private static byte[] Worth(uint value, float weight = 1) => [.. ClashLab.Sub("DATA", [.. BitConverter.GetBytes(value), .. BitConverter.GetBytes(weight)])];

    // ---------------------------------------------------------------- the table

    [Test]
    public static void Rule1AToolPutTheValueBack()
    {
        Is(1, ClashVerdict.Wanted, "A tool put yours back", Row(Lab(Tool), "MISC", [Worth(1)], [Worth(2)], [Worth(1)], [Worth(2)]));
        Is(9, ClashVerdict.Look, "Your change is gone", Row(Lab(Tool), "MISC", [Worth(1)], [Worth(2)], [Worth(1)], [Worth(1)]));
        // not a tool: then it is the version in use, and nothing is lost
        Assert.Null(Row(Lab("Fourth.esp"), "MISC", [Worth(1)], [Worth(2)], [Worth(1)], [Worth(2)]), "an ordinary plugin with the mod's value");
    }

    [Test]
    public static void Rule1AToolRebuiltTheRecord()
    {
        var lab = Lab(Tool);
        lab.Put(Maker, Maker, 0x100, "MISC", 0, Worth(1));
        lab.Put(Mine, Maker, 0x100, "MISC", 0, Worth(2));
        lab.Put(After, Maker, 0x100, "MISC", 0, Worth(3));
        var row = Rows(lab).Single();
        Is(1, ClashVerdict.Wanted, "A tool wrote this record again after your version", row);
        Assert.Equal(ClashRules.Everything, row.Fields[0].Field, "the whole record");
        Assert.Equal(Tool, row.Fields[0].By, "by the tool");
    }

    [Test]
    public static void Rule2EditorData() => Is(2, ClashVerdict.Harmless, "Only data the editor saves by itself",
        Row("MISC", [ClashLab.Text("EDID", "Pot")], [ClashLab.Text("EDID", "PotNew")], [ClashLab.Text("EDID", "Pot")]));

    [Test]
    public static void Rule3TheModMadeTheRecord()
    {
        var lab = Lab("Addon.esp", [Sky, "Mine.esp"]);
        lab.Put(Mine, Mine, 0x800, "MISC", 0, Worth(1));
        lab.Put(After, Mine, 0x800, "MISC", 0, Worth(2));
        var row = Rows(lab).Single();
        Is(3, ClashVerdict.Wanted, "Changed by a mod built on yours", row);
        Assert.Null(row.BeforeFrom, "there is no before");
    }

    [Test]
    public static void Rule4APatchThatKnowsTheMod()
    {
        string[] both = [Sky, "Mine.esp"];
        var row = Row(Lab("Patch.esp", both), "MISC", [Worth(1)], [Worth(2)], [Worth(5)], [Worth(1)]);
        Is(4, ClashVerdict.Wanted, "This patch knows your mod", row);
        Assert.Equal(ClashWanted.Known, row!.Wanted, "counted with those that know the mod");
        Assert.Equal("Patch.esp", row.Fields[0].By, "the patch set it");
        // the patch decides, and a mod after it only carries the patch's value along
        var lab = new ClashLab();
        lab.Add(Sky, []);
        lab.Add("Mine.esp", [Sky]);
        lab.Add("Patch.esp", both);
        lab.Add("Late.esp", [Sky]);
        row = Row(lab, "MISC", [Worth(1)], [Worth(2)], [Worth(3)], [Worth(3)]);
        Is(4, ClashVerdict.Wanted, "This patch knows your mod", row);
        Assert.Equal("Patch.esp", row!.Fields[0].By, "the first plugin with the value used now");
    }

    [Test]
    public static void Rule5AModGroupHidesThePair()
    {
        var file = Path.GetTempFileName();
        try
        {
            var lab = Lab();
            Assert.Equal(9, Row(lab, "MISC", [Worth(1)], [Worth(2)], [Worth(1)])!.Fields[0].Rule, "without the group");
            File.WriteAllText(file, "[Fine]\nMine.esp\nLate.esp\n");
            Is(5, ClashVerdict.Wanted, "Listed as fine in an xEdit ModGroup", Rows(lab, ModGroups.Read(lab.Plugins, [file])).Single());
        }
        finally { File.Delete(file); }
    }

    [Test]
    public static void Rule6AScheduleWithANewNameHasAnotherJob()
    {
        byte[][] Schedule(string name, uint hour) => [ClashLab.Text("EDID", name), ClashLab.Num("PSDT", hour, 0, 1)];
        var row = Row("PACK", Schedule("SleepAt8", 8), Schedule("SleepAt8", 9), Schedule("GuardTheGate", 8));
        Is(6, ClashVerdict.Wanted, "The later mod gave this schedule another job", row);
        Is(9, ClashVerdict.Look, "Your change is gone", Row("PACK", Schedule("SleepAt8", 8), Schedule("SleepAt8", 9), Schedule("SleepAt8", 8)));
    }

    // the six daily routines of "More idle markers.esp" that were shown as lost by accident (owner's list, 23 Dec 2026):
    // both mods changed the routine, only not the same part of it
    [Test]
    public static void ADailyRoutineIsOneWhole()
    {
        static byte[] Hours(byte hour, uint minutes) => ClashLab.Sub("PSDT", [0xFF, 0xFF, 0, hour, 0, 0, 0, 0, .. BitConverter.GetBytes(minutes)]);
        static byte[] Place(uint place, uint radius) => ClashLab.Num("PLDT", 0, place, radius);
        static byte[] Flags(uint flags) => ClashLab.Num("PKDT", flags, 0, 0);
        byte[] name = ClashLab.Text("EDID", "Sandbox");
        (string What, byte[][] Before, byte[][] Mine, byte[][] Late)[] six =
        [
            ("the hours, and the later mod the distance", [name, Hours(8, 60), Place(1, 500)], [name, Hours(9, 60), Place(1, 500)], [name, Hours(8, 60), Place(1, 0)]),
            ("the distance, and the later mod the hours", [name, Hours(8, 60), Place(1, 500)], [name, Hours(8, 60), Place(1, 256)], [name, Hours(8, 90), Place(1, 500)]),
            ("the place, and the later mod the flags", [name, Flags(0), Place(1, 500)], [name, Flags(0), Place(2, 500)], [name, Flags(4), Place(1, 500)]),
            ("the flags, and the later mod the place", [name, Flags(0), Place(1, 500)], [name, Flags(4), Place(1, 500)], [name, Flags(0), Place(2, 500)]),
            ("the distance twice", [name, Place(1, 500)], [name, Place(1, 256)], [name, Place(1, 0)]),
            ("the hours, and the later mod a condition", [name, Hours(8, 60)], [name, Hours(9, 60)], [name, ClashLab.Num("CTDA", 0, 1, 2, 3, 4, 5, 6, 7), Hours(8, 60)]),
        ];
        foreach (var (what, before, mine, late) in six)
        {
            var row = Row("PACK", before, mine, late);
            Assert.True(row != null && row.Verdict == ClashVerdict.Wanted && row.Wanted == ClashWanted.Both, what);
            Assert.Equal(0, row!.Fields.Count(f => f.Verdict == ClashVerdict.Look), "nothing lost by accident: " + what);
        }
        Is(9, ClashVerdict.Look, "Your change is gone", Row("PACK", [name, Hours(8, 60)], [name, Hours(9, 60)], [name, Hours(8, 60)]));
    }

    [Test]
    public static void ASceneIsOneWholeAndAThingIsNot()
    {
        byte[][] Two(uint a, string b) => [ClashLab.Num("FNAM", a), ClashLab.Text("NAM0", b)];
        Is(8, ClashVerdict.Wanted, "Both mods changed it", Row("SCEN", Two(1, "Talk"), Two(2, "Talk"), Two(1, "Walk")));
        byte[][] Pot(uint worth, string name) => [Worth(worth), ClashLab.Text("FULL", name)];
        Is(9, ClashVerdict.Look, "Your change is gone. The later mod changed other parts of it", Row("MISC", Pot(1, "Pot"), Pot(2, "Pot"), Pot(1, "Jar")));
    }

    [Test]
    public static void Rule7MovedByLessThanAHand()
    {
        const string hand = "Moved by less than a hand";
        Is(7, ClashVerdict.Harmless, hand, Row("REFR", [Place(0)], [Place(100)], [Place(107)]));
        Is(7, ClashVerdict.Harmless, hand, Row("ACHR", [Place(0)], [Place(100, 0.02f)], [Place(100, MathF.Tau - 0.02f)]));
        Is(13, ClashVerdict.Wanted, "Both mods changed it", Row("REFR", [Place(0)], [Place(100)], [Place(109)]));
        Is(13, ClashVerdict.Wanted, "Both mods changed it", Row("REFR", [Place(0)], [Place(100)], [Place(100, 0.1f)]));
    }

    [Test]
    public static void Rule8TheLaterModChangedSomethingInTheSameGroup()
    {
        // the old place with another object in it: Late meant the place
        var row = Row("ACHR", [Is(1), Place(0)], [Is(1), Place(1000)], [Is(2), Place(0)]);
        Is(8, ClashVerdict.Wanted, "Both mods changed it", row);
        Assert.Equal(ClashWanted.Both, row!.Wanted, "counted with those both changed");
        // editor data of the group is no sign of it
        row = Row("LAND", [ClashLab.Num("VHGT", 1, 2), ClashLab.Num("VNML", 1)], [ClashLab.Num("VHGT", 1, 3), ClashLab.Num("VNML", 1)],
            [ClashLab.Num("VHGT", 1, 2), ClashLab.Num("VNML", 2)]);
        Is(9, ClashVerdict.Look, "Your change is gone", row);
    }

    [Test]
    public static void Rule9TheLaterModDidNothingThere()
    {
        Is(9, ClashVerdict.Look, "Your change is gone. The later mod changed other parts of it", Row("MISC", [Worth(1), ClashLab.Text("FULL", "Pot")], [Worth(2), ClashLab.Text("FULL", "Pot")],
            [Worth(1), ClashLab.Text("FULL", "Jar")]));
        Is(9, ClashVerdict.Look, "Your change is gone, and it stands far from where you put it", Row("ACHR", [Place(0)], [Place(1000)], [Place(0)]));
    }

    [Test]
    public static void Rule10EntriesAreMissing()
    {
        var row = Row("MISC", [Keys(1, 2)], [Keys(1, 2, 3)], [Keys(1, 2, 4)]);
        Is(10, ClashVerdict.Look, "Entries your mod added are gone", row);
        Assert.Equal("000003:Skyrim.esm", string.Join(",", row!.Fields[0].LostAdded!), "only the lost entry");
        row = Row("MISC", [Keys(1, 2)], [Keys(1)], [Keys(1, 2, 4)]);
        Is(10, ClashVerdict.Look, "Entries your mod took out are back", row);
        Assert.Equal("000002:Skyrim.esm", string.Join(",", row!.Fields[0].LostRemoved!), "only the entry that is back");
        Is(10, ClashVerdict.Look, "Entries your mod added are gone, and some it took out are back", Row("MISC", [Keys(1, 2)], [Keys(1, 3)], [Keys(1, 2, 4)]));
        Assert.Null(Row("MISC", [Keys(1, 2)], [Keys(1, 2, 3)], [Keys(4, 3, 2, 1)]), "a longer list in another order has lost nothing");
    }

    [Test]
    public static void Rule11TheLaterModWroteItsOwnList()
    {
        var row = Row("MISC", [Keys(1, 2, 3)], [Keys(1, 2, 3, 4)], [Keys(1, 7, 8)]);
        Is(11, ClashVerdict.Wanted, "The later mod wrote its own list", row);
        Assert.Equal(ClashWanted.Both, row!.Wanted, "counted with those both changed");
        Is(10, ClashVerdict.Look, "Entries your mod added are gone", Row("MISC", [Keys(1, 2)], [Keys(1, 2, 4)], [Keys(1, 7, 8)]));
    }

    [Test]
    public static void Rule12BothChangedAWorkingPart() => Is(12, ClashVerdict.Look, "Both changed a part that must fit together",
        Row("REFR", [ClashLab.Num("XESP", 1, 0)], [ClashLab.Num("XESP", 2, 0)], [ClashLab.Num("XESP", 3, 0)]));

    [Test]
    public static void Rule13BothChangedAnythingElse()
    {
        var row = Row("MISC", [Worth(1)], [Worth(2)], [Worth(3)]);
        Is(13, ClashVerdict.Wanted, "Both mods changed it", row);
        Assert.Equal(ClashWanted.Both, row!.Wanted, "counted with those both changed");
        Assert.Equal("value 1 value 2 value 3", $"{row.Fields[0].Before} {row.Fields[0].Mine} {row.Fields[0].Now}", "the three values");
    }

    [Test]
    public static void Rule14AFewVisualDifferencesAreStrays()
    {
        ClashLab Objects(int count)
        {
            var lab = Lab();
            for (uint n = 0; n < count; n++)
            {
                lab.Put(Maker, Maker, 0x100 + n, "REFR", 0, Place(0));
                lab.Put(Mine, Maker, 0x100 + n, "REFR", 0, Place(50));
                lab.Put(Late, Maker, 0x100 + n, "REFR", 0, Place(0));
            }
            return lab;
        }
        var nine = Rows(Objects(9));
        Assert.Equal(9, nine.Count(r => r.Verdict == ClashVerdict.Harmless), "nine are harmless");
        Is(14, ClashVerdict.Harmless, "A stray visual difference", nine[0]);
        Assert.Equal("loses|harmless|Late.esp|REFR", nine[0].Card, "and move to the harmless card");
        Assert.Equal(10, Rows(Objects(10)).Count(r => r.Verdict == ClashVerdict.Look), "ten are a pattern");
        // put back far away: things are often hidden by moving them, so it stays open and does not count towards the ten
        var far = Objects(9);
        far.Put(Maker, Maker, 0x200, "REFR", 0, Place(0));
        far.Put(Mine, Maker, 0x200, "REFR", 0, Place(-30000));
        far.Put(Late, Maker, 0x200, "REFR", 0, Place(0));
        var rows = Rows(far);
        Assert.Equal("9 1", $"{rows.Count(r => r.Verdict == ClashVerdict.Harmless)} {rows.Count(r => r.Verdict == ClashVerdict.Look)}", "the far one stays open");
        // the size of a box is how far a trigger reaches
        Is(9, ClashVerdict.Look, "Your change is gone", Row("REFR", [ClashLab.Num("XPRM", 1, 1, 1)], [ClashLab.Num("XPRM", 9, 1, 1)], [ClashLab.Num("XPRM", 1, 1, 1)]));
        // a price is not something you only see
        Is(9, ClashVerdict.Look, "Your change is gone", Row("MISC", [Worth(1)], [Worth(2)], [Worth(1)]));
    }

    // ---------------------------------------------------------------- mistakes of the prototype, and the gap it left

    [Test]
    public static void GroundGridsAreBytesNotRecordsOrDecimals()
    {
        // one step in the lowest byte would pass as the same decimal, and 05 00 00 00 as a record of the plugin
        var row = Row("LAND", [ClashLab.Num("VCLR", 0x3F800000, 0)], [ClashLab.Num("VCLR", 0x3F800001, 0)], [ClashLab.Num("VCLR", 0x3F800005, 0)]);
        Is(13, ClashVerdict.Wanted, "Both mods changed it", row);
        Assert.Equal("0 0 128 63 | 1 0 128 63 | 5 0 128 63", $"{row!.Fields[0].Before} | {row.Fields[0].Mine} | {row.Fields[0].Now}", "colors, 0 to 255");
        row = Row("LAND", [ClashLab.Num("VHGT", 0, 0)], [ClashLab.Num("VHGT", 0, 0xFF)], [ClashLab.Num("VHGT", 0, 2)]);
        Assert.Equal("0 0 0 0 | -1 0 0 0 | 2 0 0 0", $"{row!.Fields[0].Before} | {row.Fields[0].Mine} | {row.Fields[0].Now}", "steps up and down");
    }

    [Test]
    public static void AToolsListIsBackOnlyInBothDirections()
    {
        byte[][] before = [Keys(1, 2, 3)], mine = [Keys(1, 2, 4)], late = [Keys(1, 2, 3, 5)];
        Is(1, ClashVerdict.Wanted, "A tool put yours back", Row(Lab(Tool), "MISC", before, mine, late, [Keys(1, 2, 4, 5)]));
        Is(10, ClashVerdict.Look, "Entries your mod added are gone, and some it took out are back",
            Row(Lab(Tool), "MISC", before, mine, late, [Keys(1, 2, 3, 4, 5)]));
        // only taken out: back when it is out again
        Is(1, ClashVerdict.Wanted, "A tool put yours back", Row(Lab(Tool), "MISC", before, [Keys(1, 2)], late, [Keys(1, 2, 5)]));
        Is(10, ClashVerdict.Look, "Entries your mod took out are back", Row(Lab(Tool), "MISC", before, [Keys(1, 2)], late, [Keys(1, 2, 3)]));
        // a list with one entry follows the same rule
        byte[][] Factions(params uint[] ids) => [.. ids.Select(i => ClashLab.Num("SNAM", i, 0))];
        Is(1, ClashVerdict.Wanted, "A tool put yours back", Row(Lab(Tool), "NPC_", Factions(1), Factions(2), Factions(1), Factions(2, 5)));
        Is(9, ClashVerdict.Look, "Your change is gone", Row(Lab(Tool), "NPC_", Factions(1), Factions(2), Factions(1), Factions(2, 1)));
    }

    [Test]
    public static void OnlyTheLostWordsOfAValueCount()
    {
        byte[] Stats(uint level, uint health) => ClashLab.Num("ACBS", 0, 0, level, 0, health, 0);
        Assert.Null(Row("NPC_", [Stats(1, 50)], [Stats(9, 50)], [Stats(9, 70)]), "Late changed another word");
        var row = Row("NPC_", [Stats(1, 50)], [Stats(9, 60)], [Stats(1, 70)]);
        Assert.Equal("ACBS+8 Undone, ACBS+16 Replaced", string.Join(", ", row!.Fields.Select(f => $"{f.Field} {f.How}")), "each word has its own fate");
    }

    [Test]
    public static void EachWordHasTheSetterThatSetIt()
    {
        byte[] Stats(uint level, uint health) => ClashLab.Num("ACBS", 0, 0, level, 0, health, 0);
        var row = Row(Lab("Fourth.esp"), "NPC_", [Stats(1, 50)], [Stats(9, 60)], [Stats(5, 50)], [Stats(5, 70)]);
        Assert.Equal("Late.esp level 5, lowest level 0, Fourth.esp liked 70", string.Join(", ", row!.Fields.Select(f => $"{f.By} {f.Now}")), "two plugins, one word each");
    }

    [Test]
    public static void BeforeIsTheVersionTheModWasBuiltOn()
    {
        // Update.esm changed the record, and Mine was built on it: carrying Update's value is no change of Mine's
        ClashLab Order(string[] masters)
        {
            var lab = new ClashLab();
            lab.Add(Sky, []);
            lab.Add("Update.esm", [Sky]);
            lab.Add("Mine.esp", masters);
            lab.Add("Late.esp", [Sky]);
            return lab;
        }
        Assert.Null(Row(Order([Sky, "Update.esm"]), "MISC", [Worth(1)], [Worth(2)], [Worth(2)], [Worth(3)]), "built on Update.esm");
        var row = Row(Order([Sky]), "MISC", [Worth(1)], [Worth(2)], [Worth(2)], [Worth(3)]);
        Assert.Equal(Sky, row!.BeforeFrom, "not built on it: the record's first version");
    }

    [Test]
    public static void SwitchedOffAndDeletedObjects()
    {
        ClashRow? State(uint before, uint mine, uint late)
        {
            var lab = Lab();
            lab.Put(Maker, Maker, 0x100, "ACHR", before, Place(0));
            lab.Put(Mine, Maker, 0x100, "ACHR", mine, Place(500));
            lab.Put(Late, Maker, 0x100, "ACHR", late, late == EspRecord.FlagDeleted ? [] : [Place(500)]);
            return Rows(lab).SingleOrDefault();
        }
        const uint off = EspRecord.FlagInitiallyDisabled, deleted = EspRecord.FlagDeleted;
        Is(9, ClashVerdict.Look, "Your change is gone. The later mod changed other parts of it", State(0, off, 0));
        Is(13, ClashVerdict.Wanted, "The later mod takes this out of the game", State(0, 0, off));
        var row = State(0, 0, deleted);
        Is(13, ClashVerdict.Wanted, "The later mod takes this out of the game", row);
        Assert.Equal("yes deleted", $"{row!.Fields[0].Mine} {row.Fields[0].Now}", "the empty body of a deleted object is not compared");
        Assert.Null(State(0, off, off), "both switched it off");
    }

    // ---------------------------------------------------------------- the mod as a whole

    [Test]
    public static void TheWinsSideShowsWhatTheModChanged()
    {
        var lab = Lab();
        lab.Put(Maker, Maker, 0x100, "MISC", 0, Worth(1));
        lab.Put(Mine, Maker, 0x100, "MISC", 0, Worth(2));
        lab.Put(Late, Maker, 0x100, "MISC", 0, Worth(1));
        var row = Rows(lab, side: ClashSide.Wins, mod: "Late").Single();
        Is(9, ClashVerdict.Look, "The other mod's change is gone", row);
        Assert.Equal("Late.esp Mine wins|look|Mine.esp|MISC", $"{row.Mine} {row.OtherMod} {row.Card}", "the picked mod, the mod that lost, and its card");
        Assert.Equal(0, Rows(lab, side: ClashSide.Wins).Count, "nobody loses to Mine");
        Assert.Equal(0, Rows(lab, mod: "Late").Count, "and Late loses nothing");
    }

    [Test]
    public static void AModWithTwoPluginsIsOneMod()
    {
        var lab = new ClashLab();
        lab.Add(Sky, []);
        lab.Add("Mine.esp", [Sky], "Pack");
        lab.Add("Mine Two.esp", [Sky], "Pack");
        lab.Put(0, 0, 0x100, "MISC", 0, Worth(1));
        lab.Put(1, 0, 0x100, "MISC", 0, Worth(2));
        lab.Put(2, 0, 0x100, "MISC", 0, Worth(3));
        lab.Put(1, 1, 0x800, "MISC", 0, Worth(1));
        var judged = new ClashRules(lab, ModGroups.None).Judge("pack", lab.Chains);
        Assert.Equal("0 rows, 1 shared", $"{judged.Rows.Count} rows, {judged.Shared} shared", "its plugins do not clash with each other");
        Assert.Equal("Mine.esp,Mine Two.esp", string.Join(",", judged.Plugins), "both plugins");
    }

    [Test]
    public static void ARecordThatCannotBeReadIsNamedAndNotJudged()
    {
        var lab = Lab();
        var key = lab.Put(Maker, Maker, 0x100, "MISC", 0, Worth(1));
        lab.Put(Mine, Maker, 0x100, "MISC", 0, Worth(2));
        var broken = new ClashChain(key, [.. lab.Chain(key).Links, new ClashLink(Late, new ClashHead(0x999, EspRecords.Sig("MISC"), 0, 0, 0, 0, 0, 0))]);
        var judged = new ClashRules(lab, ModGroups.None).Judge("Mine", [broken]);
        Assert.Equal(0, judged.Rows.Count, "no verdict");
        Assert.Equal("Late.esp 1", string.Join(",", judged.NotChecked.Select(p => $"{p.Plugin} {p.Records}")), "the plugin and how many records");
        Assert.False(new ClashRules(lab, ModGroups.None).TryOne(broken, 1, out _), "the same for one record");
    }

    [Test]
    public static void TheFingerprintFollowsTheThreeValues()
    {
        string Print(uint now, float otherWeight = 1) => Row("MISC", [Worth(1)], [Worth(2)], [Worth(now, otherWeight)])!.Fingerprint;
        Assert.Equal(Print(3), Print(3), "the same values");
        Assert.False(Print(3) == Print(4), "another value now");
        Assert.Equal(Print(3), Print(3, 5), "a word that Mine did not change is no part of it");
        // the same object under another number: masters in another order
        byte[][] Owner(ClashLab l, int p, uint n) => [ClashLab.Num("NAME", l.Fid(p, 0, n))];
        ClashLab one = Lab(), two = new();
        two.Add(Sky, []);
        two.Add("Update.esm", [Sky]);
        two.Add("Mine.esp", ["Update.esm", Sky]);
        two.Add("Late.esp", ["Update.esm", Sky]);
        foreach (var (lab, mine) in new[] { (one, 1), (two, 2) })
            foreach (var (p, n) in new[] { (0, 1u), (mine, 2u), (mine + 1, 3u) }) lab.Put(p, 0, 0x100, "REFR", 0, Owner(lab, p, n));
        Assert.Equal(Rows(one).Single().Fingerprint, Rows(two).Single().Fingerprint, "a load order that moved is no change");
    }

    [Test]
    public static void TheCardIsThePluginThatDecidedMost()
    {
        byte[][] Pot(uint worth, string name, string about) => [Worth(worth), ClashLab.Text("DESC", about), ClashLab.Num("YNAM", (uint)name.Length)];
        // Late undid one thing, Fourth two
        var row = Row(Lab("Fourth.esp"), "MISC", Pot(1, "a", "old"), Pot(2, "bb", "new"), Pot(1, "bb", "new"), Pot(1, "a", "old"));
        Assert.Equal("Late.esp,Fourth.esp,Fourth.esp", string.Join(",", row!.Fields.Select(f => f.By)), "who undid what");
        Assert.Equal("loses|look|Fourth.esp|MISC", row.Card, "the record is on one card only");
    }
}

/// <summary>Record clashes: cards, their order, what is open first, decisions, and the two files.</summary>
public static class ClashReportTests
{
    private static byte[] Worth(uint value) => ClashLab.Num("DATA", value, 0);

    /// <summary>Mine.esp changed some records of Skyrim.esm; each later plugin undid as many of one kind as it says.</summary>
    private static (ClashLab Lab, ClashJudged Judged, ClashModSummary Mod) Undone(params (string Plugin, string Type, int Records)[] later)
    {
        var lab = new ClashLab();
        lab.Add("Skyrim.esm", []);
        lab.Add("Mine.esp", ["Skyrim.esm"]);
        uint number = 0x100;
        foreach (var plugin in later.GroupBy(l => l.Plugin))
        {
            var at = lab.Add(plugin.Key, ["Skyrim.esm"]);
            foreach (var (_, type, records) in plugin)
                for (var n = 0; n < records; n++, number++)
                    foreach (var (p, value) in new[] { (0, 1u), (1, 2u), (at, 1u) }) lab.Put(p, 0, number, type, 0, Worth(value));
        }
        var judged = new ClashRules(lab, ModGroups.None).Judge("Mine", lab.Chains);
        return (lab, judged, ClashReport.Summarize(lab, judged));
    }

    private static string Cards(IEnumerable<ClashCard> cards) => string.Join(", ", cards.Select(c => $"{c.Plugin} {c.Type} {c.Records}"));

    [Test]
    public static void OneCardPerPluginAndKindInTheOrderToShow()
    {
        var (_, _, mod) = Undone(("A.esp", "STAT", 5), ("A.esp", "MISC", 1), ("B.esp", "MISC", 3), ("C.esp", "SCEN", 1), ("D.esp", "PACK", 2));
        Assert.Equal("D.esp PACK 2, C.esp SCEN 1, B.esp MISC 3, A.esp MISC 1, A.esp STAT 5", Cards(mod.Cards), "can break first, then play, then looks; most records first");
        Assert.Equal("1 1 2 2 3", string.Join(" ", mod.Cards.Select(c => c.Tier)), "tiers");
        Assert.Equal("12 look on 5 cards, 12 shared", $"{mod.Loses.Look} look on {mod.Loses.LookCards} cards, {mod.Shared} shared", "counts");
        Assert.False(mod.Cards.Any(c => c.Small), "five cards need no folding");
        Assert.Equal(5, ClashReport.FirstView(mod, ClashSide.Loses).Places, "all of them are open");
        Assert.Equal("Daily routines", mod.Cards[0].Kind, "the kind in words");
        (_, _, mod) = Undone(("A.esp", "SPEL", 5), ("B.esp", "MISC", 1));
        Assert.Equal("B.esp MISC 1, A.esp SPEL 5", Cards(mod.Cards), "what Concord can put back comes first");
    }

    [Test]
    public static void TiersFollowWhatWasLost() => Assert.Equal("1 1 1 3 3 2", string.Join(" ",
        new[] { ("REFR", "flags"), ("REFR", "XESP"), ("NPC_", "PKID"), ("REFR", "DATA"), ("WEAP", "FULL"), ("WEAP", "DATA+8") }
            .Select(x => ClashReport.Tier(x.Item1, x.Item2))), "by field where the type does not decide");

    [Test]
    public static void AModWithManyCardsOpensWithAShortListAndHidesNothing()
    {
        (string, string, int)[] Plugins(int count, string type, int records) =>
            [.. Enumerable.Range(0, count).Select(n => ($"{type}{records}-{n}.esp", type, records))];
        // 60 single ones of two kinds, 12 bigger ones, 20 about play
        var (_, _, mod) = Undone([.. Plugins(30, "SCEN", 1), .. Plugins(30, "PACK", 1), .. Plugins(12, "QUST", 3), .. Plugins(20, "MISC", 2)]);
        var view = ClashReport.FirstView(mod, ClashSide.Loses);
        Assert.Equal("12 cards, 2 lines, 20 later: 15 places", $"{view.Cards.Count} cards, {view.Small.Count} lines, {view.Later.Count} later: {view.Places} places", "one record is small");
        Assert.Equal("30 cards, 30 records, up to 1", $"{view.Small[0].Cards.Count} cards, {view.Small[0].Records} records, up to {view.Small[0].MostRecords}", "the line says what is in it");
        // when folding those is not enough, two records are small too, and no more than needed
        (_, _, mod) = Undone([.. Plugins(5, "SCEN", 1), .. Plugins(50, "PACK", 2), .. Plugins(20, "QUST", 3)]);
        view = ClashReport.FirstView(mod, ClashSide.Loses);
        Assert.Equal("20 cards, 2 lines", $"{view.Cards.Count} cards, {view.Small.Count} lines", "up to two records");
        Assert.Equal(75, view.Cards.Count + view.Small.Sum(s => s.Cards.Count) + view.Later.Count, "every card is somewhere");
        Assert.Equal(75, mod.Loses.LookCards, "and counted");
        // exactly at the limit nothing is folded
        (_, _, mod) = Undone(Plugins(ClashReport.MostCards, "SCEN", 1));
        Assert.Equal(ClashReport.MostCards, ClashReport.FirstView(mod, ClashSide.Loses).Cards.Count, "40 cards");
    }

    [Test]
    public static void CardsSayWhatHappened()
    {
        ClashCard Card(uint before, uint mine, uint late)
        {
            var lab = new ClashLab();
            lab.Add("Skyrim.esm", []);
            lab.Add("Mine.esp", ["Skyrim.esm"]);
            lab.Add("Late.esp", ["Skyrim.esm"], "Late mod");
            foreach (var (p, state) in new[] { (0, before), (1, mine), (2, late) }) lab.Put(p, 0, 0x100, "REFR", state, ClashLab.Num("NAME", 1));
            return ClashReport.Summarize(lab, new ClashRules(lab, ModGroups.None).Judge("Mine", lab.Chains)).Cards.Single();
        }
        const uint off = EspRecord.FlagInitiallyDisabled;
        Assert.Equal("Your mod took things out of the game. This plugin puts them back.", Card(0, off, 0).Why, "switched off, and on again");
        Assert.Equal("Your mod put things into the game. This plugin takes them out again.", Card(off, 0, off).Why, "the other way round");
        Assert.Equal("Late mod", Card(0, off, 0).Mod, "the mod of the other plugin");
        Assert.Contains("It is about: ", Undone(("A.esp", "MISC", 1)).Mod.Cards[0].Why, "the parts it is about");
    }

    [Test]
    public static void ADecisionCountsUntilAValueChanges()
    {
        var (lab, judged, _) = Undone(("A.esp", "MISC", 2));
        var id = ClashReport.DecisionId("Mine", judged.Rows[0]);
        Assert.Equal("Mine|000100:Skyrim.esm|A.esp", id, "mod, record and later plugin");
        void Decide(string fingerprint) => ClashReport.Summarize(lab, judged, i => i == id ? new ClashDecision("fine", fingerprint) : null);
        Decide(judged.Rows[0].Fingerprint);
        Assert.Equal("fine False", $"{judged.Rows[0].Decision} {judged.Rows[0].DecisionChanged}", "the same values");
        Assert.Null(judged.Rows[1].Decision, "the other record has none");
        Decide("0");
        Assert.Equal("fine True", $"{judged.Rows[0].Decision} {judged.Rows[0].DecisionChanged}", "a value changed since");
    }

    [Test]
    public static void WhatCannotBeWrittenSaysWhy()
    {
        var (_, _, mod) = Undone(("A.esp", "MISC", 2), ("A.esp", "NAVM", 1), ("A.esp", "COBJ", 1));
        ClashCard Of(string type) => mod.Cards.Single(c => c.Type == type);
        Assert.Equal("2 ", $"{Of("MISC").Fixable} {Of("MISC").CannotFix}", "can be written");
        Assert.Contains("walking paths", Of("NAVM").CannotFix!, "never merged");
        Assert.Equal("0 Concord cannot put back things of this kind. Look for a patch made for both mods.", $"{Of("COBJ").Fixable} {Of("COBJ").CannotFix}", "not yet");

        ClashField F(string name, int rule) => new() { Field = name, Rule = rule };
        ClashRow Row(params ClashField[] f) => new() { Type = "MISC", Fields = [.. f] };
        Assert.Equal(ClashReport.EditorOnly, ClashReport.CannotFix(Row(F("OBND", 5), F("DATA+0", 1))), "only what the editor keeps: not offered");
        Assert.Null(ClashReport.CannotFix(Row(F("OBND", 5), F("DATA+0", 5))), "one value the game uses: offered");
    }

    [Test]
    public static void TheWinsSideCountsARecordOnce()
    {
        var lab = new ClashLab();
        foreach (var name in new[] { "Skyrim.esm", "One.esp", "Two.esp", "Mine.esp" }) lab.Add(name, name == "Skyrim.esm" ? [] : ["Skyrim.esm"]);
        for (var p = 0; p < 4; p++) lab.Put(p, 0, 0x100, "MISC", 0, Worth(p == 3 ? 1 : (uint)p + 1));
        var mod = ClashReport.Summarize(lab, new ClashRules(lab, ModGroups.None).Judge("Mine", lab.Chains));
        Assert.Equal("One.esp MISC 1, Two.esp MISC 1", Cards(mod.Cards), "a card for each mod that lost");
        Assert.Equal("1 record, 2 cards", $"{mod.Wins.Look} record, {mod.Wins.LookCards} cards", "one record");
        Assert.Equal(0, mod.Loses.Look + mod.Loses.Wanted + mod.Loses.Harmless, "nothing lost");
    }

    [Test]
    public static void TheFilesReadBack()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        Assert.Null(ClashReport.ReadSummary(ws), "nothing was read yet");
        var (_, judged, mod) = Undone(("A.esp", "MISC", 1), ("B.esp", "PACK", 1));
        ClashReport.WriteRows(ws, mod, judged.Rows);
        ClashReport.WriteSummary(ws, new ClashSummary { RuleVersion = ClashRules.Version, Mods = [mod] });
        Assert.Equal("PACK,MISC", string.Join(",", ClashReport.ReadRows(ws, "Mine").Select(r => r.Type)), "the rows, card by card");
        Assert.Equal(2, ClashReport.ReadSummary(ws)!.Mods[0].Cards.Count, "the summary");
        Assert.Contains("\"verdict\": \"look\"", File.ReadAllText(ClashFiles.Summary(ws)), "words, not numbers");
        ClashReport.WriteSummary(ws, new ClashSummary { RuleVersion = ClashRules.Version - 1 });
        Assert.Null(ClashReport.ReadSummary(ws), "made by other rules");
    }
}
