using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Another Concord over the old one, as the update test of 0.2.3 did it (upgrade023, F1 to F6), and the two waits
/// that said nothing: a houseCARL without an answer, and the file hashes on their way to the disk (25 Dec 2026).</summary>
public static class Small024UpdateTests
{
    private static string Put(string path, string text = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static void InTemp(Action<string, AppEnv> body)
    {
        var t = Directory.CreateTempSubdirectory("concord-small024u-").FullName;
        var env = new AppEnv(Path.Combine(t, "home"), Path.Combine(t, "Roaming"), Path.Combine(t, "Local"), n => n == "PATH" ? Path.Combine(t, "bin") : n == "CODEX_HOME" ? Path.Combine(t, "codex") : null);
        Directory.CreateDirectory(env.Home);
        try { body(t, env); }
        finally { try { Directory.Delete(t, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    [Test]
    public static void The_concord_exe_above_app_is_the_same_Concord() => InTemp((t, _) =>
    {
        var outer = Path.Combine(t, "Concord", "concord.exe");
        var inner = Path.Combine(t, "Concord", "app", "concord.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(inner)!);
        var mine = Environment.ProcessPath!;
        File.Copy(mine, outer);
        File.Copy(mine, inner);
        Assert.True(AiApps.Starts($"\"{outer}\" mcp", inner), "it starts this one");
        Assert.True(AiApps.Starts($"\"{inner}\" mcp", inner), "as its own path does");
        Assert.False(AiApps.Starts($"\"{Path.Combine(t, "Old", "concord.exe")}\" mcp", inner), "another folder is another Concord");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), outer, true);
        Assert.False(AiApps.Starts($"\"{outer}\" mcp", inner), "one of another version was left over");
    });

    private static string Plugin(string t, string name, string skill, bool extra, string agent)
    {
        var p = Path.Combine(t, name);
        Put(Path.Combine(p, "skills", "concord", "SKILL.md"), $"---\nname: concord\ndescription: x\n---\n\n{skill}\n");
        Put(Path.Combine(p, "skills", "concord", "refs", "more.md"), "more " + skill);
        Put(Path.Combine(p, "skills", extra ? "concord-new" : "concord-gone", "SKILL.md"), "---\nname: other\ndescription: x\n---\nB\n");
        Put(Path.Combine(p, "agents", "concord-mapper.md"), $"---\nname: concord-mapper\ndescription: maps\n---\n\n{agent}\n");
        return p;
    }

    [Test]
    public static void Codex_gets_the_texts_of_this_Concord() => InTemp((t, env) =>
    {
        ConnectResult Guide(string plugin, bool undo = false, bool dry = false) =>
            Connect.Run("codex", "guide", undo, dry, true, false, false, env, @"C:\Concord\concord.exe", plugin, null, false);
        var (one, two) = (Plugin(t, "one", "first text", false, "old agent"), Plugin(t, "two", "second text", true, "new agent"));
        var skills = Path.Combine(env.Home, ".agents", "skills");
        string Skill(params string[] p) => Path.Combine([skills, .. p]);
        var agent = Path.Combine(t, "codex", "agents", "concord-mapper.toml");
        Assert.False(Connect.CodexGuideOld(env, one), "nothing copied yet: not old");
        Assert.Equal("added", Guide(one).State, "copied");
        Assert.False(Connect.CodexGuideOld(env, one), "the same texts");
        Assert.Equal("already", Guide(one).State, "nothing to do");
        Assert.True(Connect.CodexGuideOld(env, two), "another version's texts");

        File.AppendAllText(Skill("concord", "refs", "more.md"), " and my own line");
        var dry = Guide(two, dry: true);
        Assert.Equal("dry-run", dry.State, "shown first");
        Assert.Contains("first text", File.ReadAllText(Skill("concord", "SKILL.md")), "a dry run writes nothing");
        Assert.Equal(4, dry.Changes.Count, "the skill, the agent, the new skill, the end of the old one");
        var r = Guide(two);
        Assert.Equal("added", r.State, r.Message);
        Assert.Contains("second text", File.ReadAllText(Skill("concord", "SKILL.md")), "the new text");
        Assert.Contains("and my own line", File.ReadAllText(Skill("concord", "refs", "more.md")), "a file the user changed stays");
        Assert.True(r.Notes.Any(n => n.Contains("more.md")), "and is named");
        Assert.True(File.Exists(Skill("concord-new", "SKILL.md")), "a new skill comes along");
        Assert.False(Directory.Exists(Skill("concord-gone")), "one this version does not have goes");
        Assert.Contains("new agent", File.ReadAllText(agent), "the agent too");
        Assert.False(Connect.CodexGuideOld(env, two), "up to date");
        Assert.Equal("already", Guide(two).State, "nothing to do again");

        Assert.Equal("removed", Guide(two, undo: true).State, "undo");
        Assert.True(File.Exists(Skill("concord", "refs", "more.md")), "the changed file stays");
        Assert.False(File.Exists(Skill("concord", "SKILL.md")) || Directory.Exists(Skill("concord-new")) || File.Exists(agent), "Concord's own are out");
    });

    [Test]
    public static void A_stop_during_the_copy_never_looks_like_the_users_edit() => InTemp((t, env) =>
    {
        ConnectResult Guide(string plugin, bool undo = false) => Connect.Run("codex", "guide", undo, false, true, false, false, env, @"C:\Concord\concord.exe", plugin, null, false);
        var (one, two) = (Plugin(t, "one", "first text", false, "old agent"), Plugin(t, "two", "second text", true, "new agent"));
        Guide(one);
        var skill = Path.Combine(env.Home, ".agents", "skills", "concord", "SKILL.md");
        var writes = 0;
        var was = AtomicFile.WrittenForTest;
        // some texts are new, some still old
        AtomicFile.WrittenForTest = () => { if (++writes == 3) throw new OperationCanceledException("stop"); };
        try { Guide(two); } catch (OperationCanceledException) { } finally { AtomicFile.WrittenForTest = was; }
        Assert.True(writes >= 3, "it was stopped in the middle");
        var r = Guide(two);
        Assert.Contains("second text", File.ReadAllText(skill), "the next try finishes it: " + r.Message);
        Assert.False(r.Notes.Any(n => n.Contains("left as it is")), "nothing is taken for the user's edit: " + string.Join("; ", r.Notes));
        Guide(two, undo: true);
        Assert.False(File.Exists(skill), "and undo takes all of it out");
    });

    /// <summary>What the user took out or changed themselves: no update and no stopped update brings it back or trips over it.</summary>
    [Test]
    public static void A_deleted_or_changed_skill_file_stays_that_way() => InTemp((t, env) =>
    {
        ConnectResult Guide(string plugin, bool undo = false, bool note = false) => Connect.Run("codex", "guide", undo, false, true, false, note, env, @"C:\Concord\concord.exe", plugin, null, false);
        var (one, two) = (Plugin(t, "one", "first text", false, "old agent"), Plugin(t, "two", "second text", true, "new agent"));
        Guide(one);
        var skill = Path.Combine(env.Home, ".agents", "skills", "concord", "SKILL.md");
        var more = Path.Combine(env.Home, ".agents", "skills", "concord", "refs", "more.md");
        var agent = Path.Combine(t, "codex", "agents", "concord-mapper.toml");
        File.Delete(TestSupport.Fence.Own(t, agent));
        File.AppendAllText(more, " and my own line");
        Assert.False(Connect.CodexGuideOld(env, one), "a file the user deleted does not make the copy old");

        var writes = 0;
        var was = AtomicFile.WrittenForTest;
        AtomicFile.WrittenForTest = () => { if (++writes == 2) throw new OperationCanceledException("stop"); };
        try { Guide(two); } catch (OperationCanceledException) { } finally { AtomicFile.WrittenForTest = was; }
        Assert.True(writes >= 2, "it was stopped in the middle");
        var r = Guide(two);
        Assert.Equal(0, r.Exit, "finished, though one file is the user's: " + r.Message);
        Assert.Contains("second text", File.ReadAllText(skill), "with the new text");
        Assert.Contains("and my own line", File.ReadAllText(more), "the user's line stays");

        File.Delete(TestSupport.Fence.Own(t, skill));
        writes = 0;
        AtomicFile.WrittenForTest = () => { if (++writes == 2) throw new OperationCanceledException("stop"); };
        try { Guide(one); } catch (OperationCanceledException) { } finally { AtomicFile.WrittenForTest = was; }
        Assert.True(writes >= 2, "stopped again");
        r = Guide(one);
        Assert.False(File.Exists(skill), "deleted by the user: another version does not bring it back");
        Assert.True(r.Notes.Any(n => n.Contains("deleted")), "and says so: " + string.Join("; ", r.Notes));
        // a new file of a skill they took out: alone it would be a skill folder without its SKILL.md
        var added = Path.Combine(env.Home, ".agents", "skills", "concord", "refs", "added.md");
        Put(Path.Combine(two, "skills", "concord", "refs", "added.md"), "new in this version");
        Guide(two);
        Assert.False(File.Exists(added), "nothing new goes into a skill the user took out");
        Guide(one, undo: true);
        Guide(one);
        Assert.False(File.Exists(Path.Combine(env.Home, ".agents", "skills", "concord-new", "SKILL.md")), "undo, then add: this version's files only");
    });

    [Test]
    public static void A_text_shows_the_program_and_not_what_stands_behind_it()
    {
        Assert.Equal(@"C:\Old Place\hc.exe", AiApps.Shown(@"C:\Old Place\hc.exe --token s3cret"), "a path with a blank");
        Assert.Equal(@"cmd /c C:\Old\hc.exe", AiApps.Shown(@"cmd /c C:\Old\hc.exe --token s3cret"), "through cmd");
        Assert.Equal("npx", AiApps.Shown(@"npx hc --token s3cret C:\x.exe"), "another program");
        Assert.Equal("", AiApps.Shown(""), "nothing");
    }

    [Test]
    public static void The_note_for_Codex_can_come_after_the_skills() => InTemp((t, env) =>
    {
        ConnectResult Guide(bool dry = false, bool undo = false) => Connect.Run("codex", "guide", undo, dry, true, false, true, env, @"C:\Concord\concord.exe", Path.Combine(t, "one"), null, false);
        var one = Plugin(t, "one", "first text", false, "old agent");
        Connect.Run("codex", "guide", false, false, true, false, false, env, @"C:\Concord\concord.exe", one, null, false);
        var md = Path.Combine(t, "codex", "AGENTS.md");
        Assert.False(File.Exists(md), "not asked for yet");
        var shown = Guide(dry: true);
        Assert.Equal("dry-run", shown.State, "shown first");
        Assert.False(shown.Message.Contains("0 files"), "only the note: " + shown.Message);
        Assert.False(File.Exists(md), "a dry run writes nothing");
        var r = Guide();
        Assert.Equal("added", r.State, "the skills are there, the note comes");
        Assert.False(r.Message.Contains("0 files"), "no talk of files where only the note is new: " + r.Message);
        Assert.Contains(">>> concord", File.ReadAllText(md), "written");
        Assert.Equal("already", Guide().State, "once is enough");
        Guide(undo: true);
        Assert.False(File.Exists(md) && File.ReadAllText(md).Contains(">>> concord"), "undo takes it out");
    });

    [Test]
    public static void A_gone_program_is_read_from_its_own_path_only()
    {
        Assert.Null(AiApps.GoneProgram(@"C:\nowhere\run.cmd D:\nowhere\housecarl-mcp.exe"), "a script that starts it: not known to be gone");
        Assert.Equal(@"C:\no where\housecarl-mcp.exe", AiApps.GoneProgram(@"C:\no where\housecarl-mcp.exe --x"), "a path with a blank");
    }

    [Test]
    public static void A_deleted_Concord_folder_is_seen_in_the_AI_apps() => InTemp((t, env) =>
    {
        Put(Path.Combine(t, "bin", "claude.exe"));
        var mo2 = Path.Combine(t, "mo2");
        Directory.CreateDirectory(Path.Combine(mo2, "profiles", "Default"));
        File.WriteAllText(Path.Combine(mo2, "ModOrganizer.ini"), "[General]\ngameName=Skyrim Special Edition\nselected_profile=@ByteArray(Default)\n");
        var gone = Path.Combine(t, "Old Concord", "tools", "housecarl-mcp.exe");
        var here = Put(Path.Combine(t, "Concord", "tools", "housecarl-mcp.exe"));
        void Entry(string exe) => Put(env.ClaudeJson, new JsonObject { ["mcpServers"] = new JsonObject { ["housecarl"] = new JsonObject { ["command"] = exe, ["args"] = new JsonArray() } } }.ToJsonString());
        ChecklistRow Row(string id) => Checklist.Build(new SetupReport { Profile = "Default", Checks = [] }, new Instance(mo2), "ai",
            [AiApps.Detect(env).First(a => a.Id == "claude-code")], ["claude-code"], @"C:\Concord\concord.exe").Rows.First(r => r.Id == id);

        Entry(gone);
        var row = Row("housecarl_in_claude_code");
        Assert.Equal("warn", row.Status, "the user's own entry: Check, not Done");
        Assert.Contains(gone, row.Detail, "with the file that is not there");
        Assert.Null(row.Action, "Concord does not change it");
        Entry(here);
        Assert.Equal("ok", Row("housecarl_in_claude_code").Status, "a program that is there");

        Put(Path.Combine(env.ClaudeDir, "plugins", "known_marketplaces.json"), new JsonObject { ["concord"] = new JsonObject { ["source"] = new JsonObject { ["source"] = "directory", ["path"] = Path.Combine(t, "Old Concord", "plugin") } } }.ToJsonString());
        Put(Path.Combine(env.ClaudeDir, "plugins", "installed_plugins.json"), new JsonObject { ["plugins"] = new JsonObject { ["concord@concord"] = new JsonArray(new JsonObject()) } }.ToJsonString());
        row = Row("claude_code_plugin");
        Assert.Equal("todo", row.Status, "the plugin's folder is gone");
        Assert.Contains("not there any more", row.Detail, "said");
        Directory.CreateDirectory(Path.Combine(t, "Old Concord", "plugin"));
        Assert.Equal("ok", Row("claude_code_plugin").Status, "the folder is there");
    });

    [Test]
    public static void Concords_own_houseCARL_entry_moves_with_it() => InTemp((t, env) =>
    {
        Put(Path.Combine(t, "bin", "claude.exe"));
        Put(env.ClaudeJson, "{}");
        var (calls, real, refuse) = (new List<string>(), Connect.RunProgram, false);
        Connect.RunProgram = (_, a) =>
        {
            calls.Add($"{a[0]} {a[1]} {a[4]}");
            if (refuse && (a[1] == "add" || a[1] == "add-json" && a[5].Contains("Third"))) return (1, "refused");
            var o = JsonNode.Parse(File.ReadAllText(env.ClaudeJson))!.AsObject();
            var servers = (JsonObject)(o["mcpServers"] ??= new JsonObject());
            if (a[1] == "remove") servers.Remove(a[4]);
            else if (a[1] == "add-json" && JsonNode.Parse(a[5])!["env"] is JsonObject vars && vars.Any(v => v.Value!.GetValueKind() != System.Text.Json.JsonValueKind.String)) return (1, "Invalid configuration: : Invalid input");
            else if (a[1] == "add-json" && JsonNode.Parse(a[5]) is { } x && (x["timeout"] is JsonValue w && w.GetValueKind() != System.Text.Json.JsonValueKind.Number || x["alwaysLoad"]?.GetValueKind() == System.Text.Json.JsonValueKind.String)) return (1, "Invalid configuration: : Invalid input");
            else servers[a[4]] = a[1] == "add-json" ? JsonNode.Parse(a[5]) : new JsonObject { ["command"] = a[6], ["args"] = new JsonArray() };
            (servers[a[4]] as JsonObject)?.Remove("cwd");   // as Claude Code 2.1 does with a key it does not know
            File.WriteAllText(env.ClaudeJson, o.ToJsonString());
            return (0, "");
        };
        try
        {
            ConnectResult Add(string hc) => Connect.Run("claude-code", "housecarl", false, false, true, false, false, env, @"C:\C\concord.exe", @"C:\nowhere", hc, false);
            string At() => AiApps.Detect(env).First(a => a.Id == "claude-code").HouseCarlAt ?? "none";
            Assert.Equal("added", Add(@"C:\Old\housecarl-mcp.exe").State, "the old one");
            Assert.Equal("already", Add(@"C:\Old\housecarl-mcp.exe").State, "the same again");
            refuse = true;
            var r = Add(@"C:\New\housecarl-mcp.exe");
            Assert.Equal("failed", r.State, r.Message);
            Assert.Contains(@"C:\Old\housecarl-mcp.exe", At(), "a refused add leaves the entry that was there");
            refuse = false;
            calls.Clear();
            Assert.Equal("added", Add(@"C:\New\housecarl-mcp.exe").State, "the new one");
            Assert.Equal("mcp remove housecarl|mcp add housecarl", string.Join("|", calls), "out, then in");
            Assert.Contains(@"C:\New\housecarl-mcp.exe", At(), "it starts the one that is there");

            // what a player added to the entry stays, is named before, and its values are shown nowhere
            JsonObject Entry() => JsonNode.Parse(File.ReadAllText(env.ClaudeJson))!["mcpServers"]!["housecarl"]!.AsObject();
            void Set(Action<JsonObject> edit)
            {
                var o = JsonNode.Parse(File.ReadAllText(env.ClaudeJson))!;
                edit(o["mcpServers"]!["housecarl"]!.AsObject());
                File.WriteAllText(env.ClaudeJson, o.ToJsonString());
            }
            Set(e => { e["env"] = new JsonObject { ["NEXUS_KEY"] = "s3cret & 100% \"x\"", ["Two"] = "2" }; e["args"] = new JsonArray("--token", "s3cret"); e["timeout"] = 9; e["cwd"] = "x"; });
            string All(ConnectResult x) => string.Join("\n", x.Changes.Select(c => c.Text).Concat(x.Notes).Append(x.Message));
            var dry = Connect.Run("claude-code", "housecarl", false, true, false, false, false, env, @"C:\C\concord.exe", @"C:\nowhere", @"C:\Third\housecarl-mcp.exe", false);
            Assert.Equal("dry-run", dry.State, dry.Message);
            Assert.Equal("args|cwd|env NEXUS_KEY|env Two|timeout", string.Join("|", (dry.OwnSettings ?? []).Order(StringComparer.Ordinal)), "named before the change");
            Assert.True(dry.OwnSettingsStay, "and that they stay");
            Assert.False(All(dry).Contains("s3cret"), "no value is shown: " + All(dry));
            refuse = true;
            r = Add(@"C:\Third\housecarl-mcp.exe");
            Assert.Equal("failed", r.State, r.Message);
            Assert.False(All(r).Contains("s3cret"), "not in a failure either: " + All(r));
            Assert.False(All(r).Contains("go along") || All(r).Contains("went along"), "and nothing went along in a failure: " + All(r));
            string[] Kept() => Directory.GetFiles(Path.GetDirectoryName(Connect.RecordFile(env))!, "claude-code-housecarl-before*.json");
            Assert.Equal("s3cret & 100% \"x\"", Entry()["env"]!["NEXUS_KEY"]!.GetValue<string>(), "a refused move leaves it as it was");
            Assert.Contains(Kept().Single(), string.Join("\n", r.Notes), "Claude Code took it back without its cwd: the file that has all of it is named");
            File.Delete(TestSupport.Fence.Own(t, Kept().Single()));
            refuse = false;
            Set(e => e["cwd"] = "x");
            r = Add(@"C:\Third\housecarl-mcp.exe");
            Assert.Equal("added", r.State, r.Message);
            Assert.False(All(r).Contains("s3cret"), "nor when it is done: " + All(r));
            Assert.Equal(@"C:\Third\housecarl-mcp.exe", Entry()["command"]!.GetValue<string>(), "the new program");
            Assert.Contains("Claude Code did not take these settings: cwd", string.Join("\n", r.Notes), "what it left out is said");
            Assert.Contains("\"cwd\"", File.ReadAllText(Kept().Single()), "and kept where the note says");
            File.Delete(TestSupport.Fence.Own(t, Kept().Single()));
            Assert.Equal("s3cret & 100% \"x\"|2|--token|9", $"{Entry()["env"]?["NEXUS_KEY"]}|{Entry()["env"]?["Two"]}|{Entry()["args"]?[0]}|{Entry()["timeout"]}", "the player's settings");
            Assert.True(AiApps.Detect(env).First(a => a.Id == "claude-code").HouseCarlByConcord, "still Concord's own entry");

            // started through another program: the path stands in the arguments
            Set(e => { e["command"] = "cmd"; e["args"] = new JsonArray("/c", @"C:\Third\housecarl-mcp.exe"); });
            Assert.Equal("added", Add(@"C:\New\housecarl-mcp.exe").State, "moved again");
            Assert.Equal(@"cmd /c C:\New\housecarl-mcp.exe", At(), "its place in the arguments");
            // no place for the new path: added plain, and what is lost is said
            Set(e => { e["command"] = "cmd"; e["args"] = new JsonArray(@"/c C:\New\housecarl-mcp.exe"); });
            r = Add(@"C:\Third\housecarl-mcp.exe");
            Assert.Equal("added", r.State, r.Message);
            Assert.False(r.OwnSettingsStay, "not kept");
            Assert.Contains("env NEXUS_KEY", string.Join("\n", r.Notes), "named as lost");
            Assert.Contains(Kept().Single(), string.Join("\n", r.Notes), "with the file that has it");
            Assert.Contains("s3cret", File.ReadAllText(Kept().Single()), "nothing is lost without a copy, though --yes asked nobody");
            // Claude Code refuses a value that is no text: known before the old entry goes, or neither would be left
            Set(e => e["env"] = new JsonObject { ["Two"] = 2 });
            r = Add(@"C:\New\housecarl-mcp.exe");
            Assert.Equal("added", r.State, r.Message);
            Assert.False(r.OwnSettingsStay, "a number cannot go along");
            Assert.Contains("env Two", string.Join("\n", r.Notes), "named as lost too");
            foreach (var (key, value) in new[] { ("timeout", (JsonNode)"60000"), ("alwaysLoad", "yes") })
            {
                Set(e => e[key] = value);
                r = Add(At() == @"C:\New\housecarl-mcp.exe" ? @"C:\Third\housecarl-mcp.exe" : @"C:\New\housecarl-mcp.exe");
                Assert.Equal("added", r.State, key + ": " + r.Message);
                Assert.Contains(key, string.Join("\n", r.Notes), "named as lost too");
            }
        }
        finally { Connect.RunProgram = real; }
    });

    [Test]
    public static void The_button_with_other_line_ends_is_not_old() => InTemp((t, env) =>
    {
        var source = Path.Combine(t, "source");
        Put(Path.Combine(source, "__init__.py"), "# one\n# two\n");
        var window = Put(Path.Combine(t, "ConcordDesktop.exe"));
        Directory.CreateDirectory(Path.Combine(t, "MO2", "plugins"));
        var folder = Path.Combine(t, "MO2", "plugins", "concord");
        Assert.Equal("added", Mo2Button.Run(false, false, true, env, new Mo2Button.Where(Path.Combine(t, "MO2"), "", []), source, window).State, "added");
        Put(Path.Combine(source, "__init__.py"), "# one\r\n# two\r\n");
        Assert.Equal("ok", Mo2Button.State(env, folder, source, window), "only the line ends differ");
        Put(Path.Combine(source, "__init__.py"), "# one\r\n# three\r\n");
        Assert.Equal("old", Mo2Button.State(env, folder, source, window), "another text");
    });

    [Test]
    public static void A_houseCARL_that_says_nothing_is_named_while_Concord_waits()
    {
        var said = new List<string>();
        var (waiting, retried) = (HouseCarlClient.Waiting, HouseCarlClient.Retried);
        FakeHouseCarl.With("hang", 5, dir =>
        {
            (HouseCarlClient.Waiting, HouseCarlClient.Retried) = (said.Add, _ => { });
            HouseCarlClient? hc = null;
            try { HouseCarlClient.CallFresh(ref hc, "housecarl_check", new JsonObject { ["to_file"] = Path.Combine(dir, "o.jsonl") }, TimeSpan.FromMinutes(5), "part 1 of 1"); }
            catch (InvalidOperationException) { }
            finally { hc?.Dispose(); (HouseCarlClient.Waiting, HouseCarlClient.Retried) = (waiting, retried); }
        });
        Assert.True(said.Count is 1 or 2, $"once per question, asked twice: {said.Count}");
        Assert.Contains("Concord waits up to", said[0], "what happens next");
    }

    [Test]
    public static void The_file_hashes_are_small_and_said_while_written()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        var ini = Path.Combine(sb.Root, "mods", "Config Mod", "SKSE", "Plugins", "ConfigMod.ini");
        var (size, time) = (new FileInfo(ini).Length, File.GetLastWriteTimeUtc(ini).Ticks);
        var old = Path.Combine(ws.CacheDir, "hashes.json");
        var file = Path.Combine(ws.CacheDir, "file-hashes.json");
        File.Delete(TestSupport.Fence.Own(sb.Root, file));   // the sandbox ran inventory: as 0.2.3 left it, there is only the old file
        Json.Write(old, new Dictionary<string, HashCache.Entry> { [ini] = new(size, time, "0123abc") });

        var h = HashCache.Load(ws);
        Assert.Equal("0123abc", h.Get(ini, size, time), "0.2.3's file is taken over");
        var log = new RunLog { Quiet = true };
        var every = RunLog.Meter.PlainEvery;
        try { RunLog.Meter.PlainEvery = TimeSpan.Zero; h.Save(log); } finally { RunLog.Meter.PlainEvery = every; }
        Assert.True(log.Lines.Any(l => l.Contains("writing the file hashes to the disk")), "the screen says what it does: " + string.Join(" | ", log.Lines));
        Assert.True(File.Exists(file) && !File.Exists(old), "one file, the new one");
        var again = HashCache.Load(ws);
        Assert.Equal("0123abc", again.Get(ini, size, time), "and read back");
        Assert.Equal(0, again.Misses, "nothing hashed again");

        var day = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, day);
        again.Save(log);
        Assert.Equal(day, File.GetLastWriteTimeUtc(file), "nothing changed: not written again");
        File.WriteAllText(file, "{ broken");
        var broken = HashCache.Load(ws);
        broken.Get(ini, size, time);
        Assert.Equal(1, broken.Misses, "a broken file: hashed again, no error");
    }
}
