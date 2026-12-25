using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Steward;
using Concord.Core.Steward.PatchSearch;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>The rest of what the second reader of 0.2.3 found (25 Dec 2026): names of mods and plugins nobody thinks of, and
/// the note about the mod list with empty places.</summary>
public static partial class Review2Tests
{
    private static readonly string[] Odd =
    [
        "[Author] Bar's #1 & 50% (v1.0); a=b, {c} ^d `e` $f @g !h ~i +j", "Mod 🔥 Lamp", "İstanbul ıssız ŞĞ", "Мод Фонари", "Wait..what...then", "-Minus", "+Plus", "=Equal", "#Hash", ";Semi", "ünï  two  spaces",
        "true", "--json", "off", new string('x', 180), new string('y', 210), new string('ж', 180), "a.json", "Name.tmp", "100%", "e\u0301 combining", "Lamp\u202Egpj.exe",
    ];

    [Test]
    public static void Odd_mod_names_survive_takeout()
    {
        var bad = new List<string>();
        foreach (var name in Odd)
        {
            using var m = new Mo2();
            m.Mod("Low");
            m.Mod(name, ("Lamp.esp", Head(A("Skyrim.esm"))), ("textures/a.dds", [1]));
            var (code, text, err) = m.Run(["takeout", .. name.StartsWith("--") ? new[] { "--mod=" + name } : [name], "--json", "--no-save"]);
            string? file = null, mod = null;
            if (code == 0) { var j = JsonDocument.Parse(text).RootElement; (file, mod) = (j.GetProperty("file").GetString(), j.GetProperty("mod").GetString()); }
            var ok = code == 0 && mod == name && File.Exists(file!) && Json.Read<TakeOutReport>(file!)!.Mod == name;
            if (!ok) { bad.Add(name.Length > 60 ? name[..3] + " x" + name.Length : name); Say($"{(name.Length > 60 ? name[..3] + " x" + name.Length : name)}: exit {code} {err.Trim()}"); }
        }
        Assert.Equal("", string.Join(" / ", bad), "takeout by this name");
    }

    [Test]
    public static void Find_patches_never_asks_for_a_name_without_words()
    {
        using var m = new Mo2();
        foreach (var n in new[] { "★★★", "(…)", "Glow Lamps", "Quiet Inns" }) m.Mod(n);
        var pc = new FindPatches.Pc(new Instance(m.Root), m.Profile);
        foreach (var picked in new[] { new[] { "★★★", "Glow Lamps" }, ["Glow Lamps", "(…)", "Quiet Inns"], ["★★★", "(…)"] })
        {
            var sent = new List<string>();
            var mods = picked.Select(n => pc.Pick(n).Mod!).ToList();
            var facts = PatchFacts.Ask(mods, pc.Names, q => { sent.Add(q); return "{\"data\":{}}"; }, _ => { }, DateTime.Now);
            var r = FindPatches.Build(pc, mods, facts, "asked", null, DateTime.Now);
            var name = string.Join(" + ", picked);
            Assert.False(sent.Any(q => q.Contains("filter:[]") || q.Contains("filter:{}") || Regex.IsMatch(q, @"^\s*(query)?\s*\{\s*\}")), $"{name}: no question about nothing: {string.Join(" | ", sent)}");
            foreach (var n in picked.Where(n => n[0] is '★' or '('))
                Assert.True(r.NotSearched.Any(t => t.Contains(n) && t.Contains("no word Concord could search for")), $"{n} is named: {string.Join("; ", r.NotSearched)}");
        }
    }

    [Test]
    public static void Names_from_nexus_change_no_link_and_no_command()
    {
        var evil = "Lamp Glow - Quiet Inns Patch\u001b[2J\u0007\r\nconcord ledger & calc.exe <img src=x onerror=alert(1)> &lt;b&gt; javascript:alert(1)";
        var r = Find("{\"fileId\":7,\"name\":" + JsonSerializer.Serialize(evil) + ",\"version\":\"1\",\"category\":\"MAIN\",\"size\":1,\"date\":1700000000}", out var thrown, evil, evil)!;
        Say(thrown ?? string.Join(" / ", r.Found.Select(f => $"{f.Page} name {JsonSerializer.Serialize(f.Name)}")));
        Assert.True(r.Found.All(f => f.Page == "https://www.nexusmods.com/skyrimspecialedition/mods/600?tab=files&file_id=7"), "the link is made of numbers");
        Assert.True(r.Found.All(f => !f.Name.Any(char.IsControl)), "no control signs for the console");
    }

    [Test]
    public static void The_line_about_a_missing_master_is_read_back_as_written()
    {
        var bad = new List<string>();
        foreach (var (p, m) in new[] { ("Lamp.esp", "Glow.esm"), ("Lamp.esp - Glow Patch.esp", "Glow.esm"), ("What it needs now.esp", "Glow.esm"), ("Lamp.esp", "Glow needs (not active).esm") })
            foreach (var (tail, here) in new[] { ("", false), (": the mod \"Glow (2) \"x\" has it\" has it, but that mod is switched off", true), (": your game folder has it, but the plugin is switched off", true) })
            {
                var r = Concord.Core.Deps.MissingMaster.Read($"{p} needs {m} (not active{tail})");
                if (r == null || r.Plugin != p || r.Master != m || r.Here != here) { bad.Add($"{p} needs {m}{tail}"); Say($"{p} needs {m} (not active{tail}) -> {r}"); }
            }
        Assert.Equal("", string.Join(" / ", bad), "read back");
    }

    [Test]
    public static void Notes_of_another_shape_do_not_stop_the_answer()
    {
        var bad = new List<string>();
        foreach (var text in new[] { "", "null", "[]", "{}", "{\"last\":null}", "{\"versions\":null}", "{\"last\":{\"x\":null}}", "{\"versions\":{\"Road\":null}}", "{\"versions\":{\"Road\":[null]}}", "{\"last\":{\"modlist.txt\":\"yesterday\"}}" })
        {
            var (m, dir) = History();
            using (m)
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "seen.json"), text);
                try { var d = new ListDates(m.Ws, m.Profile); d.Of([("Road.esp", "Road", "x")]); d.Save(); }
                catch (Exception e) { bad.Add($"{text}: {e.GetType().Name}"); }
            }
        }
        Assert.Equal("", string.Join(" / ", bad), "read as far as it goes");
    }
}
