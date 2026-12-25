using System.Text.RegularExpressions;
using Concord.Cli;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Update;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>What other parts and the user's workspaces rely on: shipped rule ids, the tool arguments the skills write,
/// config parsing and secret masking, and the readers added for update runs, sessions, hotkeys and questions.</summary>
public static class ContractTests
{
    /// <summary>The repository root (the folder with Concord.sln), found upward from the test binary.</summary>
    internal static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Concord.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Concord.sln not found above the test binary");
    }

    /// <summary>Every rule id of the shipped rule files, as "file:id" (the shape of Fixtures\rule-ids.txt).</summary>
    private static HashSet<string> ShippedRuleIds(string repo)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (file, prefix) in new[] { ("jobs.yaml", "jobs"), ("questions.yaml", "questions"), ("ranking.yaml", "ranking") })
            foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(repo, "rules", file)), @"^\s*- id:\s*(\S+)", RegexOptions.Multiline))
                ids.Add($"{prefix}:{m.Groups[1].Value}");
        var guards = File.ReadAllText(Path.Combine(repo, "rules", "bridge-guards.yaml"));
        foreach (Match m in Regex.Matches(guards[guards.IndexOf("\nguards:", StringComparison.Ordinal)..], @"^  ([a-z_][a-z0-9_]*):\s*$", RegexOptions.Multiline))
            ids.Add($"guards:{m.Groups[1].Value}");
        string? section = null;
        foreach (var line in File.ReadLines(Path.Combine(repo, "rules", "general.md")))
        {
            if (Regex.Match(line, @"^## ([A-Z])\.") is { Success: true } s) { section = s.Groups[1].Value; continue; }
            if (section != null && Regex.Match(line, @"^(\d+)\. ") is { Success: true } n) ids.Add($"general:{section}{n.Groups[1].Value}");
        }
        return ids;
    }

    /// <summary>Workspaces refer to rule ids (overrides, decisions, answers): a shipped id may be added, never renamed or
    /// removed. A new id goes into Fixtures\rule-ids.txt with the change that adds it.</summary>
    [Test]
    public static void Shipped_rule_ids_never_disappear()
    {
        var repo = Repo();
        var shipped = ShippedRuleIds(repo);
        var snapshot = File.ReadAllLines(Path.Combine(repo, "tests", "Concord.Tests", "Fixtures", "rule-ids.txt"))
            .Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        var gone = snapshot.Where(id => !shipped.Contains(id)).ToList();
        Assert.True(gone.Count == 0, $"rule ids workspaces may refer to are gone: {string.Join(", ", gone)}");
        var unlisted = shipped.Except(snapshot).ToList();
        Assert.True(unlisted.Count == 0, $"new rule ids to add to Fixtures\\rule-ids.txt: {string.Join(", ", unlisted)}");
    }

    /// <summary>Every "concord_x arg=" a skill or the agent tells Claude to write names an argument the tool has.</summary>
    [Test]
    public static void Skills_write_only_real_tool_arguments()
    {
        var repo = Repo();
        var props = McpServer.Tools.ToDictionary(t => t.Name, t => t.Schema["properties"]!.AsObject().Select(p => p.Key).ToHashSet());
        // the grouped tools: their own arguments (action, detail, ...) and every argument of their commands
        foreach (var (name, g) in McpServer.Grouped) props[name] = g.Listed.Schema["properties"]!.AsObject().Select(p => p.Key).ToHashSet();
        var bad = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(repo, "plugin"), "*.md", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"`(concord_[a-z]+)((?:\s+[a-z_]+=[^`\s]*)+)"))
            {
                var tool = m.Groups[1].Value;
                if (!props.TryGetValue(tool, out var known)) { bad.Add($"{Path.GetFileName(file)}: no tool {tool}"); continue; }
                foreach (Match a in Regex.Matches(m.Groups[2].Value, @"([a-z_]+)="))
                    if (!known.Contains(a.Groups[1].Value)) bad.Add($"{Path.GetFileName(Path.GetDirectoryName(file))}: {tool} has no '{a.Groups[1].Value}'");
            }
        Assert.True(bad.Count == 0, string.Join("; ", bad.Distinct()));
    }

    [Test]
    public static void Config_files_flatten_and_hide_secrets()
    {
        var ini = ConfigExtractor.Keys(".ini", "; the chance\n[Main]\nfChance = 25\nsApiKey = abc\n");
        Assert.Equal("25", ini.First(k => k.Key == "Main.fChance").Value, "an INI key under its section");
        var toml = ConfigExtractor.Keys(".toml", "[combat]\nenabled = true # on or off\n");
        Assert.Equal("true", toml.First(k => k.Key == "combat.enabled").Value, "a TOML key");
        var json = ConfigExtractor.Keys(".json", "{\"llm\": {\"api_key\": \"x\", \"model\": \"m\"}, \"elevenLabsKey\": \"sk_0123456789abcdef0123456789abcdef\", \"hotkey\": 42}");
        Assert.Equal(ConfigExtractor.SecretValue, json.First(k => k.Key == "llm.api_key").Value, "a secret by its name");
        Assert.Equal(ConfigExtractor.SecretValue, json.First(k => k.Key == "elevenLabsKey").Value, "a secret by its shape");
        Assert.Equal("42", json.First(k => k.Key == "hotkey").Value, "a key binding is no secret");
        Assert.Equal("m", json.First(k => k.Key == "llm.model").Value, "a plain value stays");
        var yaml = ConfigExtractor.Keys(".yaml", "openrouter:\n  token: abcdefghijklmnopqrstuvwx1234\n  model: gemma\n");
        Assert.Equal(ConfigExtractor.SecretValue, yaml.First(k => k.Key == "openrouter.token").Value, "a YAML secret");
        Assert.True(ConfigExtractor.IsSecret("whatever", "AIz" + "aSyA1234567890abcdefghijklmnopqrstuv"), "a Google key by its shape");
        Assert.False(ConfigExtractor.IsSecret("meshPath", "actors/character/character assets/femalebody_1.nif"), "a path is no secret");
    }

    [Test]
    public static void Game_sessions_name_their_profile()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-");
        try
        {
            var logs = Directory.CreateDirectory(Path.Combine(dir.FullName, "logs")).FullName;
            File.WriteAllText(Path.Combine(logs, "usvfs-2026-10-19_06-28-55.log"),
                "inithooks called mod_organizer_instance in process C:\\Games\\Skyrim\\SkyrimSE.exe:13732\n" +
                "mapped C:\\MO2\\profiles\\My Play\\plugins.txt -> AppData\\plugins.txt\n" +
                "read C:\\MO2\\profiles\\My Play\\loadorder.txt\n");
            File.WriteAllText(Path.Combine(logs, "usvfs-2026-10-18_10-00-00.log"), "no game was started in this run\n");
            var at = new DateTime(2026, 10, 19, 7, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(Path.Combine(logs, "usvfs-2026-10-19_06-28-55.log"), at.AddHours(2));
            Assert.Equal("My Play", Sessions.ProfileAt(dir.FullName, at), "the run whose game launch covers the time");
            Assert.Null(Sessions.ProfileAt(dir.FullName, at.AddDays(-3)), "no run covers it");
            var log = Path.Combine(dir.FullName, "skse64.log");
            File.WriteAllText(log, "x");
            File.SetLastWriteTimeUtc(log, at);
            Assert.Contains("'My Play'", Sessions.Note(dir.FullName, "Other", log, "SKSE's log") ?? "", "a note for another profile's log");
            Assert.Null(Sessions.Note(dir.FullName, "my play", log, "SKSE's log"), "no note for this profile's log");
        }
        finally { dir.Delete(true); }
    }

    [Test]
    public static void Hotkey_context_comes_from_its_words()
    {
        Binding B(string label, string? help) => new(35, "H", "Mod", "id", label, "MCM Mod > Keys", "SKSE", null, false, help, "Mod");
        Assert.Equal("scene", Hotkeys.Context(B("Struggle key", null)), "a struggle key");
        Assert.Equal("menu", Hotkeys.Context(B("Mark item", "Press in the inventory menu to mark")), "a menu key");
        Assert.Equal("always", Hotkeys.Context(B("Toggle HUD", "Shows or hides the widget")), "no words about where");
    }

    [Test]
    public static void Renamed_and_updated_mod_is_found_by_its_nexus_page()
    {
        ModRecord R(string name, string own, string? nexus) => new(name, 0, null, nexus, null, 1, 0, 1, [], [], 0, own, own);
        var before = new Baseline { Mods = new(StringComparer.OrdinalIgnoreCase) { ["Old Name"] = R("Old Name", "a", "123"), ["Same Files"] = R("Same Files", "s", null) } };
        before.FeatureMaps["Old Name"] = "a";
        var now = new Dictionary<string, ModRecord>(StringComparer.OrdinalIgnoreCase)
            { ["New Name"] = R("New Name", "b", "123"), ["Moved"] = R("Moved", "s", null) };
        var r = Renames.Detect(before, now);
        Assert.Equal("Moved<-Same Files:True|New Name<-Old Name:False", string.Join("|", r.Select(x => $"{x.To}<-{x.From}:{x.SameFiles}")), "both kinds");
        Assert.True(r.First(x => x.From == "Old Name").HasMap, "the map moves along");
    }

    [Test]
    public static void Questions_name_the_jobs_they_decide()
    {
        var jobs = new List<JobRule> { new() { Id = "hunger", Group = "survival" }, new() { Id = "cold_exposure", Group = "survival" }, new() { Id = "hud", Group = "ui" } };
        Assert.Equal("hunger", string.Join(",", Questions.JobsOf(new BankQuestion { When = "job:hunger" }, jobs)), "a job question");
        Assert.Equal("hunger,cold_exposure", string.Join(",", Questions.JobsOf(new BankQuestion { When = "group:survival" }, jobs)), "a group question");
        Assert.Equal("hud", string.Join(",", Questions.JobsOf(new BankQuestion { When = "always", Jobs = ["hud"] }, jobs)), "listed jobs win");
        Assert.Equal("", string.Join(",", Questions.JobsOf(new BankQuestion { When = "always" }, jobs)), "a general question decides no job's settings");
        Assert.True(Untouched.IsCodeDefault("default-confirmed", "code: nothing decides it"), "a code default can be replaced");
        Assert.False(Untouched.IsCodeDefault("default-confirmed", "the user said so"), "Claude's default stays");
    }
}
