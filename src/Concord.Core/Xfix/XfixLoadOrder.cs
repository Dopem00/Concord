using System.Buffers.Binary;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.Vfs;

namespace Concord.Core.Xfix;

/// <summary>One active plugin of the load order: its file, masters (by load-order index; -1 for a master that is not
/// loaded), light flag and the index xEdit prints (00-FD full, FE xxx light).</summary>
public sealed record XPlugin(int Index, string Name, string Path, List<string> MasterNames, int[] Masters, bool Light, uint LoadOrderPrefix);

/// <summary>The active plugins of a profile in load order and the FormID arithmetic every port shares. A record's identity
/// (Key) is the load-order index of the plugin that defines it in the high 32 bits and its 24-bit object id below; a raw
/// FormID read from a plugin resolves through that plugin's master list (Resolve). Ports walk the plugins with Walk and keep
/// the last version of a key as the winner, the game's rule.</summary>
public sealed class XfixLoadOrder
{
    public List<XPlugin> Plugins { get; } = [];
    private readonly Dictionary<string, int> _byName = new(StringComparer.OrdinalIgnoreCase);

    public const ulong None = ulong.MaxValue;

    /// <summary>The game takes light plugins (Skyrim VR: only with Skyrim VR ESL Support).</summary>
    public bool TakesLight { get; private init; } = true;

    /// <summary>names in load order with the file that wins each; a plugin whose file is missing is left out (its
    /// dependents see it as an unloaded master).</summary>
    /// <param name="takesLight">false: this game does not take light plugins, each one has a full number (VirtualData.TakesLight)</param>
    public static XfixLoadOrder Build(IEnumerable<(string Name, string Path)> plugins, bool takesLight = true)
    {
        var lo = new XfixLoadOrder { TakesLight = takesLight };
        var list = plugins.Where(p => File.Exists(p.Path)).ToList();
        var headers = new List<(string Name, string Path, EspHeader H)>();
        foreach (var (name, path) in list)
        {
            EspHeader h;
            try { h = EspHeader.Read(path); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or EndOfStreamException) { continue; }
            headers.Add((name, path, h));
        }
        for (var i = 0; i < headers.Count; i++) lo._byName[headers[i].Name] = i;
        int full = 0, light = 0;
        for (var i = 0; i < headers.Count; i++)
        {
            var (name, path, h) = headers[i];
            var isLight = takesLight && (h.Light || Path.GetExtension(name).Equals(".esl", StringComparison.OrdinalIgnoreCase));
            var prefix = isLight ? 0xFE000000u | (uint)light++ << 12 : (uint)full++ << 24;
            var masters = h.Masters.Select(m => lo._byName.TryGetValue(m, out var mi) && mi < i ? mi : -1).ToArray();
            lo.Plugins.Add(new XPlugin(i, name, path, h.Masters, masters, isLight, prefix));
        }
        return lo;
    }

    /// <summary>MO2's virtual Data folder, when the list comes from an instance: where the .strings files are looked up.</summary>
    public VirtualData? Data { get; set; }
    /// <summary>The game's language (sLanguage), for the names of localized plugins.</summary>
    public string Language { get; set; } = "english";
    private readonly Dictionary<int, byte[]?> _strings = [];
    private static readonly uint FullSig = EspRecords.Sig("FULL");

    /// <summary>A localized plugin's FULL (a string id) as the text it stands for, zero-terminated, the bytes as they are in
    /// the plugin's .strings file. Empty for id 0 (no name); null when the text is not found. texts: asked first, by plugin and id.</summary>
    public byte[]? NameText(int p, ReadOnlySpan<byte> full, Func<int, uint, byte[]?>? texts = null)
    {
        var id = full.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(full) : 0;
        if (id == 0) return [];
        if (texts?.Invoke(p, id) is { } known) return known;
        if (!_strings.TryGetValue(p, out var b)) _strings[p] = b = StringsOf(p);
        if (b == null || b.Length < 8) return null;
        var start = 8 + 8L * BinaryPrimitives.ReadUInt32LittleEndian(b);
        for (var i = 8; i + 8 <= Math.Min(start, b.Length); i += 8)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i)) != id) continue;
            var at = start + BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i + 4));
            var end = at < b.Length ? Array.IndexOf(b, (byte)0, (int)at) : -1;
            return end < 0 ? null : b[(int)at..(end + 1)];
        }
        return null;
    }

    /// <summary>Why a patch cannot carry this cell or worldspace: its name is a string id whose text is not found, and a
    /// copy without the name would take the name away in the game. Null when it can.</summary>
    public string? NameLost(int p, EspRecord r, string what, Func<int, uint, byte[]?>? texts = null) =>
        UdrPatchWriter.EspHeaderLocalized(Plugins[p].Path) && r.Sub(FullSig) is { } full && NameText(p, full.Span, texts) == null
            ? $"the name of its {what} is not in {Plugins[p].Name}'s .strings file: a patch would take that name away"
            : null;

    private byte[]? StringsOf(int p)
    {
        var (dir, stem) = (Path.GetDirectoryName(Plugins[p].Path)!, Path.GetFileNameWithoutExtension(Plugins[p].Name));
        List<string>? archives = null;
        foreach (var lang in new[] { Language, "english" }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var rel = $"strings/{stem}_{lang}.strings";
            try
            {
                if (Data?.Winner(rel) is { } w) return ExtractContext.ReadBytes(w);
                if (Path.Combine(dir, rel) is var loose && File.Exists(loose)) return File.ReadAllBytes(loose);
                // no virtual folder (--plugins): the archives beside the plugin; the game's own names are in Skyrim - Interface.bsa
                if (Data != null) continue;
                archives ??= Directory.GetFiles(dir, "*.bsa").Where(f => Path.GetFileName(f) is var n &&
                    (n.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || n.Equals("Skyrim - Interface.bsa", StringComparison.OrdinalIgnoreCase))).ToList();
                foreach (var a in archives)
                    if (Bsa.Open(a) is var bsa && bsa.Find(rel) is { } e) return bsa.Read(e);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException) { }
        }
        return null;
    }

    public int IndexOf(string name) => _byName.TryGetValue(name, out var i) ? i : -1;

    public static ulong Key(int plugin, uint objectId) => (ulong)(uint)plugin << 32 | (objectId & 0xFFFFFF);
    public static int PluginOf(ulong key) => (int)(key >> 32);
    public static uint ObjectOf(ulong key) => (uint)key & 0xFFFFFF;

    /// <summary>A raw FormID as stored in plugin p -> its Key; None for 0 (a blank entry) or a master that is not loaded.
    /// A master index at or past the plugin's own slot names the plugin itself, as the game and xEdit read it (a real list,
    /// 22 Dec: DH SIB_Clothes.esp has 4 masters and lists its own circlet in UlfricOutfit as 05000868). The id of a light
    /// plugin's record is cut to its three digits: the game and xEdit ignore the digits above them.</summary>
    public ulong Resolve(int p, uint raw)
    {
        if (raw == 0) return None;
        var hi = (int)(raw >> 24);
        var pl = Plugins[p];
        if (hi < pl.Masters.Length) return pl.Masters[hi] < 0 ? None : KeyIn(pl.Masters[hi], raw);
        return KeyIn(p, raw);
    }

    /// <summary>The key of a record that plugin p defines.</summary>
    internal ulong KeyIn(int p, uint raw) => Key(p, Plugins[p].Light ? raw & 0xFFF : raw);

    /// <summary>The raw FormID that names key inside plugin p, or null when p cannot name it (the defining plugin is
    /// neither p nor one of its masters).</summary>
    public uint? RawIn(int p, ulong key)
    {
        var def = PluginOf(key);
        var obj = ObjectOf(key);
        if (def == p) return (uint)Plugins[p].Masters.Length << 24 | obj;
        var m = Array.IndexOf(Plugins[p].Masters, def);
        return m < 0 ? null : (uint)m << 24 | obj;
    }

    /// <summary>The 8-digit FormID xEdit prints for a key (GetLoadOrderFormID): full plugins index in the high byte, light
    /// plugins FE + 3 digits + the 12-bit id.</summary>
    public string FormKey(ulong key)
    {
        var pl = Plugins[PluginOf(key)];
        var obj = ObjectOf(key);
        return (pl.Light ? pl.LoadOrderPrefix | (obj & 0xFFF) : pl.LoadOrderPrefix | obj).ToString("X8");
    }

    /// <summary>houseCARL's form of a key: 6 hex digits, a colon, the defining plugin.</summary>
    public string HouseCarlId(ulong key) => $"{ObjectOf(key):X6}:{Plugins[PluginOf(key)].Name}";

    public string NameOf(ulong key) => Plugins[PluginOf(key)].Name;

    /// <summary>Every plugin in load order, each walked once for the wanted signatures; visit gets the plugin index.
    /// A plugin that cannot be read is reported through broken (name) and skipped.</summary>
    public void Walk(Func<uint, bool>? want, Action<int, EspRecord> visit, Action<string>? broken = null,
        Action<int, int>? progress = null)
    {
        for (var i = 0; i < Plugins.Count; i++)
        {
            progress?.Invoke(i, Plugins.Count);
            var idx = i;
            if (!EspRecords.Walk(Plugins[i].Path, want, r => visit(idx, r))) broken?.Invoke(Plugins[i].Name);
        }
    }

    /// <summary>The five base masters, Skyrim VR's own one and every Creation Club plugin (cc*.esl / cc*.esm) plus _ResourcePack.esl: what
    /// Duke's Missing Assets calls official.</summary>
    public static bool IsOfficial(string name)
    {
        var nm = name.ToLowerInvariant();
        return nm is "skyrim.esm" or "update.esm" or "dawnguard.esm" or "hearthfires.esm" or "dragonborn.esm" or "skyrimvr.esm" or "_resourcepack.esl" ||
               nm.StartsWith("cc", StringComparison.Ordinal) && (nm.Contains(".esl") || nm.Contains(".esm"));
    }
}
