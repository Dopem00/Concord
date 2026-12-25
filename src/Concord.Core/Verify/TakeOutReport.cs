using System.Text;

namespace Concord.Core.Verify;

/// <summary>One plugin of the mod. Leaves = the game no longer has it when the mod is off; StaysFrom = who else has a file
/// of that name (then the game goes on with that copy).</summary>
public sealed record TakeOutPlugin(string Name, bool Active, bool Leaves, string? StaysFrom);

/// <summary>A plugin that stays on and cannot load without the mod: Needs = the missing master(s), Through = the plugin
/// in between when it does not name the mod itself, Kind = "plugin", "patch" or "made by a tool".</summary>
public sealed record TakeOutNeed(string Plugin, string Mod, List<string> Needs, string? Through, string Kind);

/// <summary>Another mod that leans on the mod's scripts or program files. Hard = it stops working (not only a mention).</summary>
public sealed record TakeOutLean(string Mod, string What, int Count, List<string> Examples, bool Hard);

/// <summary>Files by who has them then, or by kind.</summary>
public sealed record TakeOutFiles(string Name, int Count, List<string> Examples);

/// <summary>A line of another mod's settings file that names the mod: Names = the plugin or record name it holds.</summary>
public sealed record TakeOutLine(string File, string Mod, int Line, string Text, string Names);

/// <summary>One of the mod's scripts in the save: Used = how many things carry it; Running, Waiting, Paused = calls the
/// save holds in the middle of running, queued or suspended.</summary>
public sealed record TakeOutScript(string Name, long Used, long Running, long Waiting, long Paused);

/// <summary>Records of one kind the save keeps something about: Count, and the first names.</summary>
public sealed record TakeOutThings(string Kind, int Count, List<string> Names);

/// <summary>A block of the SKSE save file that looks like the mod's: File = its program file holding the same id,
/// AlsoIn = other mods' program files that hold it too (then it may be theirs).</summary>
public sealed record TakeOutBlock(string Id, long Bytes, string File, List<string> AlsoIn);

public sealed class TakeOutSave
{
    public string File { get; set; } = "";
    public string Written { get; set; } = "";
    /// <summary>The save could be opened at all.</summary>
    public bool Opened { get; set; }
    /// <summary>Everything this report looks for in a save could be read.</summary>
    public bool Complete { get; set; }
    /// <summary>The mod's plugins that are in the save's own plugin list.</summary>
    public List<string> Plugins { get; set; } = [];
    /// <summary>yes = made while the mod's plugins were off, no = made with one of them on, unknown = the mod has no
    /// plugin of its own, so the save does not tell.</summary>
    public string MadeWithout { get; set; } = "unknown";
    public List<TakeOutScript> Scripts { get; set; } = [];
    /// <summary>The mod's scripts the save only has a definition of, used by nothing.</summary>
    public List<string> ScriptsOnlyListed { get; set; } = [];
    public List<TakeOutThings> Quests { get; set; } = [];
    public List<TakeOutThings> Items { get; set; } = [];
    public List<TakeOutThings> Changed { get; set; } = [];
    /// <summary>Records of the mod the save points at without a change of their own (items left out).</summary>
    public int Mentioned { get; set; }
    /// <summary>Scripts of the game or of other mods that hang on records of this mod.</summary>
    public List<NameCount> OthersScripts { get; set; } = [];
    public long StorageValues { get; set; }
    public long StorageBytes { get; set; }
    public List<TakeOutBlock> Blocks { get; set; } = [];

    public bool Found => Scripts.Count + ScriptsOnlyListed.Count + Quests.Count + Items.Count + Changed.Count + Mentioned +
        OthersScripts.Count + Blocks.Count > 0 || StorageValues > 0;
}

public sealed class TakeOutReport
{
    public string Mod { get; set; } = "";
    public string Taken { get; set; } = "";
    public bool Enabled { get; set; }
    /// <summary>nothing, leaves, do-not; none when no save (or not enough of it) could be read.</summary>
    public string Answer { get; set; } = "none";
    public string AnswerLine { get; set; } = "";
    /// <summary>Why the start or another mod needs it, one sentence each.</summary>
    public List<string> Blockers { get; set; } = [];
    public List<TakeOutPlugin> Plugins { get; set; } = [];
    public List<TakeOutNeed> Needs { get; set; } = [];
    public List<TakeOutLean> Leans { get; set; } = [];
    /// <summary>Mods whose name reads like a patch for this one; a guess by name.</summary>
    public List<string> PatchesByName { get; set; } = [];
    /// <summary>Files that then come from another mod, by that mod.</summary>
    public List<TakeOutFiles> Replaced { get; set; } = [];
    /// <summary>Files nobody else has, by kind.</summary>
    public List<TakeOutFiles> Gone { get; set; } = [];
    public List<TakeOutLine> Lines { get; set; } = [];
    public int LinesTotal { get; set; }
    public TakeOutSave? Save { get; set; }
    public List<string> NotRead { get; set; } = [];
    public List<string> NotChecked { get; set; } = [];

    /// <summary>The report as text (state\takeout\MOD.md).</summary>
    public string Render()
    {
        var sb = new StringBuilder();
        void L(string t = "") => sb.Append(t).Append('\n');
        void Part(string head, IEnumerable<string> rows)
        {
            var all = rows.ToList();
            if (all.Count == 0) return;
            L(); L("## " + head); L();
            foreach (var x in all.Take(40)) L("- " + x);
            if (all.Count > 40) L($"- and {all.Count - 40} more (in the .json beside this file)");
        }
        static string More(int count, List<string> names) => string.Join(", ", names) + (count > names.Count ? ", ..." : "");
        L($"# Take out: {Mod}");
        L();
        L($"**{AnswerLine}**");
        L();
        L(Enabled ? "The mod is on. Nothing was changed: this is a preview." : "The mod is off already. This shows what is left of it.");
        foreach (var b in Blockers) L("- " + b);
        Part("Its plugins", Plugins.Select(p => $"{p.Name}{(p.Active ? "" : " (not active)")}{(p.StaysFrom != null ? $": stays, from {p.StaysFrom}" : "")}"));
        Part("Plugins that need it", Needs.Select(n => $"{n.Plugin} ({n.Mod}), {n.Kind}: needs {string.Join(", ", n.Needs)}{(n.Kind == "made by a tool" ? "; make it again after the change" : "")}"));
        Part("Mods that lean on it", Leans.Select(x => $"{x.Mod}: {x.What} ({x.Count}: {More(x.Count, x.Examples)})"));
        Part("Patches for it, going by their names", PatchesByName);
        Part("Files that then come from another mod", Replaced.Select(x => $"{x.Name}: {x.Count} (for example {x.Examples[0]})"));
        Part("Files nobody else has", Gone.Select(x => $"{x.Name}: {x.Count} (for example {x.Examples[0]})"));
        Part($"Lines of other mods that name it ({LinesTotal})", Lines.Select(x => $"{x.File}:{x.Line} ({x.Mod}) names {x.Names}"));
        if (Save is { } s)
        {
            L(); L($"## The save {s.File}"); L();
            if (!s.Opened) L("It could not be read.");
            else
            {
                if (s.Plugins.Count > 0) L($"- It was made with {string.Join(", ", s.Plugins)}. {TakeOut.ContentMissing}");
                else if (s.MadeWithout == "yes") L("- It was made without this mod's plugins.");
                if (!s.Found) L(s.Complete ? "- Nothing of this mod was found in it." : "- Nothing of this mod was found in the part that could be read.");
            }
            Part("Its scripts in the save", s.Scripts.Select(x => $"{x.Name}: on {x.Used} thing{(x.Used == 1 ? "" : "s")}{Calls(x)}"));
            Part("Its scripts the save only lists", s.ScriptsOnlyListed);
            foreach (var (head, rows) in new[] { ("Its quests", s.Quests), ("Its items the save knows", s.Items), ("Its other records with a change", s.Changed) })
                Part(head, rows.Select(x => $"{x.Kind}: {x.Count} ({More(x.Count, x.Names)})"));
            Part("More in the save", Others(s));
        }
        Part("Could not be read", NotRead);
        Part("Not checked", NotChecked);
        return sb.ToString();
    }

    private static IEnumerable<string> Others(TakeOutSave s)
    {
        if (s.Mentioned > 0) yield return $"{s.Mentioned} more of its records are mentioned.";
        if (s.OthersScripts.Count > 0)
            yield return $"Scripts from elsewhere on its records: {string.Join(", ", s.OthersScripts.Take(5).Select(x => $"{x.Name} ({x.Count})"))}{(s.OthersScripts.Count > 5 ? ", ..." : "")}.";
        if (s.StorageValues > 0) yield return $"{s.StorageValues} stored values on its records ({s.StorageBytes} bytes).";
        foreach (var b in s.Blocks)
            yield return $"The SKSE file has a block \"{b.Id}\" ({b.Bytes} bytes) that looks like {b.File}'s{(b.AlsoIn.Count > 0 ? $"; {b.AlsoIn[0]}{(b.AlsoIn.Count > 1 ? $" and {b.AlsoIn.Count - 1} more" : "")} may own it too" : "")}.";
    }

    private static string Calls(TakeOutScript x)
    {
        var l = new List<string>();
        if (x.Running > 0) l.Add($"{x.Running} running");
        if (x.Waiting > 0) l.Add($"{x.Waiting} waiting");
        if (x.Paused > 0) l.Add($"{x.Paused} paused");
        return l.Count > 0 ? "; calls: " + string.Join(", ", l) : "";
    }
}
