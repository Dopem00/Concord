using System.Text;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Lane fix022: a mod turned on or off together with its plugins as one change (mo2 set --with-plugins), and the
/// list to pick from (mo2 list).</summary>
public static class Fix022SwitchTests
{
    private static readonly HashSet<string> None = [];

    private static (string Root, string Profile) Lists(string name, string mods, string plugins, string? order)
    {
        var root = Path.Combine(Path.GetTempPath(), "concord-test-fix022-" + name + "-" + Guid.NewGuid().ToString("N")[..8]);
        var profile = Path.Combine(root, "profiles", "P");
        Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(profile, "modlist.txt"), mods);
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), plugins);
        if (order != null) File.WriteAllText(Path.Combine(profile, "loadorder.txt"), order);
        return (root, profile);
    }

    private static string Text(Mo2EditPlan p, string file) => Encoding.UTF8.GetString(p.Files[file]);

    [Test]
    public static void Mod_off_with_plugins_is_one_change_and_undo_puts_all_back()
    {
        var (root, profile) = Lists("off", "# MO2\r\n+Lanterns\r\n+Patches\r\n-Old\r\n", "# MO2\r\n*Base.esm\r\n*Lantern.esp\r\n*LanternExtra.esp\r\n*Patch.esp\r\n",
            "Base.esm\r\nLantern.esp\r\nLanternExtra.esp\r\nPatch.esp\r\n");
        try
        {
            var before = Mo2Change.Lists.ToDictionary(f => f, f => File.ReadAllBytes(Path.Combine(profile, f)));
            var p = Mo2Edit.PlanWithPlugins(profile, "lanterns", false, _ => ["Lantern.esp", "LanternExtra.esp"], _ => null,
                x => x == "Patch.esp" ? ["Lantern.esp"] : []);
            Assert.Equal("Lanterns", p.Name, "the name as the list has it");
            Assert.Contains("off together with its plugins \"Lantern.esp\", \"LanternExtra.esp\"", p.Lines[0], "both in one line (the History line)");
            Assert.Contains("until you untick \"Patch.esp\" too: it needs", p.Warnings[0], "who still needs them");
            Assert.Equal("# MO2\r\n*Base.esm\r\nLantern.esp\r\nLanternExtra.esp\r\n*Patch.esp\r\n", Text(p, "plugins.txt"), "unticked, no line taken out");
            Assert.Equal("# MO2\r\n-Lanterns\r\n+Patches\r\n-Old\r\n", Text(p, "modlist.txt"), "the mod off");
            var lockFile = Path.Combine(root, "MO2_WRITE.lock");
            var (state, backups, ledger) = (Path.Combine(root, "ws", "state"), Path.Combine(root, "ws", "backups", "mo2"), Path.Combine(root, "ws", "ledger", "changes.jsonl"));
            var now = new DateTime(2026, 12, 22, 20, 0, 0);
            var s = Mo2Edit.Apply(p, state, backups, ledger, profile, lockFile, "test", p.Lines[0], None, "user", now);
            Assert.True(File.ReadAllText(Path.Combine(profile, "plugins.txt")).Contains("\r\nLantern.esp"), "written");
            Assert.Equal(1, Ledger.Read(ledger).Count, "one History line for both lists");
            Mo2Edit.Undo(state, backups, ledger, s.Id, lockFile, "test", None, "user", now.AddMinutes(1));
            foreach (var (f, b) in before) Assert.True(b.SequenceEqual(File.ReadAllBytes(Path.Combine(profile, f))), f + " as it was, byte for byte");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public static void A_plugin_another_mod_has_too_stays_ticked()
    {
        var (root, profile) = Lists("stay", "+Fix\n+Main\n", "*Main.esp\n*Fix.esp\n", null);
        try
        {
            var p = Mo2Edit.PlanWithPlugins(profile, "Fix", false, _ => ["Main.esp", "Fix.esp"], x => x == "Main.esp" ? "the mod \"Main\"" : null);
            Assert.Equal("*Main.esp\nFix.esp\n", Text(p, "plugins.txt"), "only its own plugin");
            Assert.Contains("\"Main.esp\" stays ticked: the mod \"Main\" has", string.Join("|", p.Lines), "and says why");
            p = Mo2Edit.PlanWithPlugins(profile, "Fix", false, _ => ["Main.esp"], _ => "the mod \"Main\"");
            Assert.False(p.Files.ContainsKey("plugins.txt"), "nothing to untick: plugins.txt is not written");
            p = Mo2Edit.PlanWithPlugins(profile, "Fix", false, _ => [], _ => null);
            Assert.Contains("no plugins", p.Lines[1], "a mod without plugins");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public static void Mod_on_ticks_listed_plugins_and_adds_new_ones_masters_first()
    {
        // the last lines have no line end: the added ones must not join them
        var (root, profile) = Lists("on", "-New\n+Main\n", "*Base.esm\n*Main.esp\nListed.esp", "Base.esm\nMain.esp\nListed.esp");
        try
        {
            var masters = new Dictionary<string, IReadOnlyList<string>>
            {
                ["A.esp"] = ["Skyrim.esm", "Z.esp", "New.esm"], ["Z.esp"] = ["Gone.esm", "Main.esp"], ["New.esm"] = ["Skyrim.esm"], ["Listed.esp"] = [],
            };
            var p = Mo2Edit.PlanWithPlugins(profile, "New", true, _ => ["A.esp", "Listed.esp", "New.esm", "Z.esp"], _ => null, x => masters.GetValueOrDefault(x));
            Assert.Equal("*Base.esm\n*New.esm\n*Main.esp\n*Listed.esp\n*Z.esp\n*A.esp\n", Text(p, "plugins.txt"), "the master after the last master, Z before A that needs it");
            Assert.Equal("Base.esm\nNew.esm\nMain.esp\nListed.esp\nZ.esp\nA.esp\n", Text(p, "loadorder.txt"), "loadorder.txt the same, without ticks");
            Assert.Equal(1, p.Warnings.Count, "one warning: " + string.Join("|", p.Warnings));
            Assert.Contains("until your list has \"Gone.esm\"", p.Warnings[0], "the master nobody has");
            Assert.Contains("You can move it afterwards", p.Lines[1], "says where new ones go");
            // a list with no master yet: before the first plugin
            File.WriteAllText(Path.Combine(profile, "plugins.txt"), "# MO2\n*Main.esp\n");
            p = Mo2Edit.PlanWithPlugins(profile, "New", true, _ => ["New.esm"], _ => null);
            Assert.Equal("# MO2\n*New.esm\n*Main.esp\n", Text(p, "plugins.txt"), "a first master");
            File.WriteAllText(Path.Combine(profile, "plugins.txt"), "");
            p = Mo2Edit.PlanWithPlugins(profile, "New", true, _ => ["New.esm", "A.esp"], _ => null);
            Assert.Equal("*New.esm\r\n*A.esp\r\n", Text(p, "plugins.txt").Replace("\r\n", "\n").Replace("\n", "\r\n"), "an empty list");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>The missing master that is turned on ("Skyrim won't start": Turn on Better Doors) stood behind the plugin that needs it.</summary>
    [Test]
    public static void A_new_plugin_never_stands_behind_one_that_needs_it()
    {
        var (root, profile) = Lists("early", "-Better Doors\n+Dark Doors\n", "*Base.esm\n*Road.esp\n*DarkDoors.esp\n*Last.esp\n", "Base.esm\nRoad.esp\nDarkDoors.esp\nLast.esp\n");
        try
        {
            var masters = new Dictionary<string, IReadOnlyList<string>> { ["DarkDoors.esp"] = ["Skyrim.esm", "BetterDoors.esp"], ["BetterDoors.esp"] = ["Skyrim.esm"], ["Last.esp"] = ["BetterDoors.esp"] };
            Mo2EditPlan On(params string[] plugins) => Mo2Edit.PlanWithPlugins(profile, "Better Doors", true, _ => plugins, _ => null, x => masters.GetValueOrDefault(x));
            var p = On("BetterDoors.esp", "Extra.esp");
            Assert.Equal("*Base.esm\n*Road.esp\n*BetterDoors.esp\n*DarkDoors.esp\n*Last.esp\n*Extra.esp\n", Text(p, "plugins.txt"), "before the first that needs it; the other one at the end");
            Assert.Equal("Base.esm\nRoad.esp\nBetterDoors.esp\nDarkDoors.esp\nLast.esp\nExtra.esp\n", Text(p, "loadorder.txt"), "loadorder.txt the same");
            Assert.Contains("\"BetterDoors.esp\" stands before \"DarkDoors.esp\", which needs it.", string.Join("|", p.Lines), "says so");
            // its own master stands behind the one that needs it: after its master, which nothing can put right here
            masters["BetterDoors.esp"] = ["Last.esp"];
            Assert.Equal("*Base.esm\n*Road.esp\n*DarkDoors.esp\n*Last.esp\n*BetterDoors.esp\n", Text(On("BetterDoors.esp"), "plugins.txt"), "never before its own master");
            // listed already, without a tick: it keeps its place, and the preview says that it is the wrong one
            masters["BetterDoors.esp"] = [];
            File.WriteAllText(Path.Combine(profile, "plugins.txt"), "*DarkDoors.esp\nBetterDoors.esp\n");
            p = On("BetterDoors.esp");
            Assert.Equal("*DarkDoors.esp\n*BetterDoors.esp\n", Text(p, "plugins.txt"), "ticked where it is");
            Assert.Contains("\"BetterDoors.esp\" stands behind \"DarkDoors.esp\", which needs it", string.Join("|", p.Warnings), "warns");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public static void A_mod_that_is_on_already_still_gets_its_plugins_ticked()
    {
        var (root, profile) = Lists("half", "+On\n-Off\n", "A.esp\n*B.esp\n", null);
        try
        {
            var p = Mo2Edit.PlanWithPlugins(profile, "on", true, _ => ["A.esp"], _ => null);
            Assert.Equal("*A.esp\n*B.esp\n", Text(p, "plugins.txt"), "ticked");
            Assert.False(p.Changes.Contains("modlist.txt"), "the mod's own line stays");
            Assert.Equal("Tick \"A.esp\" in MO2's right pane. The mod \"On\" is on already.", p.Lines[0], "says what happens");
            p = Mo2Edit.PlanWithPlugins(profile, "Off", false, _ => ["B.esp"], _ => null);
            Assert.Equal("A.esp\nB.esp\n", Text(p, "plugins.txt"), "unticked");
            Assert.Equal("Untick \"B.esp\" in MO2's right pane. The mod \"Off\" is off already.", p.Lines[0], "says what happens");
            // nothing left to do is still said
            try { Mo2Edit.PlanWithPlugins(profile, "On", true, _ => ["B.esp"], _ => null); Assert.True(false, "refused"); }
            catch (InvalidOperationException e) { Assert.Contains("already on", e.Message, "both are on"); }
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public static void Refusals_say_why()
    {
        var (root, profile) = Lists("refuse", "+On\n-Heading_separator\n*DLC: Dawnguard\n", "*A.esp\n", null);
        try
        {
            void No(string name, bool on, string why)
            {
                try { Mo2Edit.PlanWithPlugins(profile, name, on, _ => [], _ => null); Assert.True(false, "refused: " + why); }
                catch (InvalidOperationException e) { Assert.Contains(why, e.Message, name); }
            }
            No("On", true, "already on");
            No("Heading_separator", true, "separator");
            No("DLC: Dawnguard", false, "not managed by MO2");
            No("Nobody", true, "no mod \"Nobody\"");
            No(" ", true, "name the mod");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public static void List_has_the_left_panes_order_the_headings_and_where_a_plugin_comes_from()
    {
        var (root, profile) = Lists("list", "# x\n+Top\n-Off\n-Armor_separator\n+Base\n*DLC: HearthFires\n", "*Base.esp\nOff.esp\n*Data.esm\n", null);
        try
        {
            var r = Mo2Listing.Read(profile, "P", m => m switch { "Base" or "Top" => ["Base.esp"], "Off" => ["Off.esp"], _ => [] }, new DateTime(2026, 12, 22));
            Assert.Equal("Base,Off,Top", string.Join(",", r.Mods.Select(m => m.Name)), "as the left pane, without heading and DLC");
            Assert.Null(r.Mods[0].Under, "above the first heading");
            Assert.Equal("Armor", r.Mods[1].Under, "its heading");
            Assert.False(r.Mods[1].On, "off");
            Assert.Equal(1, r.Unmanaged, "the DLC line counted");
            Assert.Equal("Base.esp:True:Top,Off.esp:False:,Data.esm:True:", string.Join(",", r.Plugins.Select(x => $"{x.Name}:{x.On}:{x.Mod}")), "the winning enabled mod");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public static void List_reads_the_mod_folders_side_by_side_and_keeps_the_order()
    {
        var names = Enumerable.Range(0, 64).Select(i => $"Mod {i:00}").ToList();
        var (root, profile) = Lists("side", string.Join("\n", names.Select(n => "+" + n)) + "\n", "", null);
        try
        {
            // the first folder read waits for a second one: one by one, that one never comes
            using var two = new CountdownEvent(2);
            var waited = false;
            var r = Mo2Listing.Read(profile, "P", mod =>
            {
                lock (two) if (!two.IsSet) two.Signal();
                if (!two.Wait(5_000)) waited = true;
                return [mod + ".esp"];
            }, new DateTime(2026, 12, 23));
            Assert.True(!waited || Environment.ProcessorCount < 2, "two folders are read at the same time");
            Assert.True(r.Mods.Select(m => m.Name).SequenceEqual(names.AsEnumerable().Reverse()), "MO2's order is kept");
            Assert.True(r.Mods.All(m => m.Plugins.Single() == m.Name + ".esp"), "each with its own plugins");
        }
        finally { Directory.Delete(root, true); }
    }

    private static string Plugin(params string[] masters)
    {
        var body = new MemoryStream();
        void Sub(string type, byte[] data)
        {
            body.Write(Encoding.ASCII.GetBytes(type)); body.Write(BitConverter.GetBytes((ushort)data.Length)); body.Write(data);
        }
        Sub("HEDR", new byte[12]);
        foreach (var m in masters) { Sub("MAST", [.. Encoding.ASCII.GetBytes(m), 0]); Sub("DATA", new byte[8]); }
        var head = new byte[24];
        Encoding.ASCII.GetBytes("TES4").CopyTo(head, 0);
        BitConverter.GetBytes((uint)body.Length).CopyTo(head, 4);
        // only bytes below 0x80: the sandbox writes files as text
        return Encoding.ASCII.GetString([.. head, .. body.ToArray()]);
    }

    [Test]
    public static void Command_line_list_preview_apply_undo()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Lanterns/Lantern.esp"] = Plugin("Skyrim.esm"), ["mods/Lantern Patch/LPatch.esp"] = Plugin("Lantern.esp"),
        });
        sb.Write("profiles/Test/plugins.txt", "*Lantern.esp\n*LPatch.esp\n");
        var profile = Path.Combine(sb.Root, "profiles", "Test");
        var lockFile = Path.Combine(sb.Root, "MO2_WRITE.lock");
        var (code, text) = sb.Run("mo2", "list");
        Assert.Equal(0, code, text);
        Assert.Contains("4 mods, 4 on; 2 plugins, 2 ticked", text, "counts");
        Assert.True(File.Exists(sb.State("mo2-list.json")), "the list for the window");
        (code, text) = sb.Run("mo2", "set", "--mod", "Lanterns", "--off", "--with-plugins", "--json");
        Assert.Equal(0, code, text);
        Assert.Contains("untick", text, "the plugin that needs it is named: " + text);
        Assert.Contains("LPatch.esp", text, "by name");
        Assert.True(File.ReadAllText(Path.Combine(profile, "plugins.txt")).StartsWith("*Lantern.esp"), "a preview changes nothing");
        (code, text) = sb.Run("mo2", "set", "--plugin", "Lantern.esp", "--off", "--with-plugins");
        Assert.True(code != 0 && text.Contains("goes with --mod"), "only for a mod");
        // not this PC's process list: MO2 or the game may be open here
        var keep = Concord.Cli.Program.RunningNow;
        Concord.Cli.Program.RunningNow = () => [];
        try
        {
            (code, text) = sb.Run("mo2", "set", "--mod", "Lanterns", "--off", "--with-plugins", "--apply", "--lock", lockFile);
            Assert.Equal(0, code, text);
            Assert.Equal("Lantern.esp\n*LPatch.esp\n", File.ReadAllText(Path.Combine(profile, "plugins.txt")), "unticked");
            Assert.Contains("-Lanterns", File.ReadAllText(Path.Combine(profile, "modlist.txt")), "off");
            // which mod it was stands in Recent changes and in History (quoted words are left out there)
            Assert.Contains("Turn the mod \"Lanterns\" off together with its plugin \"Lantern.esp\"", sb.Run("mo2", "changes").Item2, "the change names the mod");
            var id = text.Split("Done (change ")[1].Split(')')[0];
            (code, text) = sb.Run("mo2", "undo", id, "--apply", "--lock", lockFile);
            Assert.Equal(0, code, text);
            Assert.Contains("+Lanterns", File.ReadAllText(Path.Combine(profile, "modlist.txt")), "back on");
            Assert.True(File.ReadAllText(Path.Combine(profile, "plugins.txt")).StartsWith("*Lantern.esp"), "ticked again");
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }
}
