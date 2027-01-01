using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Concord.Core.Formats;
using Concord.Core.Work;

namespace Concord.Core.Clash;

// Record clashes: the shapes every part shares. No logic beyond names and counts lives here.
//   ClashIndex / ClashChains  fill  ClashPlugin, ClashHead, ClashLink, ClashChain, ClashProblem
//   ClashFields / ClashRules  fill  ClashField, ClashRow
//   ClashReport               fills ClashCard, ClashModSummary, ClashSummary
// The state files are written through Util.Json, so every property is snake_case in the file (WantedKnown = wanted_known)
// and a null is left out.

// ---------------------------------------------------------------- the index (in memory, never written to state\)

/// <summary>One active plugin, at its place in the load order.</summary>
/// <param name="Index">Its number in ClashIndex.Plugins: 0 is loaded first. Not the number in the FormID.</param>
/// <param name="Mod">The MO2 mod whose copy of the file is used, or VirtualData.GameLayer / OverwriteLayer.</param>
/// <param name="Light">ESL-flagged or .esl: its own records have three hex digits (FE + plugin + 3).</param>
/// <param name="Localized">Its names and texts are numbers into its string files (IClashSource.Text).</param>
/// <param name="Masters">The master names in the file's order.</param>
/// <param name="MasterIndexes">The same masters as Index, -1 for one that is not loaded before this plugin.</param>
/// <param name="Hash">Of the whole file's content; "" when it could not be read.</param>
/// <param name="Checked">False: cut off or unreadable. It has no links in any chain and is named in NotChecked.</param>
public sealed record ClashPlugin(int Index, string Name, string Mod, string Path, bool Light, bool Localized,
    string[] Masters, int[] MasterIndexes, long Size, string Hash, int Records, bool Checked);

/// <summary>One record header, 32 bytes, as it is in the file: FormIds are the plugin's own (master number in the high
/// byte), so a plugin that moves in the load order keeps its cached headers. IClashSource.Resolve makes the key.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct ClashHead(uint FormId, uint Sig, uint Flags, uint Offset, uint Size, uint Parent, uint World, int Group)
{
    // Offset: of the record header in the file; the body is Size bytes from Offset + 24.
    // Parent: the cell (Group 6, 8 persistent, 9 temporary) or the dialogue topic (Group 7) it sits in, 0 for none.
    // World: the worldspace it sits in, 0 for an interior or no cell.
    public bool Deleted => (Flags & EspRecord.FlagDeleted) != 0;
    public bool InitiallyDisabled => (Flags & EspRecord.FlagInitiallyDisabled) != 0;
    public bool Compressed => (Flags & EspRecord.FlagCompressed) != 0;
    public string Type => EspRecords.SigName(Sig);
}

/// <summary>One plugin's version of a record. Plugin is ClashPlugin.Index.</summary>
public readonly record struct ClashLink(int Plugin, ClashHead Head);

/// <summary>A record found in two or more plugins: Links in load order, the first made it or changed it first, the last is
/// used in the game. Key is the load-order key (XfixLoadOrder.Key: plugin index and object id), good for this load order only;
/// what is written to a file is the Id text.</summary>
public sealed record ClashChain(ulong Key, ClashLink[] Links)
{
    public ClashLink Winner => Links[^1];
    public string Type => Links[^1].Head.Type;
}

/// <summary>Something the page has to name as "not checked": Plugin, its mod and why in plain words. Records: how many
/// records it is about, null for the whole plugin.</summary>
public sealed record ClashProblem(string Plugin, string Mod, string Why, int? Records = null);

/// <summary>What the rules read from. ClashIndex implements it; a rule test can hand in its own small one.
/// Every member may be called from many threads.</summary>
public interface IClashSource
{
    IReadOnlyList<ClashPlugin> Plugins { get; }

    /// <summary>A FormID as stored in plugin -> its load-order key, or XfixLoadOrder.None (0, or a master not loaded).
    /// Use this one, not XfixLoadOrder.Resolve: it also handles the three-digit ids of light plugins.</summary>
    ulong Resolve(int plugin, uint raw);

    /// <summary>"0354EE:Skyrim.esm": six digits and the plugin that made the record. houseCARL's form, and the id in every
    /// state file and decision.</summary>
    string Id(ulong key);

    /// <summary>What the player calls the record: its name, else its Editor ID, or null when it has neither.</summary>
    string? Name(ulong key) => null;

    /// <summary>The 8 digits xEdit shows: 000354EE, FE00A812.</summary>
    string FormId(ulong key);

    /// <summary>The record with its body unpacked, or null when it cannot be read (the reason is then in NotChecked: treat the
    /// record as not checked, never as empty).</summary>
    EspRecord? Read(ClashLink link);

    /// <summary>A localized plugin's text by its number: "" for 0, null when no string file has it.</summary>
    string? Text(int plugin, uint stringId);

    IReadOnlyCollection<ClashProblem> NotChecked { get; }

    // ---- what a card tells about a record: other records it points at. A source without them gives a shorter story.

    /// <summary>The version of a record the game uses, also of one that only one plugin has; null when there is none.</summary>
    ClashLink? Find(ulong key) => null;

    /// <summary>Every plugin's version of a record, in load order. Empty when there is none.</summary>
    ClashLink[] All(ulong key) => [];

    /// <summary>The records of one kind in one plugin.</summary>
    IEnumerable<ClashLink> OfType(int plugin, string type) => [];
}

// ---------------------------------------------------------------- verdicts

/// <summary>Worst last, so the verdict of a record is the Max of its fields.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ClashVerdict>))]
public enum ClashVerdict
{
    [JsonStringEnumMemberName("harmless")] Harmless,
    [JsonStringEnumMemberName("wanted")] Wanted,
    [JsonStringEnumMemberName("look")] Look,
}

/// <summary>Which half of Wanted (counted apart on the page).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ClashWanted>))]
public enum ClashWanted
{
    /// <summary>By a patch or tool that knows the mod.</summary>
    [JsonStringEnumMemberName("known")] Known,
    /// <summary>Both mods changed it and the later one is used. A record with both kinds of field counts here.</summary>
    [JsonStringEnumMemberName("both")] Both,
}

[JsonConverter(typeof(JsonStringEnumConverter<ClashSide>))]
public enum ClashSide
{
    /// <summary>A later plugin changed what the picked mod had set.</summary>
    [JsonStringEnumMemberName("loses")] Loses,
    /// <summary>The picked mod changed what an earlier mod had set.</summary>
    [JsonStringEnumMemberName("wins")] Wins,
}

[JsonConverter(typeof(JsonStringEnumConverter<ClashHow>))]
public enum ClashHow
{
    /// <summary>The value from before the mod is back.</summary>
    [JsonStringEnumMemberName("undone")] Undone,
    /// <summary>A third value.</summary>
    [JsonStringEnumMemberName("replaced")] Replaced,
    /// <summary>A list: some of the mod's entries are missing, or some it took out are back.</summary>
    [JsonStringEnumMemberName("part")] Part,
    /// <summary>The later plugin deletes the record or switches it off.</summary>
    [JsonStringEnumMemberName("removed")] Removed,
}

// ---------------------------------------------------------------- one record: a line of state\record-clashes\<mod>.jsonl

/// <summary>One lost field of a record.</summary>
public sealed class ClashField
{
    /// <summary>The field's place in the record: "DATA", "PSDT+0" (byte offset), "KWDA", "flags", "VMAD". For lane code, not
    /// for the page. "*" is the whole record (rule 1 on a rebuilt record).</summary>
    public string Field { get; set; } = "";
    /// <summary>The words on the page: "Start and length".</summary>
    public string Label { get; set; } = "";
    /// <summary>The field group rule 8 looks at: "where it stands".</summary>
    public string Group { get; set; } = "";
    public ClashHow How { get; set; }
    public ClashVerdict Verdict { get; set; }
    /// <summary>Set only when Verdict is Wanted.</summary>
    public ClashWanted? Wanted { get; set; }
    /// <summary>The row of the design's rule table that decided, 1-14.</summary>
    public int Rule { get; set; }
    /// <summary>The reason shown.</summary>
    public string Why { get; set; } = "";
    /// <summary>The plugin that set the value used now.</summary>
    public string By { get; set; } = "";
    /// <summary>The three columns, ready to show. On a wins row Mine is the earlier mod's value and Now the picked mod's.</summary>
    public string Before { get; set; } = "";
    public string Mine { get; set; } = "";
    public string Now { get; set; } = "";
    /// <summary>A list: the entries the mod added that are gone, and those it took out that are back.</summary>
    public List<string>? LostAdded { get; set; }
    public List<string>? LostRemoved { get; set; }
}

/// <summary>One record that lost something. A record can have one Loses row, and one Wins row per earlier mod.</summary>
public sealed class ClashRow
{
    /// <summary>IClashSource.Id: "0354EE:Skyrim.esm".</summary>
    public string Id { get; set; } = "";
    /// <summary>IClashSource.FormId: the 8 digits xEdit shows.</summary>
    public string FormId { get; set; } = "";
    /// <summary>"REFR".</summary>
    public string Type { get; set; } = "";
    public string? EditorId { get; set; }
    public string? Name { get; set; }
    public ClashSide Side { get; set; }
    /// <summary>The worst verdict of its fields.</summary>
    public ClashVerdict Verdict { get; set; }
    public ClashWanted? Wanted { get; set; }
    /// <summary>ClashCard.Id of the card it is on.</summary>
    public string Card { get; set; } = "";
    /// <summary>The picked mod's plugin (the last of its plugins that has the record).</summary>
    public string Mine { get; set; } = "";
    /// <summary>On a wins row: the earlier mod that lost.</summary>
    public string? OtherMod { get; set; }
    /// <summary>The plugin whose version is used in the game.</summary>
    public string Winner { get; set; } = "";
    /// <summary>The plugin Before was read from (null: the picked mod made the record).</summary>
    public string? BeforeFrom { get; set; }
    /// <summary>Every plugin with this record, in load order.</summary>
    public List<string> Chain { get; set; } = [];
    public List<ClashField> Fields { get; set; } = [];
    /// <summary>Of before, mine and now: a stored decision counts only while this is the same.</summary>
    public string Fingerprint { get; set; } = "";
    /// <summary>"mine" | "fine" | "later", null when nothing was decided.</summary>
    public string? Decision { get; set; }
    /// <summary>There is a decision, but one of the three values changed since.</summary>
    public bool? DecisionChanged { get; set; }
    /// <summary>Null when "Put it back" can write it; otherwise the reason in plain words.</summary>
    public string? CannotFix { get; set; }
    /// <summary>The plugin whose version is used, when it is a patch built on two or more of the mods that have this record.</summary>
    public string? DecidedBy { get; set; }
    /// <summary>The record as a player would tell it. Null in files from before 0.2.1's last repair.</summary>
    public ClashTale? Tale { get; set; }
}

/// <summary>What a card says about one record, for somebody who plays and does not make mods: no record types, no IDs.</summary>
public sealed class ClashTale
{
    /// <summary>What it is and where: "A spot near Riverwood where people lean on a railing".</summary>
    public string What { get; set; } = "";
    /// <summary>What the two mods did with it.</summary>
    public string Happened { get; set; } = "";
    /// <summary>What the player would see in the game. Unknown: Concord says that it does not know.</summary>
    public string Notice { get; set; } = "";
    /// <summary>"leave", "mine" (put it back) or "patch" (look for a patch for both mods).</summary>
    public string Advice { get; set; } = "";
    public string AdviceWhy { get; set; } = "";
}

// ---------------------------------------------------------------- state\record-clashes.summary.json

/// <summary>What the page shows as one card: one later plugin and one kind of record.</summary>
public sealed class ClashCard
{
    /// <summary>"side|verdict|plugin|type", unique inside its mod: "loses|look|More idle markers.esp|PACK".</summary>
    public string Id { get; set; } = "";
    public ClashSide Side { get; set; }
    public ClashVerdict Verdict { get; set; }
    public ClashWanted? Wanted { get; set; }
    /// <summary>The other plugin: on the loses side the one that took it, on the wins side the one that lost.</summary>
    public string Plugin { get; set; } = "";
    public string Mod { get; set; } = "";
    public string Type { get; set; } = "";
    /// <summary>The words for Type: "AI schedules".</summary>
    public string Kind { get; set; } = "";
    public int Records { get; set; }
    /// <summary>One or two short sentences: what happened.</summary>
    public string Why { get; set; } = "";
    /// <summary>1 can break something, 2 gameplay, 3 looks and names. Cards are stored in the order to show them.</summary>
    public int Tier { get; set; }
    /// <summary>Goes into the "Small ones" row of its kind.</summary>
    public bool Small { get; set; }
    /// <summary>How many of its records "Put it back" can write, and why not the others (null when all).</summary>
    public int Fixable { get; set; }
    public string? CannotFix { get; set; }
    /// <summary>The story of the whole card: its one record's, or what its records have in common.</summary>
    public ClashTale? Tale { get; set; }
    /// <summary>A few record ids for a short answer.</summary>
    public List<string> Examples { get; set; } = [];
}

/// <summary>Records per verdict, each record once. Wanted = WantedKnown + WantedBoth.</summary>
public sealed class ClashCounts
{
    public int Look { get; set; }
    public int Wanted { get; set; }
    public int WantedKnown { get; set; }
    public int WantedBoth { get; set; }
    public int Harmless { get; set; }
    public int LookCards { get; set; }
}

/// <summary>One picked mod.</summary>
public sealed class ClashModSummary
{
    public string Mod { get; set; } = "";
    public List<string> Plugins { get; set; } = [];
    /// <summary>Its records that a plugin outside the mod has too.</summary>
    public int Shared { get; set; }
    public ClashCounts Loses { get; set; } = new();
    public ClashCounts Wins { get; set; } = new();
    public List<ClashCard> Cards { get; set; } = [];
    /// <summary>The file with its rows, under state\: "record-clashes/AI Overhaul SSE.jsonl".</summary>
    public string Rows { get; set; } = "";
    /// <summary>ClashCache.VerdictKey when it was judged; null: judge again next time.</summary>
    public string? Key { get; set; }
    public string Taken { get; set; } = "";
}

/// <summary>state\record-clashes.summary.json.</summary>
public sealed class ClashSummary
{
    public string Format { get; set; } = "concord-record-clashes/1";
    public string Taken { get; set; } = "";
    public string Profile { get; set; } = "";
    public int RuleVersion { get; set; }
    /// <summary>The whole list: active plugins, record headers read, different records, records in 2+ and in 3+ plugins.</summary>
    public int Plugins { get; set; }
    public int Records { get; set; }
    public int Different { get; set; }
    public int Shared { get; set; }
    public int SharedByThree { get; set; }
    /// <summary>ClashIndex.ListKey. Another value now means the list changed since: "Read again".</summary>
    public string ListKey { get; set; } = "";
    public List<ClashModSummary> Mods { get; set; } = [];
    public List<ClashProblem> NotChecked { get; set; } = [];
    /// <summary>ModGroup lines that could not be read (named, not guessed at).</summary>
    public List<string> ModGroupProblems { get; set; } = [];
}

/// <summary>Where the files are.</summary>
public static class ClashFiles
{
    public static string Summary(Workspace ws) => Path.Combine(ws.StateDir, "record-clashes.summary.json");
    public static string RowsDir(Workspace ws) => Path.Combine(ws.StateDir, "record-clashes");
    public static string Rows(Workspace ws, string mod) => Path.Combine(RowsDir(ws), RowsName(mod));
    /// <summary>The header cache; safe to delete.</summary>
    public static string Cache(Workspace ws) => Path.Combine(ws.CacheDir, "record-clashes.bin");

    /// <summary>The mod's name, or for one that is no file name ("&lt;overwrite&gt;") a cleaned name and a short hash.</summary>
    public static string RowsName(string mod)
    {
        var clean = string.Concat(mod.Select(c => c < 32 || "<>:\"/\\|?*".Contains(c) ? '_' : c)).TrimEnd(' ', '.');
        return (clean == mod ? mod : $"{clean}-{Util.Hashing.Lines([mod])[..8]}") + ".jsonl";
    }
}
