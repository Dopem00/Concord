using System.Text;
using Concord.Core.Util;

namespace Concord.Core.Verify;

public static partial class LostSettings
{
    private static readonly Dictionary<string, (string One, string Many, string Title, string About)> Words = new()
    {
        [Emptied] = ("thing whose script settings a later plugin has emptied", "things whose script settings a later plugin has emptied",
            "Settings a later plugin has emptied",
            "A script is the small program behind a quest, a line or an object. It gets its settings from the plugins: which person, which item, which marker. Here one plugin fills a setting, a later one leaves it empty, and the script still uses it."),
        [OldPatch] = ("patch older than the mod it was made for", "patches older than the mods they were made for",
            "Patches older than their mod", "A patch holds copies of the mod's records. When the mod is newer, those copies may lack what was added since."),
        [SameName] = ("script name that two mods both use", "script names that two mods both use",
            "Two mods with the same script name", "Quests and dialogue lines have scripts of their own. When two mods give two different scripts the same name, only one of them can work."),
        [Header] = ("plugin whose version number does not fit its records", "plugins whose version number does not fit their records",
            "Plugin version 1.70 with record numbers below 800", "Record numbers below 800 (hexadecimal) are only allowed from plugin version 1.71 on."),
        [WrongType] = ("place where the game refused a script setting", "places where the game refused a script setting",
            "Settings the game refused", "From the script log of the last session: the setting holds something of another type than the script wants."),
    };

    /// <summary>A kind's name with its count: "2 patches older than the mods they were made for".</summary>
    public static string Counted(string kind, int n) => $"{n:N0} {(n == 1 ? Words[kind].One : Words[kind].Many)}";

    public static string Title(string kind) => Words[kind].Title;

    public static string About(string kind) => Words[kind].About;

    /// <summary>The last result, or null: never made, or from a version that wrote it differently.</summary>
    public static LostReport? Load(string stateDir) =>
        Json.Read<LostReport>(FileFor(stateDir)) is { Format: FormatName, Look: not null, Quiet: not null, Rows: not null } r ? r : null;

    private const string NoLog = "Settings the game refused: there is no Papyrus log of the last session (turn Papyrus logging on: concord logs fix papyrus-on).";

    public static int ToLook(LostReport r) => r.Look.Values.Sum();

    public static string Headline(LostReport r) => ToLook(r) == 0
        ? "No script setting emptied by a later plugin, and none of the four related faults" + (r.NotChecked.Count == 0 ? "."
            : $" in what Concord could check. {(r.NotChecked.Count == 1 ? "1 thing was" : $"{r.NotChecked.Count:N0} things were")} not checked{(r.NotChecked.Contains(NoLog) ? ", one of them the settings the game refused: there is no Papyrus log" : "")}.")
        : string.Join(", ", Kinds.Where(k => r.Look.GetValueOrDefault(k) > 0).Select(k => Counted(k, r.Look[k]))) + ".";

    /// <summary>For the short answer: the emptied settings by name, the four smaller faults as one number.</summary>
    public static string Short(LostReport r)
    {
        var (main, rest) = (r.Look.GetValueOrDefault(Emptied), ToLook(r) - r.Look.GetValueOrDefault(Emptied));
        var smaller = $"{rest:N0} smaller {(rest == 1 ? "fault" : "faults")} in scripts and patches (old patches, script names used twice, settings the game refused)";
        return main == 0 ? $"{smaller}." :
            $"{Counted(Emptied, main)}: for example, a quest can get stuck there, or a reward never comes.{(rest > 0 ? $" Also {smaller}." : "")}";
    }

    /// <summary>What the player can do about a kind, for Fix it.</summary>
    public static string Advice(string kind) => kind switch
    {
        Emptied => "Each one names the mod that filled the setting and the one that emptied it. Look for a newer version of the emptying mod, or for a patch for the two. If there is none, tell the author of the emptying mod.",
        OldPatch => "Look on the patch's page for a version made for the mod you have now.",
        SameName => "Look for a patch for the two mods, or choose which of them you keep.",
        Header => "Look for a newer version. If there is none, tell the author.",
        _ => "Tell the author of the mod that is named, and send the line from the log.",
    };

    public static string Render(LostReport r)
    {
        var sb = new StringBuilder("# Lost script settings and related faults\n\n");
        sb.Append(Headline(r)).Append("\n\n");
        foreach (var kind in Kinds)
        {
            var rows = r.Rows.Where(x => x.Kind == kind).ToList();
            var (look, quiet) = (r.Look.GetValueOrDefault(kind), r.Quiet.GetValueOrDefault(kind));
            if (look + quiet == 0) continue;
            sb.Append($"## {Title(kind)}\n\n{About(kind)}\n\n{look:N0} to look at{(quiet > 0 ? $", {quiet:N0} most likely fine" : "")}.\n\n");
            foreach (var x in rows)
            {
                sb.Append($"### {(x.Look ? "" : "Most likely fine: ")}{x.What}\n\n{x.Say}\n\nWhat to do: {x.Todo}\n\n");
                sb.Append($"- Mod: {x.Mod}{(x.Url != null ? $" - {x.Url}" : "")}\n");
                if (x.OtherMod != null) sb.Append($"- The other mod: {x.OtherMod}{(x.OtherUrl != null ? $" - {x.OtherUrl}" : "")}\n");
                if (x.Record != null) sb.Append($"- Record: {x.Record}{(x.Script != null ? $", script {x.Script}" : "")}\n");
                foreach (var m in x.More) sb.Append($"- {m}\n");
                sb.Append('\n');
            }
            if (look + quiet > rows.Count) sb.Append($"{look + quiet - rows.Count:N0} more are counted here but not listed.\n\n");
        }
        if (r.NotChecked.Count > 0)
            sb.Append("## Not checked\n\n").Append(string.Concat(r.NotChecked.Take(40).Select(m => $"- {m}\n")))
                .Append(r.NotChecked.Count > 40 ? $"- and {r.NotChecked.Count - 40:N0} more\n\n" : "\n");
        sb.Append("Only the version of a record that the game uses is judged. A script that a later plugin takes off a record completely is not listed here.\n");
        return sb.ToString();
    }
}
