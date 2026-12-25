using System.Globalization;
using System.Text;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>The save side of <see cref="TakeOut"/>: the mod's scripts, running calls, records, stored values and SKSE
/// blocks in one save.</summary>
public static partial class TakeOut
{
    private static readonly HashSet<string> ItemKinds = ["WEAP", "ARMO", "AMMO", "MISC", "BOOK", "ALCH", "INGR", "KEYM", "SCRL", "SLGM", "LIGH"];

    private static void SaveSide(TakeOutReport r, VirtualData v, ListSide side, string save)
    {
        var s = r.Save = new TakeOutSave { File = Path.GetFileName(save) };
        SaveHealthReport h;
        SaveForms f;
        try
        {
            s.Written = File.GetLastWriteTime(save).ToString("s");
            h = SaveHealth.Check(save, new SaveThresholds(Top: int.MaxValue));
            f = SaveForms.Read(LiveFile.ReadAllBytes(save), h.StringRefBytes);
        }
        catch (Exception e) when (e is SaveHealth.ParseException or IOException or UnauthorizedAccessException)
        {
            r.NotRead.Add($"the save {s.File}: {e.Message}");
            return;
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException or InvalidDataException)
        {
            r.NotRead.Add($"the save {s.File}: it is damaged or breaks off");
            return;
        }
        s.Opened = s.Complete = true;
        void Unread(string what) { r.NotRead.Add(what); s.Complete = false; }
        foreach (var p in f.Problems) Unread($"{s.File}, {p}");
        if (h.ParseError != null) Unread($"{s.File}, running scripts and stored values: {h.ParseError}");

        Scripts(s, side, h, f, Unread);
        var of = Records(r, s, side, f);
        BesideSave(r, v, side, h, s, save, of, Unread);
    }

    private static void Scripts(TakeOutSave s, ListSide side, SaveHealthReport h, SaveForms f, Action<string> unread)
    {
        var used = Counted(h.InstancesByScript, false);
        var running = Counted(h.FramesByFunction, true);
        var waiting = Counted(h.QueuedByScript, false);
        var paused = Counted(h.SuspendedByScript, false);
        foreach (var n in side.LostScripts.Order(StringComparer.OrdinalIgnoreCase))
        {
            var row = new TakeOutScript(n, used.GetValueOrDefault(n), running.GetValueOrDefault(n), waiting.GetValueOrDefault(n), paused.GetValueOrDefault(n));
            if (row.Used + row.Running + row.Waiting + row.Paused > 0) s.Scripts.Add(row);
            else if (f.Scripts.Contains(n)) s.ScriptsOnlyListed.Add(n);
        }
        s.Scripts = s.Scripts.OrderByDescending(x => x.Running + x.Waiting + x.Paused).ThenByDescending(x => x.Used).ToList();
        if (h.ActiveResynced == 0) return;
        // a call can be this mod's only when the save holds the script's name at all
        var may = side.LostScripts.Where(f.Texts.Contains).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (may.Count > 0) unread($"{s.File}: {h.ActiveResynced} running calls could not be read to the end. The save knows {Some(may)}, so some of the calls may be this mod's");
    }

    /// <summary>The ways a plugin's name can stand in a save's list, which is read as code page 1252: the game writes it in
    /// the code page of the PC it runs on.</summary>
    private static HashSet<string> InSave(string plugin)
    {
        var l = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { plugin };
        if (plugin.All(char.IsAscii)) return l;
        foreach (var page in new[] { 65001, 1250, 1251, 1252, 1253, 1254, 1255, 1256, 1257, 1258, 874, 932, 936, 949, 950 })
            try { l.Add(Encoding.GetEncoding(1252).GetString(Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback).GetBytes(plugin))); }
            catch (EncoderFallbackException) { }       // this code page does not have the letters
        return l;
    }

    /// <summary>The mod's records in the save, by the numbers the save itself gave its plugins. Returns the test "is this
    /// id a record of this mod".</summary>
    private static Func<uint, bool> Records(TakeOutReport r, TakeOutSave s, ListSide side, SaveForms f)
    {
        var full = new Dictionary<uint, string>();
        var light = new Dictionary<uint, string>();
        foreach (var p in r.Plugins.Where(p => p.Leaves))
        {
            var names = InSave(p.Name);
            var i = f.Plugins.FindIndex(names.Contains);
            var l = f.Light.FindIndex(names.Contains);
            if (i >= 0) full[(uint)i] = p.Name;
            else if (l >= 0) light[(uint)l] = p.Name;
            else continue;
            s.Plugins.Add(p.Name);
        }
        s.MadeWithout = !r.Plugins.Any(p => p.Leaves) || f.Plugins.Count == 0 ? "unknown" : s.Plugins.Count == 0 ? "yes" : "no";
        // an id its plugin does not have (any more) is still the mod's, of a kind nobody knows
        Own? Of(uint form)
        {
            if (form == 0 || form >> 24 == 0xFF) return null;
            var (plugin, local) = form >> 24 == 0xFE ? (light.GetValueOrDefault(form >> 12 & 0xFFF), form & 0xFFF) : (full.GetValueOrDefault(form >> 24), form & 0xFFFFFF);
            if (plugin == null) return null;
            return side.Records.TryGetValue(plugin, out var recs) && recs.TryGetValue(local, out var o) ? o : new Own("", "");
        }
        static string Id(uint form, Own o) => o.Name.Length > 0 ? o.Name : form >> 24 == 0xFE ? $"xx{form & 0xFFF:X3}" : $"xx{form & 0xFFFFFF:X6}";
        var changed = new HashSet<uint>();
        var rows = new List<(string Sig, string Name, string Id)>();
        foreach (var c in f.Changes)
            if (Of(c.Form) is { } o && changed.Add(c.Form)) rows.Add((o.Sig.Length > 0 ? o.Sig : TypeSig(c.Type), o.Title, Id(c.Form, o)));
        var pointed = f.FormIds.Distinct().Where(x => !changed.Contains(x)).Select(x => (Form: x, Own: Of(x))).Where(x => x.Own != null).Select(x => (x.Own!.Value.Sig, Name: x.Own.Value.Title, Id: Id(x.Form, x.Own.Value))).ToList();
        s.Quests = Things(rows.Where(x => x.Sig == "QUST"));
        s.Items = Things(rows.Concat(pointed).Where(x => ItemKinds.Contains(x.Sig)));
        s.Changed = Things(rows.Where(x => x.Sig != "QUST" && !ItemKinds.Contains(x.Sig)));
        s.Mentioned = pointed.Count(x => !ItemKinds.Contains(x.Sig));
        s.OthersScripts = f.Instances.Where(i => !side.LostScripts.Contains(i.Script) && Of(i.Form) != null)
            .GroupBy(i => i.Script, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new NameCount(g.Key, g.Count())).ToList();
        return form => Of(form) != null;
    }

    /// <summary>The .skse file beside the save: values stored on the mod's records, and blocks that look like its program
    /// files'.</summary>
    private static void BesideSave(TakeOutReport r, VirtualData v, ListSide side, SaveHealthReport h, TakeOutSave s, string save, Func<uint, bool> mine, Action<string> unread)
    {
        var skse = Path.ChangeExtension(save, ".skse");
        var file = Path.GetFileName(skse);
        if (!File.Exists(skse))
        {
            r.NotRead.Add($"{file}, where SKSE and program files keep their part of the save: it is not beside the save");
            return;
        }
        foreach (var e in h.Storage?.Errors ?? []) unread($"{file}, stored values: {e}");
        foreach (var b in h.Storage?.Biggest ?? [])
            if (uint.TryParse(b.Object, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var form) && mine(form))
            {
                s.StorageValues += Math.Max(1, b.Values);
                s.StorageBytes += b.Bytes;
            }
        CoSaveReport co;
        try { co = CoSave.Read(skse); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or SaveHealth.ParseException or ArgumentException)
        {
            unread($"{file}: {e.Message}");
            return;
        }
        foreach (var b in co.Plugins.Where(p => p.Problem != null)) unread($"{file}, block {b.Uid}: {b.Problem}");
        if (side.Dlls.Count == 0) return;

        // whose blocks they look like: a program file holds the number it signs its block with
        var found = new List<(CoSavePlugin Block, string Dll)>();
        foreach (var (name, path) in side.Dlls)
        {
            if (Bytes(path) is not { } bytes) { unread($"{name}: the file could not be opened"); continue; }
            found.AddRange(co.Plugins.Where(p => p.Uid != "SKSE" && Holds(bytes, p.Uid)).Select(p => (p, name)));
        }
        if (found.Count == 0) return;
        var also = found.Select(x => x.Block.Uid).Distinct().ToDictionary(x => x, _ => new List<string>());
        foreach (var (key, providers) in v.Files.Where(f => IsDll(f.Key) && f.Value[^1].Loose && !side.Dlls.Any(d => d.Name == f.Key[13..])))
            if (Bytes(providers[^1].FullPath) is { } bytes)
                foreach (var (uid, list) in also) if (Holds(bytes, uid)) list.Add(key[13..]);
        s.Blocks = found.Select(x => new TakeOutBlock(x.Block.Uid, x.Block.Length, x.Dll, also[x.Block.Uid])).ToList();
    }

    private static byte[]? Bytes(string path)
    {
        try { return File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool Holds(byte[] bytes, string uid)
    {
        try { return bytes.AsSpan().IndexOf(CoSave.UidBytes(uid)) >= 0; }
        catch (Exception e) when (e is ArgumentException or FormatException) { return false; }
    }

    /// <summary>By name, upper and lower case alike; functions = the rows read "Script.function".</summary>
    private static Dictionary<string, long> Counted(IEnumerable<NameCount> rows, bool functions)
    {
        var d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in rows)
        {
            var name = functions && x.Name.IndexOf('.') is > 0 and var i ? x.Name[..i] : x.Name;
            d[name] = d.GetValueOrDefault(name) + x.Count;
        }
        return d;
    }

    /// <summary>The things by kind, named as the game names them; the id stands for a thing without a name, and beside the name
    /// where two of a kind have the same one.</summary>
    private static List<TakeOutThings> Things(IEnumerable<(string Sig, string Name, string Id)> rows) =>
        rows.GroupBy(x => Words(x.Sig)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new TakeOutThings(g.Key, g.Count(), g.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .SelectMany(same => same.Select(x => x.Name.Length == 0 ? x.Id : same.Count() == 1 ? x.Name : $"{x.Name} ({x.Id})")).Order(StringComparer.OrdinalIgnoreCase).Take(MaxNames).ToList())).ToList();

    /// <summary>The save's own number for a kind of record, for an id the plugin does not have.</summary>
    private static string TypeSig(byte type) => type switch
    {
        0 => "REFR", 1 => "ACHR", 6 => "CELL", 7 => "INFO", 8 => "QUST", 9 => "NPC_", _ => "",
    };

    private static string Words(string sig) => sig switch
    {
        "QUST" => "quests", "REFR" => "placed objects", "ACHR" => "people and creatures placed in the world", "CELL" => "places", "INFO" => "lines of talk",
        "NPC_" => "people and creatures", "WEAP" => "weapons", "ARMO" => "armor and clothes", "AMMO" => "arrows and bolts", "MISC" => "other items",
        "BOOK" => "books and notes", "ALCH" => "potions and food", "INGR" => "ingredients", "KEYM" => "keys", "SCRL" => "scrolls", "SLGM" => "soul gems",
        "LIGH" => "lights and torches", "FACT" => "factions", "SCEN" => "scenes", "RELA" => "relationships", "FLST" => "lists", "LVLN" or "LVLI" or "LVSP" => "random lists",
        "CONT" => "containers", "SPEL" => "spells", "GLOB" => "global values", "ENCH" => "enchantments", "PACK" => "daily routines", "WRLD" => "worlds",
        _ => "other records",
    };
}
