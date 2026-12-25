using System.Reflection;
using System.Text.RegularExpressions;

namespace Concord.Tests;

/// <summary>Every command says here what it does with the player's files. A new command, or a new action of one, is missing
/// from the table and fails the test until somebody has answered the question: does it write into a mod folder, a profile or a
/// setting, and if so, where does it look at the files again right before?
/// What this cannot see: a writer somebody files as Own or Outside, a new option that lets an old action write, and whether
/// the command really calls the method named here. So file a row only after reading what the command writes.</summary>
public static class FreshLookTableTests
{
    private enum Look
    {
        /// <summary>Reads; writes at most its own report.</summary>
        Reads,
        /// <summary>Writes only Concord's own workspace (or takes its lock): notes, decisions, staged files. Nothing the game or
        /// MO2 reads.</summary>
        Own,
        /// <summary>Writes outside the workspace, but no mod folder, profile or setting of the list (an AI app's settings,
        /// a tool's folder, a folder named with --out).</summary>
        Outside,
        /// <summary>Writes a mod folder, a profile, a plugin, a save's folder or a setting: By names what looks again first.</summary>
        Live,
    }

    private static readonly (Look Look, string By, string Commands)[] Table =
    [
        (Look.Live, "SettingsStage.StagedStillFits", "settings set"),
        (Look.Live, "SettingChanges.Apply", "settings change; settings reapply"),
        (Look.Live, "SettingChanges.Undoable", "settings undo"),
        (Look.Live, "HotkeyChanges.Apply", "hotkeys set; hotkeys reapply"),
        (Look.Live, "HotkeyChanges.Exact", "hotkeys undo"),
        (Look.Live, "FreshLook.Demand", "deliver install; bridge install; chronicle install"),
        (Look.Live, "Renames.Stale", "update renames"),
        (Look.Live, "LinkFix.LeaveWorking", "fixit links"),
        (Look.Live, "LinkFix.Undoable", "fixit undo"),
        (Look.Live, "Mo2Edit.Apply", "mo2 set"),
        (Look.Live, "Mo2Edit.Undoable", "mo2 undo"),
        (Look.Live, "Mo2Edit.Token", "wontstart off"),
        (Look.Live, "Mo2Change.ChangedSince", "mo2 rollback"),
        (Look.Live, "InstallQueue.InstallOne", "mo2 queue"),
        (Look.Live, "ItmClean.Plan", "itm apply"),
        (Look.Live, "ItmClean.Undo", "itm undo"),
        (Look.Live, "DarkFace.Check", "darkface apply"),
        (Look.Live, "DarkFace.TakeBack", "darkface undo"),
        (Look.Live, "RecipeWriter.Plan", "recipe apply"),
        (Look.Live, "RecipeWriter.Back", "recipe undo"),
        (Look.Live, "RedoApply.Apply", "redo apply"),
        (Look.Live, "RedoApply.Undo", "redo undo"),
        (Look.Live, "PluginUpdateApply.Apply", "plugin write"),
        (Look.Live, "PluginUpdateApply.Undoable", "plugin undo"),
        (Look.Live, "ClashPatch.Apply", "clashes fix"),
        // the patch is built anew and must be the one the preview showed
        (Look.Live, "LandBack.Apply", "land look"),
        // the preview's fingerprint of the list, then the hash of each patch file right before it is moved; a source mod that changes
        // between the two is not seen
        (Look.Live, "PatchRefresh.Apply", "patches refresh"),
        (Look.Live, "PatchRefresh.Undoable", "patches undo"),
        (Look.Live, "ChronicleCompact.Check", "chronicle compact"),
        (Look.Live, "XfixWrite.Apply", "xfix write"),
        (Look.Live, "XfixWrite.Undoable", "xfix undo"),
        // each run reads the list and its plugins anew, then writes through houseCARL
        (Look.Live, "Program.RunXfix", """
            xfix missing-assets; xfix stacked-duplicates; xfix invalid-keywords; xfix npc-gear-duplicates; xfix z-range;
            xfix relevel; xfix udr; xfix assets; xfix stacked; xfix keywords; xfix gear; xfix zrange
            """),
        (Look.Live, "ReSaver.Clean", "saves clean"),
        (Look.Live, "LiveKeyPreview.Moved", "live key"),
        // the companion plugin asks the open menu again before each value (companion\src\Jobs.cpp, StaleChoices)
        (Look.Live, "Program.RunLive", "live apply"),

        (Look.Own, "", """
            ask answer; assets; audio; bridge build; bridge draft; bridge drop; bridge install-test; bridge migrate;
            bridge use; chronicle build; chronicle draft; chronicle drop; chronicle install-test; chronicle use;
            clashes decide; clashes read; controls; crash loop; crashes verdict; decide answer; decide auto; decide put;
            decide queue; deliver build; deliver install-test; deliver verify; deps; dlls; extract; facts; hccheck; hotkeys;
            ignore add; ignore remove; init; installs import-ric; installs join; inventory; jobs; land pick; ledger import;
            ledger mark-good; ledger record; ledger repair; library decisions; library export; library match; logs keep;
            loot; map; map auto; map draft; map links; map name; map plan; map put; map status; menus; mo2 begin; mo2 end;
            nexus; papyrus lint; patches capture; patches import; patches next; patches plan; patches status; patches track; pin add;
            pin drop; plugin changes; plugin diff; plugin update; profile; rank auto; rank draft; rank propose; rank put;
            records; redo add; redo drop; redo import; report configs; report early; report gameini; report ingame;
            rules off; rules on; settings page; sheet; skyrimnet actions; skyrimnet audit; skyrimnet awareness;
            skyrimnet budget; skyrimnet layers; skyrimnet prompts; skyrimnet recall; skyrimnet triggers; skyrimnet turns;
            skyrimnet usage; skyrimnet world; skyrimnet worldcheck; test export; test record; update accept; update status;
            updates; updates plan; upstream; upstream add; upstream check; upstream import; upstream set; verify;
            workspace fresh
            """),
        (Look.Outside, "", """
            author prepare; bisect cell; bisect objects; catalog add; catalog import; catalog page; catalog refresh;
            companion; companion package; connect; eslifier open; navmesh nvpp; patch-test; perf ab; perf off; perf on;
            perf watch; release art; release package; tools back; tools forget; tools get; tools install; tools newer; tools off; tools on;
            tools open; tools remove; tools set; tools update; workspace remove-data
            """),
        (Look.Reads, "", """
            ask show; ask status; author facts; author verify; bisect; bridge check; bridge status; capabilities;
            catalog history; catalog names; catalog search; catalog status; catalog where; chronicle check;
            chronicle status; clashes mods; clashes status; companion check; cosave; crashes; darkface explain;
            darkface plan; darkface status; deadkeys; decide check; decide show; decide status; deploy; deploy check;
            deploy guard; devbench run; devbench status; dossier; eslifier check; eslifier find; eslifier slots;
            fixit changes; fixit files; fixit list; health fix; health plan; hooks; hotkeys changes; ignore list;
            installs choices; installs gaps; installs show; instances; itm check; itm plan; itm status; keys; land status; launch-check;
            ledger; ledger between; ledger show; ledger since; ledger since-good; library status; lightid; live; live diff;
            live dump; live page; live stop; logs check; logs fix; logs where; lost; map check; map expand; map show; mo2 changes;
            mo2 check; mo2 list; mo2 status; navmesh cells; navmesh check; navmesh diff; navmesh list; navmesh plan;
            navmesh preflight; navmesh show; navmesh status; navmesh why; nexus dependents; nexus find-file; papyrus;
            patches age; patches candidates; patches changes; patches compare; patches facts; patches find; patches fomod; patches local;
            patches order; patches pool; patches review; patches search; patches stash; patches wham; perf explain;
            perf status; pex; pin check; pin list; place; rank check; rank show; rank status; recipe list; recipe plan;
            redo check; redo list; redo show; refs; release check; rules check; rules show; rules status; saves; session;
            settings changes; settings compare; settings export; settings find; setup; status; strings; symptom; takeout;
            test check; test plan; tools list; upstream show; which; xfix changes
            """),
    ];

    private static Dictionary<string, (Look Look, string By)> Entries()
    {
        var all = new Dictionary<string, (Look, string)>();
        foreach (var (look, by, commands) in Table)
            foreach (var c in Regex.Replace(commands, @"\s+", " ").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                Assert.True(all.TryAdd(c, (look, by)), $"'{c}' stands in the table once");
        return all;
    }

    /// <summary>Every command and action there is: the command table, its actions, and the actions only the help names.</summary>
    private static SortedSet<string> All()
    {
        var all = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var c in Concord.Cli.Program.Commands.Keys)
            if (Concord.Cli.Program.Subcommands.TryGetValue(c, out var subs)) all.UnionWith(subs.Select(s => $"{c} {s}"));
            else all.Add(c);
        foreach (var line in Concord.Cli.Program.Usage.Split('\n'))
        {
            if (!line.StartsWith("  ") || line.StartsWith("   ")) continue;
            var parts = Regex.Split(line.Trim(), "   ")[0].Split(" | ", StringSplitOptions.TrimEntries).Select(p => p.Split(' ')).ToList();
            var command = parts[0][0];
            if (!Concord.Cli.Program.Commands.ContainsKey(command) || Concord.Cli.Program.Subcommands.ContainsKey(command)) continue;
            foreach (var word in parts.Select((p, k) => k == 0 ? p.ElementAtOrDefault(1) : p[0]))
                if (word != null && Regex.IsMatch(word, "^[a-z][a-z-]+$") && !Concord.Cli.Program.Commands.ContainsKey(word)) all.Add($"{command} {word}");
        }
        return all;
    }

    [Test]
    public static void Every_command_says_whether_it_writes_and_what_looks_again_first()
    {
        var (all, table) = (All(), Entries());
        var missing = all.Where(c => !table.ContainsKey(c)).ToList();
        Assert.True(missing.Count == 0, "not in the table of FreshLookTableTests: " + string.Join("; ", missing) +
            ". Does it write into a mod folder, a profile or a setting? Then it looks at those files again right before (Concord.Core\\Util\\FreshLook.cs) and is Live here, with the method that looks");
        // a command's own row ("hotkeys", "map") may stand beside its actions
        var gone = table.Keys.Where(c => !all.Contains(c) && !Concord.Cli.Program.Commands.ContainsKey(c)).ToList();
        Assert.True(gone.Count == 0, "in the table, but no command any more: " + string.Join("; ", gone));
    }

    [Test]
    public static void What_looks_again_is_there_and_no_writer_passes_as_a_reader()
    {
        var types = new[] { typeof(Concord.Cli.Program).Assembly, typeof(Concord.Core.Util.FreshLook).Assembly }.SelectMany(a => a.GetTypes()).ToLookup(t => t.Name);
        const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var (readers, unlooked) = (new List<string>(), new List<string>());
        foreach (var (command, (look, by)) in Entries())
        {
            var words = command.Split(' ');
            if (look == Look.Live)
                Assert.True(by.Split('.') is [var type, var method] && types[type].Any(t => t.GetMethods(any).Any(m => m.Name == method)),
                    $"{command}: what looks again, {by}, is not in the code");
            // --apply and --yes are how a preview becomes a change ('changes' only lists, with any option)
            var plain = Concord.Cli.Program.Writes(words);
            var asked = Concord.Cli.Program.Writes([.. words, "--apply"]) || Concord.Cli.Program.Writes([.. words, "--yes"]);
            if (plain && look == Look.Reads) readers.Add(command);
            if (asked && !plain && words is not [_, "changes"] && look is not (Look.Live or Look.Own)) unlooked.Add(command);
        }
        Assert.True(unlooked.Count == 0, "with --apply or --yes these write, the table says they do not: " + string.Join("; ", unlooked));
        Assert.True(readers.Count == 0, "these take the workspace lock (Program.Writes), so they are no readers: " + string.Join("; ", readers));
    }
}
