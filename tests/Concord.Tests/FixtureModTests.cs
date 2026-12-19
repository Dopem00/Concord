using Concord.Core.Decide;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>Whole commands on a sandbox list of fixture mods: the settings sheet of a config mod, and an update run that
/// sees a mod's settings file change after the accepted run.</summary>
public static class FixtureModTests
{
    [Test]
    public static void Sheet_rows_of_a_config_mod()
    {
        using var s = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Toml Mod/SKSE/Plugins/TomlMod.toml"] = "[Main]\nenabled = true\nchance = 30\n",
        });
        var (code, text) = s.Run("sheet");
        Assert.Equal(0, code, text.Trim());
        var ini = Assert.NotNull(Json.Read<SheetFile>(s.State(Path.Combine("sheets", "Config Mod.json"))), "the INI mod's sheet");
        var chance = Assert.NotNull(ini.Settings.FirstOrDefault(r => r.Key == "General.fChance"), "General.fChance");
        Assert.Equal(("config", "25.0"), (chance.Source, chance.Live), "a config row with the file's own value");
        Assert.Equal("skse/plugins/configmod.ini", chance.File?.Replace('\\', '/').ToLowerInvariant(), "the file it lives in");
        var toml = Assert.NotNull(Json.Read<SheetFile>(s.State(Path.Combine("sheets", "Toml Mod.json"))), "the TOML mod's sheet");
        Assert.Equal("true", toml.Settings.Single(r => r.Key == "Main.enabled").Live, "a TOML boolean as written");
    }

    [Test]
    public static void Library_entry_matches_the_same_mod_and_sees_a_variant()
    {
        var files = new Dictionary<string, string>
        {
            ["mods/Lib Mod/SKSE/Plugins/LibMod.ini"] = "[General]\nbFeature=1\n",
            ["mods/Lib Mod/Interface/LibMod.txt"] = "a",
            ["mods/Lib Mod/Interface/LibMod2.txt"] = "b",
        };
        using var s = new Sandbox(files);
        s.FakeRecords();
        var ctx = s.Load(needsRecords: true);
        var map = new Concord.Core.Map.FeatureMap
        {
            Mod = "Lib Mod", Role = "content", MappedBy = "claude", Summary = "A fixture mod.",
            Features = [new Concord.Core.Map.Feature { Id = "feature", Name = "The feature", What = "does a thing", Kind = "mechanic", Confidence = "high", Affects = "player", AiVisible = "no" }],
        };
        var ws = Concord.Core.Work.Workspace.Open(s.Ws);
        var cache = Concord.Core.Work.HashCache.Load(ws);
        var work = Path.Combine(s.Root, "libwork");
        var jobs = Concord.Core.Map.Rules.Jobs(ws);
        var (entry, _) = Concord.Core.Map.MapLibrary.Export(ctx, map, cache, null, jobs, work);
        var library = new List<(Concord.Core.Map.LibraryEntry, string)> { (entry, "entry.json") };
        var (same, _) = Concord.Core.Map.MapLibrary.Match(ctx, "Lib Mod", library, cache, null, jobs, work);
        Assert.True(same.Verdict is "exact" or "partial", $"the same files: reused ({same.Verdict}: {string.Join("; ", same.Notes)})");
        Assert.True(same.Notes.Any(n => n.Contains("record overrides not checked")) || same.Verdict == "exact", $"without houseCARL it says what it could not check ({same.Verdict}: {string.Join("; ", same.Notes)} | recheck {string.Join(",", same.Recheck.Keys)})");

        // another release of the mod: one file of three changed - a variant, never exact
        using var v = new Sandbox(new Dictionary<string, string>(files) { ["mods/Lib Mod/SKSE/Plugins/LibMod.ini"] = "[General]\nbFeature=0\nbNew=1\n" });
        v.FakeRecords();
        var vctx = v.Load(needsRecords: true);
        var vws = Concord.Core.Work.Workspace.Open(v.Ws);
        var (variant, _) = Concord.Core.Map.MapLibrary.Match(vctx, "Lib Mod", library, Concord.Core.Work.HashCache.Load(vws), null, jobs, Path.Combine(v.Root, "libwork"));
        Assert.Equal("variant", variant.Verdict, $"changed content ({string.Join("; ", variant.Notes)})");
    }

    [Test]
    public static void Update_run_sees_a_changed_settings_file()
    {
        using var s = new Sandbox();
        s.FakeRecords();
        var (code, text) = s.Run("update", "accept");
        Assert.Equal(0, code, $"accept the first run ({text.Trim()})");
        s.Write("mods/Config Mod/SKSE/Plugins/ConfigMod.ini", "[General]\n; turns the feature on\nbEnabled=1\nfChance=25.0\nfNew=2.0\n");
        (code, text) = s.Run("update", "status");
        Assert.True(code is 0 or 2, $"update status ({text.Trim()})");
        Assert.Contains("1 changed", text, "one mod changed");
        var report = text.Split('\n').Select(l => l.Trim()).Last(l => l.StartsWith("-> ") && l.EndsWith("UPDATE.md"))[3..];
        Assert.Contains("Config Mod", File.ReadAllText(report), "the report names it");
    }
}
