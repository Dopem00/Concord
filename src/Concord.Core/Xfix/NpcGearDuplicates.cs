using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;

namespace Concord.Core.Xfix;

/// <summary>Duke's constants (NPC Gear Duplicates 1.0), same defaults.</summary>
public sealed class GearSettings
{
    public bool KeepNewestMod { get; init; } = true;
    public bool FixWornCounts { get; init; } = true;
    public bool CheckOutfitConflicts { get; init; } = true;
    public bool CheckOutfits { get; init; } = true;
    public bool CheckUseAllLists { get; init; } = true;
    public bool CheckWeaponsAndAmmo { get; init; } = true;
    public bool CheckDeathItems { get; init; } = true;
    /// <summary>Largest ammo stack an NPC (or a list it draws from) may hand out; 0 leaves ammo counts alone.</summary>
    public int AmmoMaxCount { get; init; } = 20;
    /// <summary>False: one-handed weapons never clash, so dual wielders keep both.</summary>
    public bool OneHandedExclusive { get; init; }
}

/// <summary>One change on a record's winning version. Kind: N NPC inventory, O outfit, L leveled list. Index is the
/// entry's position in the winner's list. Change: "remove", "count" (worn item to 1) or "ammo" (stack to the cap).
/// Action: "edit" (goes into the patch) or "left alone: ..." with the reason.</summary>
public sealed record GearChange(ulong Record, string Sig, string EditorId, string Winner, char Kind, int Index, ulong Item,
    string ItemLabel, string Change, int From, int To, string Reason, string Action);

public sealed record GearReport(int Npcs, int TemplateSkipped, int Outfits, int Lists, List<GearChange> Changes, List<string> Unreadable)
{
    public int Removed => Changes.Count(c => c.Change == "remove");
    public int Counts => Changes.Count(c => c.Change == "count");
    public int Ammo => Changes.Count(c => c.Change == "ammo");
    public int Records => Changes.Select(c => c.Record).Distinct().Count();
}

/// <summary>Port of Duke's NPC Gear Duplicates (Sloppy xEdit Utility Package): no NPC ends up with two things in the same
/// equipment slot or extra copies of a worn item. For every NPC (winning version, inventory not from a template, not the
/// player) it checks the inventory, the inventory against the default outfit, the default outfit itself, and every
/// "Use All" leveled list those draw from (death item lists included). Slots are the armor's body slots (BOD2/BODT) plus
/// virtual slots for bows, staffs, ammo and two-handers (one-handers only with OneHandedExclusive); work tools never count.
/// Of two clashing entries the one the latest-loaded plugin added is kept, but only when it covers every slot the other
/// gives (no gear is lost); worn counts go to 1 and ammo stacks to AmmoMaxCount. Read from the plugin files (EspRecords);
/// the patch is written by houseCARL from the manifest this builds.</summary>
public static class NpcGearDuplicates
{
    public const string Port = "npc-gear-duplicates", PatchBase = "Concord - NPC Gear Duplicates Patch";

    private static readonly uint Npc = EspRecords.Sig("NPC_"), Otft = EspRecords.Sig("OTFT"), Lvli = EspRecords.Sig("LVLI"),
        Lvln = EspRecords.Sig("LVLN"), Armo = EspRecords.Sig("ARMO"), Weap = EspRecords.Sig("WEAP"), Ammo = EspRecords.Sig("AMMO"),
        Kywd = EspRecords.Sig("KYWD"), Edid = EspRecords.Sig("EDID"), Full = EspRecords.Sig("FULL"), Kwda = EspRecords.Sig("KWDA"),
        Bod2 = EspRecords.Sig("BOD2"), Bodt = EspRecords.Sig("BODT"), Dnam = EspRecords.Sig("DNAM"), Cnto = EspRecords.Sig("CNTO"),
        Doft = EspRecords.Sig("DOFT"), Inam = EspRecords.Sig("INAM"), Tplt = EspRecords.Sig("TPLT"), Acbs = EspRecords.Sig("ACBS"),
        Lvlf = EspRecords.Sig("LVLF"), Lvlo = EspRecords.Sig("LVLO");

    /// <summary>Virtual slots after the 32 body slots (Duke's string positions 33-40 = bits 32-39).</summary>
    private const ulong SlotRanged = 1UL << 32, SlotStaff = 1UL << 33, SlotAmmo = 1UL << 34, SlotTwoHand = 1UL << 35,
        SlotSword = 1UL << 36, SlotDagger = 1UL << 37, SlotWarAxe = 1UL << 38, SlotMace = 1UL << 39;

    private static bool Overlap(ulong a, ulong b) => (a & b) != 0;
    private static bool Subset(ulong a, ulong b) => (a & ~b) == 0;
    private static bool IsAmmoOnly(ulong s) => s == SlotAmmo;

    /// <summary>One entry of a list: the item it names (None when it names nothing), its count and (leveled lists) level.</summary>
    private readonly record struct Entry(ulong Item, int Count, int Level = 0);

    private sealed class Rec
    {
        public required int Plugin;
        public required EspRecord Body;
        public Entry[] Entries = [];
        /// <summary>Every version in load order: plugin and the item keys it lists (for "which plugin added it").</summary>
        public readonly List<(int Plugin, ulong[] Items)> Versions = [];
    }

    private sealed class State
    {
        public required XfixLoadOrder Lo;
        public required GearSettings S;
        public readonly Dictionary<ulong, Rec> Npcs = new(), Outfits = new(), Lists = new();
        public readonly List<ulong> NpcOrder = [];
        public readonly Dictionary<ulong, (int Plugin, EspRecord Rec)> Items = new();
        public readonly Dictionary<ulong, string> KeywordEdid = new();
        public readonly HashSet<ulong> Lvln = [];
        /// <summary>Records of other types (misc items, potions, books...) that a list, outfit or inventory names: they exist,
        /// so in a pick-one list they fill no slot, as in Duke's script.</summary>
        public readonly HashSet<ulong> Other = [];
        public readonly bool[] Localized;
        public readonly Dictionary<ulong, ulong> SlotMemo = new(), OutfitMemo = new();
        public readonly HashSet<ulong> Busy = [];
        public State(int plugins) => Localized = new bool[plugins];
    }

    public static GearReport Run(XfixLoadOrder lo, GearSettings? settings = null, Action<string>? say = null)
    {
        var st = new State(lo.Plugins.Count) { Lo = lo, S = settings ?? new GearSettings() };
        for (var p = 0; p < lo.Plugins.Count; p++)
            try { st.Localized[p] = EspHeader.Read(lo.Plugins[p].Path).Localized; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or EndOfStreamException) { }
        var unreadable = new List<string>();
        var want = new HashSet<uint> { Npc, Otft, Lvli, Lvln, Armo, Weap, Ammo, Kywd };
        say?.Invoke("reading NPCs, outfits, leveled lists, armor, weapons, ammo and keywords of every plugin");
        lo.Walk(want.Contains, (p, r) =>
        {
            if (XfixCommon.IsPortPatch(lo.Plugins[p].Name)) return;
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None) return;
            if (r.Sig == Npc) { if (!st.Npcs.ContainsKey(key)) st.NpcOrder.Add(key); AddVersion(st, st.Npcs, key, p, r, NpcEntries); }
            else if (r.Sig == Otft) AddVersion(st, st.Outfits, key, p, r, OutfitEntries);
            else if (r.Sig == Lvli) AddVersion(st, st.Lists, key, p, r, ListEntries);
            else if (r.Sig == Lvln) st.Lvln.Add(key);
            else if (r.Sig == Kywd) st.KeywordEdid[key] = r.Text(Edid);
            else st.Items[key] = (p, r);
        }, unreadable.Add);
        // which of the other entries name a record that exists (record headers only, and only when there are any)
        var other = st.Lists.Values.Concat(st.Outfits.Values).Concat(st.Npcs.Values).SelectMany(r => r.Entries)
            .Select(e => e.Item).Where(k => k != XfixLoadOrder.None && !Exists(st, k)).ToHashSet();
        if (other.Count > 0)
            for (var p = 0; p < lo.Plugins.Count; p++)
            {
                var pi = p;
                EspRecords.Headers(lo.Plugins[p].Path, (_, _, raw) =>
                {
                    var k = lo.Resolve(pi, raw);
                    if (other.Contains(k)) st.Other.Add(k);
                });
            }

        var changes = new List<GearChange>();
        var outfitQ = new List<ulong>();
        var listQ = new List<ulong>();
        var queued = new HashSet<string>();
        void QueueList(ulong k)
        {
            if (!st.Lists.ContainsKey(k)) return;
            if (!st.S.CheckUseAllLists && st.S.AmmoMaxCount <= 0) return;
            if (queued.Add("L" + k)) listQ.Add(k);
        }

        var player = XfixLoadOrder.Key(lo.IndexOf("Skyrim.esm"), 7);
        int npcs = 0, tpl = 0;
        say?.Invoke($"checking {st.NpcOrder.Count:N0} NPCs");
        foreach (var key in st.NpcOrder)
        {
            if (key == player && lo.IndexOf("Skyrim.esm") >= 0) continue;
            var n = st.Npcs[key];
            var w = n.Body;
            if (w.Deleted) continue;
            // NPCs that use the template's inventory: their own is unused
            if (w.Sub(Tplt) is { Length: >= 4 } tp && w.Sub(Acbs) is { Length: >= 20 } acbs)
            {
                var t = lo.Resolve(n.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(tp.Span));
                var flags = BinaryPrimitives.ReadUInt16LittleEndian(acbs.Span[18..]);
                if (t != XfixLoadOrder.None && (st.Npcs.ContainsKey(t) || st.Lvln.Contains(t)) && (flags & 0x100) != 0) { tpl++; continue; }
            }
            npcs++;
            var outfit = Link(st, n, Doft);
            if (outfit != XfixLoadOrder.None && st.S.CheckOutfits && st.Outfits.ContainsKey(outfit) && queued.Add("O" + outfit)) outfitQ.Add(outfit);
            if (st.S.CheckDeathItems && Link(st, n, Inam) is var death && st.Lists.ContainsKey(death)) QueueList(death);
            if (n.Entries.Length == 0) continue;
            CheckNpc(st, key, n, outfit, QueueList, changes);
        }
        var outfits = 0;
        if (st.S.CheckOutfits)
            foreach (var o in outfitQ) { CheckArray(st, o, st.Outfits[o], 'O', QueueList, changes); outfits++; }
        // the queue grows while lists are checked (lists inside lists), so walk it by index
        var lists = 0;
        for (var i = 0; i < listQ.Count; i++) { CheckArray(st, listQ[i], st.Lists[listQ[i]], 'L', QueueList, changes); lists++; }
        return new GearReport(npcs, tpl, outfits, lists, changes, unreadable);
    }

    private static void AddVersion(State st, Dictionary<ulong, Rec> into, ulong key, int p, EspRecord r, Func<State, int, EspRecord, Entry[]> entries)
    {
        var e = entries(st, p, r);
        if (!into.TryGetValue(key, out var rec)) into[key] = rec = new Rec { Plugin = p, Body = r };
        rec.Plugin = p;
        rec.Body = r;
        rec.Entries = e;
        rec.Versions.Add((p, e.Select(x => x.Item).ToArray()));
    }

    private static Entry[] NpcEntries(State st, int p, EspRecord r)
    {
        var l = new List<Entry>();
        foreach (var (s, d) in r.Subs())
            if (s == Cnto && d.Length >= 8)
                l.Add(new Entry(st.Lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(d.Span)), BinaryPrimitives.ReadInt32LittleEndian(d.Span[4..])));
        return [.. l];
    }

    private static Entry[] OutfitEntries(State st, int p, EspRecord r)
    {
        if (r.Sub(Inam) is not { } d) return [];
        var l = new Entry[d.Length / 4];
        for (var i = 0; i < l.Length; i++) l[i] = new Entry(st.Lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(d.Span[(i * 4)..])), 1);
        return l;
    }

    private static Entry[] ListEntries(State st, int p, EspRecord r)
    {
        var l = new List<Entry>();
        foreach (var (s, d) in r.Subs())
            if (s == Lvlo && d.Length >= 10)
                l.Add(new Entry(st.Lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(d.Span[4..])), BinaryPrimitives.ReadUInt16LittleEndian(d.Span[8..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(d.Span)));
        return [.. l];
    }

    private static ulong Link(State st, Rec n, uint sig) =>
        n.Body.Sub(sig) is { Length: >= 4 } d ? st.Lo.Resolve(n.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(d.Span)) : XfixLoadOrder.None;

    private static bool UseAll(Rec l) => l.Body.Sub(Lvlf) is { Length: >= 1 } f && (f.Span[0] & 0x04) != 0;

    // ---- item classification (record data first, then keywords, then names, as Duke) ----

    private static bool HasKeywordLike(State st, int p, EspRecord w, string part)
    {
        if (w.Sub(Kwda) is not { } d) return false;
        for (var i = 0; i + 4 <= d.Length; i += 4)
            if (st.KeywordEdid.TryGetValue(st.Lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(d.Span[i..])), out var e) &&
                e.Contains(part, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Duke's NameHas: Editor ID + " " + name, lower case. A localized plugin's name is a string-table number,
    /// so there only the Editor ID is read.</summary>
    private static bool NameHas(State st, int p, EspRecord w, params string[] parts)
    {
        var nm = (w.Text(Edid) + " " + (st.Localized[p] ? "" : w.Text(Full))).ToLowerInvariant();
        return parts.Any(nm.Contains);
    }

    /// <summary>Work tools NPCs need for sandbox jobs (mining, chopping wood).</summary>
    private static bool IsTool(State st, int p, EspRecord w) =>
        NameHas(st, p, w, "pickaxe", "pick axe", "mining pick", "woodcutter", "wood axe", "woodaxe") ||
        w.Text(Edid).Equals("Axe01", StringComparison.OrdinalIgnoreCase) || HasKeywordLike(st, p, w, "vendoritemtool");

    /// <summary>Duke's WeaponClass: the DNAM animation type, then WeapType keywords.</summary>
    public static string WeaponClassOf(int anim, Func<string, bool> keyword, Func<bool> hammerName)
    {
        switch (anim)
        {
            case 1: return "sword";
            case 2: return "dagger";
            case 3: return "waraxe";
            case 4: return "mace";
            case 5: return "greatsword";
            case 6: return keyword("warhammer") || hammerName() ? "warhammer" : "battleaxe";
            case 7: return "bow";
            case 8: return "staff";
            case 9: return "crossbow";
            case 0: return "fist";
        }
        foreach (var (kw, c) in new[] { ("weaptypebow", "bow"), ("weaptypestaff", "staff"), ("weaptypedagger", "dagger"),
                     ("weaptypegreatsword", "greatsword"), ("weaptypebattleaxe", "battleaxe"), ("weaptypewarhammer", "warhammer"),
                     ("weaptypesword", "sword"), ("weaptypewaraxe", "waraxe"), ("weaptypemace", "mace") })
            if (keyword(kw)) return c;
        return "weapon";
    }

    private static ulong WeaponSlots(State st, int p, EspRecord w)
    {
        if (!st.S.CheckWeaponsAndAmmo || IsTool(st, p, w)) return 0;
        var anim = w.Sub(Dnam) is { Length: >= 1 } d ? d.Span[0] : -1;
        var c = WeaponClassOf(anim, k => HasKeywordLike(st, p, w, k), () => NameHas(st, p, w, "warhammer", "hammer", "maul"));
        if (!st.S.OneHandedExclusive && c is "sword" or "dagger" or "waraxe" or "mace") return 0;
        return c switch
        {
            "bow" or "crossbow" => SlotRanged, "staff" => SlotStaff, "greatsword" or "battleaxe" or "warhammer" => SlotTwoHand,
            "sword" => SlotSword, "dagger" => SlotDagger, "waraxe" => SlotWarAxe, "mace" => SlotMace, _ => 0,
        };
    }

    /// <summary>Slots a record fills when an NPC has it: armor = its body slots; weapon / ammo = the virtual slots; a
    /// leveled list = the union of its entries' slots when it hands out every entry ("Use All"), else only the slots every
    /// entry it can pick shares; anything else none.</summary>
    private static ulong Slots(State st, ulong key)
    {
        if (key == XfixLoadOrder.None) return 0;
        if (st.SlotMemo.TryGetValue(key, out var v)) return v;
        ulong r = 0;
        if (st.Items.TryGetValue(key, out var it))
        {
            var (p, w) = it;
            if (w.Sig == Armo)
            {
                var b = w.Sub(Bod2) ?? w.Sub(Bodt);
                r = b is { Length: >= 4 } bb ? BinaryPrimitives.ReadUInt32LittleEndian(bb.Span) : 0u;
            }
            else if (w.Sig == Weap) r = WeaponSlots(st, p, w);
            else if (w.Sig == Ammo && st.S.CheckWeaponsAndAmmo) r = SlotAmmo;
        }
        else if (st.Lists.TryGetValue(key, out var l))
        {
            if (!st.Busy.Add(key)) return 0;
            var useAll = UseAll(l);
            var first = true;
            foreach (var e in l.Entries)
            {
                if (e.Item == XfixLoadOrder.None || !Exists(st, e.Item)) continue;
                var s = Slots(st, e.Item);
                if (useAll) r |= s;
                else
                {
                    r = first ? s : r & s;
                    first = false;
                    if (r == 0) break;
                }
            }
            st.Busy.Remove(key);
        }
        st.SlotMemo[key] = r;
        return r;
    }

    private static bool Exists(State st, ulong k) => st.Items.ContainsKey(k) || st.Lists.ContainsKey(k) || st.Outfits.ContainsKey(k) ||
                                                    st.Npcs.ContainsKey(k) || st.KeywordEdid.ContainsKey(k) || st.Lvln.Contains(k) || st.Other.Contains(k);

    private static ulong OutfitSlots(State st, ulong key)
    {
        if (st.OutfitMemo.TryGetValue(key, out var v)) return v;
        ulong r = 0;
        if (st.Outfits.TryGetValue(key, out var o))
            foreach (var e in o.Entries) r |= Slots(st, e.Item);
        return st.OutfitMemo[key] = r;
    }

    /// <summary>Duke's RecLabel: "EDID [SIG:FormKey]" of the record's winning version.</summary>
    private static string Label(State st, ulong key)
    {
        EspRecord? r = st.Items.TryGetValue(key, out var it) ? it.Rec
            : st.Lists.TryGetValue(key, out var l) ? l.Body : st.Outfits.TryGetValue(key, out var o) ? o.Body
            : st.Npcs.TryGetValue(key, out var n) ? n.Body : null;
        return r == null ? $"[{st.Lo.FormKey(key)}]" : $"{r.Text(Edid)} [{r.Signature}:{st.Lo.FormKey(key)}]";
    }

    // ---- the conflict engine ----

    private static bool HasConflict(Entry[] e, ulong[] slots)
    {
        for (var i = 0; i < e.Length; i++)
        {
            if (slots[i] == 0) continue;
            for (var j = i + 1; j < e.Length; j++)
                if (slots[j] != 0 && (e[i].Item == e[j].Item || Overlap(slots[i], slots[j]))) return true;
        }
        return false;
    }

    /// <summary>acts: K keep, R remove, C count to 1, A ammo to the cap; reasons per removed entry.</summary>
    private static void Decide(State st, Rec m, Entry[] e, ulong[] slots, char[] acts, string[] reasons)
    {
        // the first version (load order) that lists each item, and its plugin
        var intro = new Dictionary<ulong, (int Version, int Plugin)>();
        for (var k = 0; k < m.Versions.Count; k++)
            foreach (var it in m.Versions[k].Items)
                if (it != XfixLoadOrder.None) intro.TryAdd(it, (k, m.Versions[k].Plugin));
        int IntroOf(ulong k) => intro.TryGetValue(k, out var x) ? x.Version : 0;
        string FileOf(ulong k) => intro.TryGetValue(k, out var x) ? st.Lo.Plugins[x.Plugin].Name : "?";
        for (var i = 0; i < e.Length; i++)
        {
            if (acts[i] == 'R' || slots[i] == 0) continue;
            for (var j = i + 1; j < e.Length; j++)
            {
                if (acts[i] == 'R') break;
                if (acts[j] == 'R' || slots[j] == 0) continue;
                if (e[i].Item == e[j].Item) { acts[j] = 'R'; reasons[j] = "listed twice"; continue; }
                if (!Overlap(slots[i], slots[j])) continue;
                int ii = IntroOf(e[i].Item), jj = IntroOf(e[j].Item);
                // keep the entry from the nearest (latest loaded) mod, or the oldest
                int loser = j, winner = i;
                if (st.S.KeepNewestMod ? jj > ii : jj < ii) { loser = i; winner = j; }
                // never lose gear: only remove an entry the other one fully covers
                var note = "";
                if (!Subset(slots[loser], slots[winner]))
                {
                    if (!Subset(slots[winner], slots[loser])) continue;
                    (loser, winner) = (winner, loser);
                    note = "; kept the entry that covers both";
                }
                acts[loser] = 'R';
                reasons[loser] = $"same slot as {Label(st, e[winner].Item)} from {FileOf(e[winner].Item)}; this one came from {FileOf(e[loser].Item)}{note}";
            }
        }
    }

    /// <summary>The entries in the order xEdit shows them, which is the order Duke's "the earlier entry wins a tie" runs in:
    /// inventory and outfit items sorted by load-order FormID, leveled list entries by level, then FormID (stable).
    /// Returns the file positions in that order; the patch edits the file positions.</summary>
    private static int[] XeditOrder(State st, Entry[] e, char kind) =>
        Enumerable.Range(0, e.Length).OrderBy(i => kind == 'L' ? e[i].Level : 0)
            .ThenBy(i => e[i].Item == XfixLoadOrder.None ? 0u : uint.Parse(st.Lo.FormKey(e[i].Item), NumberStyles.HexNumber)).ToArray();

    private static void CheckNpc(State st, ulong key, Rec n, ulong outfit, Action<ulong> queueList, List<GearChange> changes)
    {
        var ord = XeditOrder(st, n.Entries, 'N');
        var e = ord.Select(i => n.Entries[i]).ToArray();
        var slots = new ulong[e.Length];
        var acts = Enumerable.Repeat('K', e.Length).ToArray();
        var reasons = new string[e.Length];
        for (var i = 0; i < e.Length; i++)
        {
            if (e[i].Item == XfixLoadOrder.None || !Exists(st, e[i].Item)) continue;
            slots[i] = Slots(st, e[i].Item);
            queueList(e[i].Item);
        }
        if (HasConflict(e, slots)) Decide(st, n, e, slots, acts, reasons);
        if (st.S.CheckOutfitConflicts && outfit != XfixLoadOrder.None && st.Outfits.ContainsKey(outfit))
        {
            var os = OutfitSlots(st, outfit);
            if (os != 0)
                for (var i = 0; i < e.Length; i++)
                    if (acts[i] != 'R' && Overlap(slots[i], os) && Subset(slots[i], os))
                    {
                        acts[i] = 'R';
                        reasons[i] = "same slot as an item in default outfit " + Label(st, outfit);
                    }
        }
        for (var i = 0; i < e.Length; i++)
            if (acts[i] == 'K')
            {
                if (IsAmmoOnly(slots[i])) { if (st.S.AmmoMaxCount > 0 && e[i].Count > st.S.AmmoMaxCount) acts[i] = 'A'; }
                else if (st.S.FixWornCounts && slots[i] != 0 && e[i].Count > 1) acts[i] = 'C';
            }
        Emit(st, key, n, 'N', ord, acts, reasons, changes);
    }

    private static void CheckArray(State st, ulong key, Rec w, char kind, Action<ulong> queueList, List<GearChange> changes)
    {
        if (w.Entries.Length < 1 || w.Body.Deleted) return;
        var ord = XeditOrder(st, w.Entries, kind);
        var e = ord.Select(i => w.Entries[i]).ToArray();
        // outfits always; lists only when every entry is handed out
        var checkClash = kind == 'O' || st.S.CheckUseAllLists && UseAll(w);
        var slots = new ulong[e.Length];
        var acts = Enumerable.Repeat('K', e.Length).ToArray();
        var reasons = new string[e.Length];
        for (var i = 0; i < e.Length; i++)
        {
            if (e[i].Item == XfixLoadOrder.None || !Exists(st, e[i].Item)) continue;
            slots[i] = Slots(st, e[i].Item);
            // lists inside outfits and lists are drawn from too
            queueList(e[i].Item);
        }
        if (checkClash && e.Length > 1 && HasConflict(e, slots)) Decide(st, w, e, slots, acts, reasons);
        if (kind == 'L')
            for (var i = 0; i < e.Length; i++)
                if (acts[i] == 'K')
                {
                    if (IsAmmoOnly(slots[i])) { if (st.S.AmmoMaxCount > 0 && e[i].Count > st.S.AmmoMaxCount) acts[i] = 'A'; }
                    else if (st.S.FixWornCounts && checkClash && slots[i] != 0 && e[i].Count > 1) acts[i] = 'C';
                }
        Emit(st, key, w, kind, ord, acts, reasons, changes);
    }

    /// <summary>The changes of one record, in Duke's log order (last entry in xEdit's order first); Index is the file
    /// position (ord maps xEdit's order to it).</summary>
    private static void Emit(State st, ulong key, Rec r, char kind, int[] ord, char[] acts, string[] reasons, List<GearChange> changes)
    {
        if (acts.All(a => a == 'K')) return;
        var winner = st.Lo.Plugins[r.Plugin].Name;
        var action = XfixCommon.IsGenerated(winner) ? $"left alone: {winner} is a generator's output (rerun the generator)" : "edit";
        var edid = r.Body.Text(Edid);
        for (var x = acts.Length - 1; x >= 0; x--)
        {
            var i = ord[x];
            var en = r.Entries[i];
            var label = Label(st, en.Item);
            switch (acts[x])
            {
                case 'R': changes.Add(new GearChange(key, r.Body.Signature, edid, winner, kind, i, en.Item, label, "remove", en.Count, 0, reasons[x], action)); break;
                case 'C': changes.Add(new GearChange(key, r.Body.Signature, edid, winner, kind, i, en.Item, label, "count", en.Count, 1, "worn item", action)); break;
                case 'A': changes.Add(new GearChange(key, r.Body.Signature, edid, winner, kind, i, en.Item, label, "ammo", en.Count, st.S.AmmoMaxCount, "ammo stack", action)); break;
            }
        }
    }

    /// <summary>Duke's log line: "  - EDID [SIG:KEY]: removed ITEM (reason)", "  = ...: ITEM count N -> 1",
    /// "  = ...: ITEM ammo N -> 20".</summary>
    public static string LogLine(XfixLoadOrder lo, GearChange c)
    {
        var rec = $"{c.EditorId} [{c.Sig}:{lo.FormKey(c.Record)}]";
        return c.Change switch
        {
            "remove" => $"  - {rec}: removed {c.ItemLabel} ({c.Reason})",
            "count" => $"  = {rec}: {c.ItemLabel} count {c.From} -> 1",
            _ => $"  = {rec}: {c.ItemLabel} ammo {c.From} -> {c.To}",
        };
    }

    public static List<string> CsvLines(XfixLoadOrder lo, GearReport r)
    {
        var lines = new List<string> { "Editor ID,Type,FormID,Winning plugin,Entry,Item,Change,From,To,Reason,Action" };
        foreach (var c in r.Changes)
            lines.Add($"{XfixCommon.Csv(c.EditorId)},{c.Sig},{lo.FormKey(c.Record)},{XfixCommon.Csv(c.Winner)},{c.Index}," +
                      $"{XfixCommon.Csv(c.ItemLabel)},{c.Change},{c.From},{c.To},{XfixCommon.Csv(c.Reason)},{XfixCommon.Csv(c.Action)}");
        return lines;
    }

    /// <summary>houseCARL edits per record: counts first (positions as in the winner), then removals highest position
    /// first so earlier positions stay valid. NPC_ = Items / Items[i].Item.Count, OTFT = Items, LVLI = Entries /
    /// Entries[i].Data.Count. Split into parts of at most 250 masters, the records ordered by winning plugin.</summary>
    public static List<List<JsonObject>> Ops(XfixLoadOrder lo, GearReport r)
    {
        // grouped by winning plugin, so records that need the same masters share a part
        var edits = r.Changes.Where(c => c.Action == "edit").GroupBy(c => c.Record).OrderBy(g => lo.IndexOf(g.First().Winner)).Select(g =>
        {
            var w = lo.Plugins[lo.IndexOf(g.First().Winner)];
            var id = lo.HouseCarlId(g.Key);
            var list = g.First().Kind == 'L' ? "Entries" : "Items";
            var count = g.First().Kind == 'L' ? "Data.Count" : "Item.Count";
            var ops = g.Where(c => c.Change != "remove").OrderBy(c => c.Index).Select(c => new JsonObject
            {
                ["formid"] = id, ["field_path"] = $"{list}[{c.Index}].{count}", ["op"] = "Set", ["value"] = c.To.ToString(),
            }).Concat(g.Where(c => c.Change == "remove").OrderByDescending(c => c.Index).Select(c => new JsonObject
            {
                ["formid"] = id, ["field_path"] = list, ["op"] = "Remove", ["key"] = c.Index.ToString(),
            })).ToList();
            return (ops, (IReadOnlyCollection<string>)w.MasterNames.Append(w.Name).ToList());
        });
        return XfixCommon.SplitByMasters(edits).Select(part => part.SelectMany(o => o).ToList()).ToList();
    }

    public static string Render(XfixLoadOrder lo, GearReport r, string profile)
    {
        var sb = new StringBuilder(XfixCommon.Header(Port, "NPC Gear Duplicates", profile, lo.Plugins.Count));
        sb.AppendLine($"Checked {r.Npcs:N0} NPC inventories ({r.TemplateSkipped:N0} skipped: inventory from template), {r.Outfits:N0} default outfits, " +
                      $"{r.Lists:N0} leveled lists NPCs draw from (inventory, outfit and death item lists).");
        sb.AppendLine();
        if (r.Changes.Count == 0) sb.AppendLine("No duplicate or same-slot gear found, so nothing needs fixing.");
        else
        {
            sb.AppendLine($"{r.Removed:N0} entries to remove, {r.Counts:N0} worn-item counts to set to 1, {r.Ammo:N0} ammo stacks to lower, in {r.Records:N0} record(s).");
            sb.AppendLine();
            sb.AppendLine("By record type:");
            foreach (var g in r.Changes.GroupBy(c => c.Kind switch { 'N' => "NPC inventories", 'O' => "default outfits", _ => "leveled lists" }).OrderByDescending(g => g.Count()))
                sb.AppendLine($"- {g.Key}: {g.Count():N0} change(s) on {g.Select(c => c.Record).Distinct().Count():N0} record(s)");
            sb.AppendLine();
            sb.AppendLine("Why entries are removed:");
            foreach (var g in r.Changes.Where(c => c.Change == "remove").GroupBy(c => c.Reason.StartsWith("same slot as an item in default outfit") ? "the default outfit already fills that slot"
                         : c.Reason == "listed twice" ? "listed twice" : "same slot as another entry").OrderByDescending(g => g.Count()))
                sb.AppendLine($"- {g.Key}: {g.Count():N0}");
            sb.AppendLine();
            sb.AppendLine("Winning plugins with the most changes:");
            foreach (var g in r.Changes.GroupBy(c => c.Winner).OrderByDescending(g => g.Count()).Take(15))
                sb.AppendLine($"- {g.Key}: {g.Count():N0}");
            var left = r.Changes.Count(c => c.Action != "edit");
            if (left > 0) sb.AppendLine($"\n{left:N0} left alone because a generator's output wins them (fix the input, rerun the generator).");
            sb.AppendLine();
            sb.AppendLine("Not visible to plugin files, so not handled here (as in Duke's script): items added in game by SPID and SkyPatcher.");
            sb.AppendLine();
            sb.AppendLine("Every change (Duke's log line):");
            foreach (var c in r.Changes.Take(200)) sb.AppendLine(LogLine(lo, c));
            if (r.Changes.Count > 200) sb.AppendLine($"... {r.Changes.Count - 200:N0} more in the .csv / .log");
        }
        if (r.Unreadable.Count > 0) sb.AppendLine($"\nCould not read {r.Unreadable.Count} plugin(s): {string.Join(", ", r.Unreadable.Take(10))}");
        return sb.ToString();
    }
}
