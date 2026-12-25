using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Setup;

namespace Concord.Tests;

/// <summary>Concord Desktop's setup steps: the folder check (M21), Also found (M20), init --no-default (M18), the checklist
/// per mode (M22 + M24), the AI-app detection places (DESIGN 11.2), connect (M23) and the plugin marketplace (M26).
/// Everything in temp folders: no real MO2, AI app or last-workspace.txt is read or written.</summary>
public static class SetupGuiTests
{
    private static string Temp() => Directory.CreateTempSubdirectory("concord-gui-").FullName;

    private static string Touch(string path, string text = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>An MO2 folder: ModOrganizer.ini (gameName, optional folder settings) and the named profiles.</summary>
    private static string Mo2(string dir, string? game = "Skyrim Special Edition", string[]? profiles = null, string settings = "")
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "ModOrganizer.ini"),
            $"[General]\n{(game != null ? $"gameName={game}\n" : "")}gamePath=@ByteArray(C:\\\\Games\\\\Skyrim)\nselected_profile=@ByteArray(Default)\n" +
            (settings.Length > 0 ? $"[Settings]\n{settings}\n" : ""));
        foreach (var p in profiles ?? ["Default"]) Directory.CreateDirectory(Path.Combine(dir, "profiles", p));
        return dir;
    }

    private static void Clean(string dir)
    {
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---------------- M21 ----------------

    [Test]
    public static void Folder_check_gives_each_verdict()
    {
        var t = Temp();
        try
        {
            var ok = Mo2(Path.Combine(t, "Frostfall Odyssey"), profiles: ["Default", "Survival"]);
            var v = FolderCheck.Check(ok);
            Assert.Equal("ok", v.Verdict, "an MO2 folder with profiles");
            Assert.Equal("Default|Survival", string.Join("|", v.Profiles), "its profiles");
            Assert.Equal("Skyrim Special Edition", v.Game, "gameName read through IniFile");
            Assert.Equal("other-game", FolderCheck.Check(Mo2(Path.Combine(t, "fo4"), "Fallout 4")).Verdict, "another game");
            Assert.Contains("Fallout 4", FolderCheck.Check(Path.Combine(t, "fo4")).Message, "the message names the game");
            var empty = Mo2(Path.Combine(t, "empty"), profiles: []);
            Assert.Equal("no-profiles", FolderCheck.Check(empty).Verdict, "an empty profiles folder");
            File.WriteAllText(Path.Combine(t, "noprof.ini"), "");
            Directory.CreateDirectory(Path.Combine(t, "noprofdir"));
            File.WriteAllText(Path.Combine(t, "noprofdir", "ModOrganizer.ini"), "[General]\ngameName=Skyrim Special Edition\n");
            Assert.Equal("no-profiles", FolderCheck.Check(Path.Combine(t, "noprofdir")).Verdict, "no profiles folder at all");
            Assert.Equal("ok", FolderCheck.Check(Mo2(Path.Combine(t, "nogame"), game: null)).Verdict, "no gameName: read as before");

            var mods = Directory.CreateDirectory(Path.Combine(ok, "mods", "SomeMod")).FullName;
            v = FolderCheck.Check(mods);
            Assert.Equal("inside-mo2", v.Verdict, "a mod folder inside the instance");
            Assert.True(FolderCheck.Same(ok, v.Use!), "use = the instance");
            Assert.Equal("ok", v.UseVerdict, "the instance's own verdict");
            Assert.Equal("Default", v.Selected, "the profile MO2 has selected there");
            var fo4Mods = Directory.CreateDirectory(Path.Combine(t, "fo4", "mods", "X")).FullName;
            Assert.Equal("other-game", FolderCheck.Check(fo4Mods).UseVerdict, "inside another game's MO2: re-checked, not ok");

            // an instance whose mods folder is elsewhere: found through the known instances' real folder settings
            var external = Directory.CreateDirectory(Path.Combine(t, "elsewhere", "mods", "Far Mod")).FullName;
            var far = Mo2(Path.Combine(t, "far"), settings: $"mod_directory={Path.Combine(t, "elsewhere", "mods").Replace('\\', '/')}");
            Assert.Equal("not-mo2", FolderCheck.Check(external).Verdict, "not found without the known instance");
            v = FolderCheck.Check(external, [far]);
            Assert.Equal("inside-mo2", v.Verdict, "found through mod_directory");
            Assert.True(FolderCheck.Same(far, v.Use!), "use = that instance");

            var exe = Touch(Path.Combine(ok, "ModOrganizer.exe"));
            v = FolderCheck.Check(exe);
            Assert.Equal("ok", v.Verdict, "a dropped ModOrganizer.exe checks its folder");
            Assert.Equal("ModOrganizer.exe", v.DroppedFile, "the file dropped");
            Assert.True(FolderCheck.Same(ok, v.Use!), "use = its folder");
            Assert.Equal("ok", FolderCheck.Check(Path.Combine(ok, "ModOrganizer.ini")).Verdict, "a dropped ModOrganizer.ini");

            var global = Path.Combine(t, "MO2 app");
            Touch(Path.Combine(global, "ModOrganizer.exe"));
            Assert.Equal("global-exe", FolderCheck.Check(global).Verdict, "an exe without ModOrganizer.ini");
            var vortex = Path.Combine(t, "staging");
            Touch(Path.Combine(vortex, "__vortex_staging_folder"));
            Assert.Equal("vortex", FolderCheck.Check(vortex).Verdict, "a Vortex staging marker");
            Touch(Path.Combine(t, "Vortex", "Vortex.exe"));
            Assert.Equal("vortex", FolderCheck.Check(Path.Combine(t, "Vortex")).Verdict, "Vortex.exe");
            Directory.CreateDirectory(Path.Combine(t, "appdata", "Vortex", "skyrimse"));
            Assert.Equal("vortex", FolderCheck.Check(Path.Combine(t, "appdata", "Vortex", "skyrimse"), appData: Path.Combine(t, "appdata")).Verdict, "under %APPDATA%\\Vortex");

            var game = Path.Combine(t, "Skyrim Special Edition");
            Touch(Path.Combine(game, "SkyrimSE.exe"));
            var plays = Mo2(Path.Combine(t, "plays"));
            File.WriteAllText(Path.Combine(plays, "ModOrganizer.ini"), $"[General]\ngameName=Skyrim Special Edition\ngamePath={game.Replace('\\', '/')}\n");
            v = FolderCheck.Check(game, [plays]);
            Assert.Equal("game-folder", v.Verdict, "the game's own folder");
            Assert.Equal(1, v.UsedBy.Count, "the instance that plays it");
            Assert.Contains("plays this game folder", v.Message, "named in the message");
            Touch(Path.Combine(t, "wj", "Wabbajack.exe"));
            Assert.Equal("wabbajack-app", FolderCheck.Check(Path.Combine(t, "wj")).Verdict, "Wabbajack itself");
            Assert.Equal("not-a-folder", FolderCheck.Check(Touch(Path.Combine(t, "notes.txt"))).Verdict, "another file");
            Assert.Equal("not-found", FolderCheck.Check(Path.Combine(t, "gone")).Verdict, "a path that is gone");
            Directory.CreateDirectory(Path.Combine(t, "plain"));
            Assert.Equal("not-mo2", FolderCheck.Check(Path.Combine(t, "plain")).Verdict, "nothing known");

            var unicode = Mo2(Path.Combine(t, "Türkçe 日本 list"));
            Assert.Equal("ok", FolderCheck.Check(unicode).Verdict, "a non-ASCII instance path");
            Assert.Equal(12, new[] { "ok", "inside-mo2", "other-game", "no-profiles", "global-exe", "vortex", "game-folder", "wabbajack-app",
                "not-a-folder", "not-found", "unreadable", "not-mo2" }.Select(x => FolderCheck.Message(x, "p")).Distinct().Count(), "a sentence per verdict");
        }
        finally { Clean(t); }
    }

    // ---------------- M20 ----------------

    [Test]
    public static void Also_found_reads_nxmhandler_and_wabbajack()
    {
        var t = Temp();
        try
        {
            var la = Path.Combine(t, "Local");
            var globalInst = Mo2(Path.Combine(la, "ModOrganizer", "Skyrim Special Edition"));
            Mo2(Path.Combine(la, "ModOrganizer", "Fallout 4"), "Fallout 4");
            var portable = Mo2(Path.Combine(t, "Portable MO2"));
            var noIni = Path.Combine(t, "MO2 app");
            Touch(Path.Combine(noIni, "ModOrganizer.exe"));
            string Qt(string p) => p.Replace("\\", "\\\\");
            Touch(Path.Combine(la, "ModOrganizer", "nxmhandler.ini"),
                "[handlers]\nsize=4\n1\\games=\"skyrimse,skyrim\"\n" +
                $"1\\executable={Qt(Path.Combine(portable, "ModOrganizer.exe"))}\n1\\arguments=\n" +
                $"2\\executable={Qt(Path.Combine(noIni, "ModOrganizer.exe"))}\n" +
                "3\\executable=C:\\\\Program Files\\\\Vortex\\\\Vortex.exe\n3\\arguments=-d\n" +
                // the global instance's own folder, with a trailing slash: one row with both sources
                $"4\\executable={Qt(Path.Combine(globalInst, "ModOrganizer.exe"))}\n");
            var listDir = Mo2(Path.Combine(t, "Lists", "Northern Lights"));
            var saved = Path.Combine(la, "Wabbajack", "saved_settings");
            Touch(Path.Combine(saved, "install-settings-a1.json"),
                new JsonObject { ["ModListLocation"] = "C:/x.wabbajack", ["InstallLocation"] = listDir.Replace('\\', '/') + "/", ["Metadata"] = new JsonObject { ["Title"] = "Northern Lights" } }.ToJsonString());
            Touch(Path.Combine(saved, "install-settings-b2.json"), new JsonObject { ["InstallLocation"] = Path.Combine(t, "Deleted List") }.ToJsonString());
            Touch(Path.Combine(saved, "install-settings-c3.json"), "{ not json");
            // the portable folder named again by Wabbajack with another spelling
            Touch(Path.Combine(saved, "install-settings-d4.json"), new JsonObject { ["InstallLocation"] = portable.ToUpperInvariant() + "\\" }.ToJsonString());

            var list = InstanceHints.Find(la, [Path.Combine(t, "Lists", "Northern Lights")], Path.Combine(t, "Roaming"));
            Assert.Equal(4, list.Instances.Count, "global SSE + global FO4 + portable + the Wabbajack list (picked again: merged)");
            var g = list.Instances.Single(i => FolderCheck.Same(i.Path, globalInst));
            Assert.Equal("global|nxmhandler", string.Join("|", g.FoundBy), "the same folder from two sources is one row");
            Assert.Equal("global", g.Kind, "kind");
            Assert.Equal("Default", g.SelectedProfile, "selected profile through @ByteArray");
            var p = list.Instances.Single(i => FolderCheck.Same(i.Path, portable));
            Assert.Equal("nxmhandler|wabbajack", string.Join("|", p.FoundBy), "merged by full path, case and slashes ignored");
            Assert.Equal(portable, p.Path, "the first spelling kept");
            var w = list.Instances.Single(i => i.Title == "Northern Lights");
            Assert.Equal("wabbajack|picked", string.Join("|", w.FoundBy), "picked folder merged into the Wabbajack row");
            Assert.Equal("ok", w.Check.Verdict, "each row has its folder check");
            Assert.Equal("other-game", list.Instances.Single(i => i.Path.EndsWith("Fallout 4")).Check.Verdict, "a non-Skyrim instance is greyed, not hidden");
            Assert.False(list.Instances.Any(i => FolderCheck.Same(i.Path, noIni)), "an exe without ModOrganizer.ini adds no row");
            Assert.True(list.Skipped.VortexSeen, "Vortex noted");
            Assert.Equal(1, list.Skipped.WabbajackGone, "a record whose folder is gone is counted");
            Assert.Equal(1, list.Skipped.Unreadable.Count, "broken JSON skipped and named");

            var json = JsonNode.Parse(Concord.Core.Util.Json.Serialize(list))!;
            Assert.True(json["instances"]![0]!["found_by"] is JsonArray && json["skipped"]!["wabbajack_gone"]!.GetValue<int>() == 1 &&
                        json["instances"]![0]!["check"]!["verdict"] != null && json["skipped"]!["vortex_seen"]!.GetValue<bool>(), "the JSON field names");

            File.WriteAllText(Path.Combine(la, "ModOrganizer", "nxmhandler.ini"), "\u0001\u0002garbage[[[\nsize=x");
            Directory.Delete(saved, true);
            var inside = Path.Combine(t, "Portable MO2 b");
            Directory.CreateDirectory(Path.Combine(inside, "tools", "Concord"));
            File.WriteAllText(Path.Combine(inside, "ModOrganizer.ini"), "[General]\ngameName=Skyrim Special Edition\n");
            var around = InstanceHints.Find(la, program: Path.Combine(inside, "tools", "Concord") + "\\");
            Assert.True(around.Instances.Any(i => FolderCheck.Same(i.Path, inside) && i.FoundBy.Contains("around")), "Concord unpacked inside a portable Mod Organizer sees it");
            list = InstanceHints.Find(la);
            Assert.Equal(2, list.Instances.Count, "a garbled hint file adds no rows and no error");
            Assert.Equal(0, InstanceHints.Find(Path.Combine(t, "nothing")).Instances.Count, "nothing there: an empty list");
        }
        finally { Clean(t); }
    }

    // ---------------- CLI: M18, M20, M21, capabilities ----------------

    private static (int Code, string Out) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var err = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(err);
        try
        {
            var code = Concord.Cli.Program.Dispatch(args);
            // stdout only on success (JSON answers); the error text too on a failure
            return (code, code == 1 ? sw + err.ToString() : sw.ToString());
        }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    [Test]
    public static void Init_no_default_leaves_the_cli_default_alone()
    {
        using var sb = new Sandbox();
        var last = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!, "Concord", "last-workspace.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(last)!);
        var had = File.Exists(last) ? File.ReadAllBytes(last) : null;
        try
        {
            File.WriteAllBytes(last, Encoding.UTF8.GetBytes(@"C:\Some\Other\Workspace"));
            var before = File.ReadAllBytes(last);
            var stamp = File.GetLastWriteTimeUtc(last);
            var ws = Path.Combine(sb.Root, "ws2");
            var (code, text) = Cli("init", "--instance", sb.Root, "--profile", "Test", "--workspace", ws, "--no-default");
            Assert.True(code is 0 or 2, $"init ran ({text})");
            Assert.Contains("default:   unchanged", text, "says so");
            Assert.True(File.ReadAllBytes(last).SequenceEqual(before), "last-workspace.txt byte-identical");
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(last), "and not rewritten");
            Assert.True(File.Exists(Path.Combine(ws, "workspace.json")), "the workspace is made");
            (code, text) = Cli("init", "--instance", Path.Combine(sb.Root, "mods"), "--profile", "Test", "--workspace", ws, "--no-default");
            Assert.Equal(1, code, "a mods folder is no instance");
            Assert.Contains("concord init --instance", text, "the folder to use");
        }
        finally
        {
            if (had != null) File.WriteAllBytes(last, had); else File.Delete(last);
        }
    }

    /// <summary>The window's setup init (--default-if-none, Grok p402 (a)) with last-workspace.txt as `start` (null: no file);
    /// returns the file's text after it and init's output.</summary>
    private static (string? After, string Out, string Ws) SetupInit(Sandbox sb, string? start)
    {
        var last = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!, "Concord", "last-workspace.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(last)!);
        if (start != null) File.WriteAllText(last, start); else File.Delete(last);
        var ws = Path.Combine(sb.Root, "ws_setup");
        var (code, outText) = Cli("init", "--instance", sb.Root, "--profile", "Test", "--workspace", ws, "--default-if-none");
        Assert.True(code is 0 or 2, $"init ran ({outText})");
        Assert.True(File.Exists(Path.Combine(ws, "workspace.json")), "the workspace is made");
        return (File.Exists(last) ? File.ReadAllText(last).Trim() : null, outText, ws);
    }

    /// <summary>Keeps the test LOCALAPPDATA's last-workspace.txt as it was around one test.</summary>
    private static void KeepLast(Action body)
    {
        var last = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!, "Concord", "last-workspace.txt");
        var had = File.Exists(last) ? File.ReadAllBytes(last) : null;
        try { body(); }
        finally { if (had != null) File.WriteAllBytes(last, had); else File.Delete(last); }
    }

    [Test]
    public static void Setup_init_makes_its_list_the_default_when_there_is_none() => KeepLast(() =>
    {
        using var sb = new Sandbox();
        var (after, text, ws) = SetupInit(sb, null);
        Assert.Equal(ws, after, "no last-workspace.txt: the setup's list is the default (an AI app added later finds it)");
        Assert.Contains("default:   commands that only read use this one", text, "says so");
        (after, _, ws) = SetupInit(sb, "  \r\n");
        Assert.Equal(ws, after, "an empty last-workspace.txt counts as none");
    });

    [Test]
    public static void Setup_init_leaves_a_usable_default_alone() => KeepLast(() =>
    {
        using var sb = new Sandbox();
        var other = Path.Combine(sb.Root, "ws_other");
        var (code, text) = Cli("init", "--instance", sb.Root, "--profile", "Test", "--workspace", other, "--no-default");
        Assert.True(code is 0 or 2, $"the other list ({text})");
        var last = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!, "Concord", "last-workspace.txt");
        // a trailing newline init itself never writes: the bytes staying as they are shows the file was not rewritten
        var (after, outText, _) = SetupInit(sb, other + "\r\n");
        Assert.Equal(other, after, "an AI app already set up keeps its list");
        Assert.Contains("default:   unchanged", outText, "says so");
        Assert.Equal(other + "\r\n", File.ReadAllText(last), "and the file is not rewritten");
    });

    [Test]
    public static void Setup_init_replaces_a_default_whose_folder_is_gone() => KeepLast(() =>
    {
        using var sb = new Sandbox();
        var gone = Path.Combine(sb.Root, "ws_deleted");
        var (after, text, ws) = SetupInit(sb, gone);
        Assert.Equal(ws, after, "a default whose folder was deleted or moved counts as none");
        Assert.Contains($"(was {gone})", text, "names the old one");
        // a folder that is there but is no list (no workspace.json) is no default either
        var notAList = Path.Combine(sb.Root, "not_a_list");
        Directory.CreateDirectory(notAList);
        (after, _, ws) = SetupInit(sb, notAList);
        Assert.Equal(ws, after, "a folder without workspace.json counts as none");
    });

    [Test]
    public static void Instances_and_the_folder_check_answer_json()
    {
        using var sb = new Sandbox();
        var (code, text) = Cli("instances", "--check", sb.Root, "--json");
        Assert.Equal(0, code, "exit 0 whatever the verdict");
        var o = JsonNode.Parse(text)!;
        Assert.Equal("ok", o["verdict"]!.GetValue<string>(), "the sandbox instance");
        Assert.True(o["profiles"] is JsonArray && o["used_by"] is JsonArray && o["path"] != null && o["message"] != null, "the fields the window reads");
        (code, text) = Cli("instances", "--check", Path.Combine(sb.Root, "mods", "Dll Mod"), "--json");
        Assert.Equal("inside-mo2", JsonNode.Parse(text)!["verdict"]!.GetValue<string>(), "a mod folder");
        Assert.Equal("Test", JsonNode.Parse(text)!["selected"]!.GetValue<string>(), "selected");
        (code, text) = Cli("instances", "--json", "--picked", sb.Root);
        var list = JsonNode.Parse(text)!;
        Assert.True(list["instances"]!.AsArray().Any(i => i!["found_by"]!.AsArray().Any(f => f!.GetValue<string>() == "picked")), "a picked folder is a row");
        (code, text) = Cli("instances");
        Assert.Contains("picked before", Cli("instances", "--picked", sb.Root).Out, "the console names the source");
        // the mode step's AI apps, before any workspace (web B's B1)
        (code, text) = Cli("setup", "--apps-only", "--json");
        Assert.Equal(0, code, "setup --apps-only: " + text);
        Assert.True(JsonNode.Parse(text)!["ai_apps"]!.AsArray().Any(a => a!["id"]!.GetValue<string>() == "claude-code"), "the apps table, Claude Code included");
        (code, text) = Cli("capabilities", "--json");
        var caps = JsonNode.Parse(text)!["capabilities"]!.AsArray().Select(c => c!.GetValue<string>()).ToList();
        // the window's names (Concord.Desktop Bridge/CommandPolicy.cs Capability), exactly as it spells them, plus the setup ones
        foreach (var c in new[] { "init-no-default", "init-default-if-none", "offline", "progress-jsonl", "cancel-file", "exit-busy", "instances-json", "instances-check",
                                  "setup-json", "connect", "status-json" })
            Assert.True(caps.Contains(c), $"capability {c}");
    }

    // ---------------- detection (DESIGN 11.2) ----------------

    private static AppEnv Env(string t, Dictionary<string, string>? vars = null)
    {
        vars ??= [];
        var home = Path.Combine(t, "home");
        Directory.CreateDirectory(home);
        return new AppEnv(home, Path.Combine(t, "Roaming"), Path.Combine(t, "Local"), n => vars.GetValueOrDefault(n));
    }

    [Test]
    public static void Detection_reads_the_newest_place_first()
    {
        var t = Temp();
        try
        {
            var vars = new Dictionary<string, string>();
            var env = Env(t, vars);
            AiApp App(string id) => AiApps.Detect(env).Single(a => a.Id == id);
            Assert.False(AiApps.Detect(env).Any(a => a.Found), "nothing there: nothing found");
            Assert.True(App("claude-desktop").LookedIn.Count == 2 && App("claude-desktop").LookedIn[1].Contains("Claude_pzs8sxrjxfjjc"), "both Claude desktop places named");

            Touch(Path.Combine(env.Home, ".claude.json"), "{\"mcpServers\":{\"concord\":{\"command\":\"x\"}}}");
            Assert.True(App("claude-code").Found && App("claude-code").Concord == true && App("claude-code").HouseCarl == false, "home .claude.json");
            vars["CLAUDE_CONFIG_DIR"] = "";
            Assert.True(App("claude-code").Found, "an empty CLAUDE_CONFIG_DIR counts as unset");
            vars["CLAUDE_CONFIG_DIR"] = Path.Combine(t, "cc");
            Assert.False(App("claude-code").Found, "CLAUDE_CONFIG_DIR set: home's file is not Claude Code's");
            Touch(Path.Combine(t, "cc", ".claude.json"), "{}");
            Assert.True(App("claude-code").Found && App("claude-code").Concord == false, "CLAUDE_CONFIG_DIR\\.claude.json");
            Touch(Path.Combine(t, "cc", "plugins", "installed_plugins.json"), "{\"version\":2,\"plugins\":{\"concord@concord\":[{\"scope\":\"user\"}]}}");
            Assert.Equal(true, App("claude-code").Plugin, "the plugin installed");
            vars["PATH"] = Path.Combine(t, "bin");
            Touch(Path.Combine(t, "bin", "codex.cmd"));
            Assert.True(App("codex").Found && App("codex").FoundBy[0].EndsWith("codex.cmd"), "codex on PATH");
            vars["CODEX_HOME"] = Path.Combine(t, "cx");
            Touch(Path.Combine(t, "cx", "config.toml"), "[mcp_servers.housecarl]\ncommand = 'C:\\x\\housecarl-mcp.exe'\n");
            Assert.True(App("codex").HouseCarl == true && App("codex").Concord == false, "Codex's servers from config.toml");

            Touch(Path.Combine(env.LocalAppData, "Packages", "Claude_pzs8sxrjxfjjc", "LocalCache", "Roaming", "Claude", "claude_desktop_config.json"), "{\"mcpServers\":{}}");
            Assert.True(App("claude-desktop").Found && App("claude-desktop").ConfigFile.Contains("Packages"), "the MSIX folder only");
            Touch(Path.Combine(env.AppData, "Code", "User", "mcp.json"), "{ // comment\n \"servers\": { \"concord\": {}, }\n}");
            Assert.True(App("vscode").Found && App("vscode").ConfigKey == "servers" && App("vscode").Concord == true, "the older VS Code file (JSONC)");
            Touch(Path.Combine(env.Home, ".copilot", "mcp-config.json"), "{\"mcpServers\":{}}");
            Assert.True(App("vscode").ConfigFile.Contains(".copilot") && App("vscode").ConfigKey == "mcpServers" && App("vscode").FoundBy.Count == 2,
                "both there: the .copilot file is the one reported");
            Touch(Path.Combine(env.Home, ".codeium", "windsurf", "mcp_config.json"), "{}");
            Assert.True(App("windsurf").ConfigFile.Contains(".codeium"), "only the old Windsurf file");
            Touch(Path.Combine(env.AppData, "devin", "mcp_config.json"), "{}");
            Assert.True(App("windsurf").ConfigFile.Contains("devin"), "devin first");
            Touch(Path.Combine(env.Home, ".cursor", "mcp.json"), "not json");
            Assert.True(App("cursor").Found && App("cursor").Concord == null, "an unreadable file: found, state unknown");
            Assert.Equal("solo", Checklist.ResolveMode(null, AiApps.Detect(env)).Mode, "solo while no app has Concord");
            Touch(Path.Combine(t, "cc", ".claude.json"), "{\"mcpServers\":{\"concord\":{}}}");
            Assert.Equal("ai", Checklist.ResolveMode(null, AiApps.Detect(env)).Mode, "ai when an app has Concord");
            Assert.Equal("solo", Checklist.ResolveMode("solo", AiApps.Detect(env)).Mode, "--mode wins");
        }
        finally { Clean(t); }
    }

    // ---------------- M22 / M24 ----------------

    [Test]
    public static void Checklist_rows_per_mode()
    {
        using var sb = new Sandbox();
        var t = Temp();
        try
        {
            var env = Env(t);
            Touch(Path.Combine(env.Home, ".claude.json"), "{}");
            Touch(Path.Combine(env.Home, ".cursor", "mcp.json"), "{}");
            var apps = AiApps.Detect(env);
            var pre = Preflight.Run(new Instance(sb.Root), "Test");
            var solo = Checklist.Build(pre, new Instance(sb.Root), null, apps);
            Assert.Equal("solo", solo.Mode, "no app has Concord: solo");
            Assert.Equal("windows|dotnet|mo2|game|skse", string.Join("|", solo.Rows.Where(r => r.Need == "required").Select(r => r.Id)), "the required rows");
            Assert.True(solo.Blocked && solo.Rows.Single(r => r.Id == "skse").Status == "missing", "no game in the sandbox: SKSE missing blocks");
            Assert.False(solo.Rows.Any(r => r.Section == "ai_app" || r.Id is "devbench" or "ffmpeg"), "no AI rows on its own");
            Assert.Equal("devbench|ffmpeg|skylink|mo2_agent_control", string.Join("|", solo.Hidden.Select(h => h.Id)), "named as not shown");
            Assert.Equal("suggested", solo.Rows.Single(r => r.Id == "address_library").Need, "Address Library is suggested (Q10)");
            var hc = solo.Rows.Single(r => r.Id == "housecarl");
            Assert.True(hc.Need == "suggested" && hc.Link!.Contains("181738") && hc.Without != null, "houseCARL row: link and what still works");
            var ai = Checklist.Build(pre, new Instance(sb.Root), "ai", apps);
            Assert.Equal("claude-code", string.Join("|", ai.Apps), "the one-click app found is picked");
            var cc = ai.Rows.Single(r => r.Id == "concord_in_claude_code");
            Assert.True(cc.Need == "required" && cc.Status == "todo" && cc.Action == "connect claude-code --part server" && cc.Part == "server", "Concord in Claude Code: to do");
            Assert.True(ai.Rows.Any(r => r.Id == "claude_code_plugin") && ai.Rows.Any(r => r.Id == "concord_in_cursor" && r.Action == "connect cursor --print"),
                "plugin row; Cursor gets lines to copy");
            Assert.True(ai.Rows.Any(r => r.Id == "devbench") && ai.Hidden.Count == 0, "AI-only rows in ai mode");
            var both = Checklist.Build(pre, new Instance(sb.Root), "ai", apps, ["claude-code", "codex"]);
            Assert.True(both.Rows.Any(r => r.Id == "concord_in_codex") && both.Rows.Any(r => r.Id == "codex_guide"), "--apps picks Codex too");
            Assert.Equal(both.Rows.Count(r => r.Need == "required"), both.RequiredTotal, "the count");

            // the CLI: JSON only on stdout, the same rows, state\checklist.json; the console's print groups them
            var saved = (Environment.GetEnvironmentVariable("USERPROFILE"), Environment.GetEnvironmentVariable("APPDATA"));
            Environment.SetEnvironmentVariable("USERPROFILE", env.Home);
            Environment.SetEnvironmentVariable("APPDATA", env.AppData);
            // toolupd024: setup puts a cut-off tool update right before it looks (the window asks setup after a Stop)
            var concord = ToolFinder.ConcordDirOverride;
            ToolFinder.ConcordDirOverride = Path.Combine(t, "Concord");
            Assert.True(ToolFinder.ToolsDir.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase), "a made-up tools folder");
            Directory.CreateDirectory(Path.Combine(ToolFinder.ToolsDir, "ffmpeg.old-20260101-120000"));
            try
            {
                var (code, text) = Cli("setup", "--json", "--mode", "solo", "--workspace", sb.Ws);
                Assert.True(Directory.Exists(Path.Combine(ToolFinder.ToolsDir, "ffmpeg")), "the old copy is back");
                Directory.Delete(Path.Combine(ToolFinder.ToolsDir, "ffmpeg"));
                Assert.Equal(2, code, "blocked: exit 2");
                var j = JsonNode.Parse(text)!;
                Assert.Equal("solo", j["mode"]!.GetValue<string>(), "mode");
                Assert.Equal("--mode", j["mode_source"]!.GetValue<string>(), "mode source");
                Assert.True(j["blocked"]!.GetValue<bool>() && j["required_left"]!.GetValue<int>() > 0, "blocked + required_left");
                var row = j["rows"]!.AsArray().First()!;
                foreach (var f in new[] { "id", "need", "section", "modes", "name", "status", "detail", "adds" })
                    Assert.True(row[f] != null, $"row field {f}");
                Assert.True(j["ai_apps"]!.AsArray().Count == 6 && j["checks"] is JsonArray, "ai_apps + the preflight checks");
                Assert.True(j["concord"]!["version"] != null && j["hidden"]!.AsArray().Count == 4, "concord version, the rows not shown");
                Assert.True(File.Exists(sb.State("checklist.json")), "state\\checklist.json");
                var console = sb.Run("setup", "--mode", "solo").Text;
                Assert.Contains("Required: ", console, "grouped: required");
                Assert.Contains("Suggested for Concord:", console, "grouped: suggested");
                Assert.Contains("Do this:", console, "the fix line");
                Assert.Equal(1, Cli("setup", "--json", "--mode", "both", "--workspace", sb.Ws).Code, "an unknown mode is refused");
                var plain = sb.Run("setup").Text;
                Assert.False(plain.Contains("Required: "), "plain setup prints as before");
            }
            finally
            {
                ToolFinder.ConcordDirOverride = concord;
                Environment.SetEnvironmentVariable("USERPROFILE", saved.Item1);
                Environment.SetEnvironmentVariable("APPDATA", saved.Item2);
            }
        }
        finally { Clean(t); }
    }

    // ---------------- M23: Codex ----------------

    private const string UserToml = "# my Codex settings\r\nmodel = \"gpt-5\"\r\n\r\n[mcp_servers.other]\r\ncommand = \"C:\\\\tools\\\\other.exe\"  # odd quoting\r\nargs = ['x', \"y\"]\r\n";

    private static ConnectResult Codex(AppEnv env, string part, bool undo = false, bool dryRun = false, bool yes = true, bool note = false,
        string? hc = @"C:\hc\housecarl-mcp.exe", bool onlyByEnv = false, string? plugin = null) =>
        Connect.Run("codex", part, undo, dryRun, yes, false, note, env, @"C:\Concord\concord.exe", plugin ?? @"C:\nowhere", hc, onlyByEnv);

    [Test]
    public static void Codex_server_add_and_undo_are_byte_identical()
    {
        foreach (var (label, content) in new[]
                 {
                     ("CRLF", Encoding.UTF8.GetBytes(UserToml)),
                     ("LF", Encoding.UTF8.GetBytes(UserToml.Replace("\r\n", "\n"))),
                     ("BOM", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(UserToml)]),
                     ("no final line break", Encoding.UTF8.GetBytes(UserToml.TrimEnd())),
                     ("new file", null!),
                 })
        {
            var t = Temp();
            try
            {
                var env = Env(t, new() { ["CODEX_HOME"] = Path.Combine(t, "codex") });
                var file = Path.Combine(t, "codex", "config.toml");
                if (content != null) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllBytes(file, content); }
                var dry = Codex(env, "server", dryRun: true);
                Assert.Equal("dry-run", dry.State, $"{label}: dry run");
                Assert.True(content == null ? !File.Exists(file) : File.ReadAllBytes(file).SequenceEqual(content), $"{label}: a dry run writes nothing");
                Assert.Equal("needs-yes", Codex(env, "server", yes: false).State, $"{label}: without --yes nothing is written");
                var add = Codex(env, "server");
                Assert.Equal("added", add.State, $"{label}: added ({add.Message})");
                var text = File.ReadAllText(file);
                Assert.Contains("# >>> concord", text, $"{label}: marker");
                Assert.Contains("tool_timeout_sec = 1260", text, $"{label}: timeouts");
                Assert.Contains("command = 'C:\\Concord\\concord.exe'", text, $"{label}: a literal string keeps the backslashes");
                Assert.False(text.Contains("CONCORD_HOUSECARL"), $"{label}: no env table when Concord finds houseCARL itself");
                var model = Tomlyn.Toml.ToModel(text);
                Assert.True(((Tomlyn.Model.TomlTable)model["mcp_servers"]).ContainsKey("concord"), $"{label}: valid TOML with the table");
                if (content != null)
                {
                    Assert.True(File.Exists(add.Backup!) && File.ReadAllBytes(add.Backup!).SequenceEqual(content), $"{label}: backup first");
                    if (label == "CRLF") Assert.False(text.Replace("\r\n", "").Contains('\n'), "CRLF kept");
                    if (label == "LF") Assert.False(text.Contains('\r'), "LF kept");
                }
                Assert.Equal("already", Codex(env, "server").State, $"{label}: twice = already");
                var undo = Codex(env, "server", undo: true);
                Assert.Equal("removed", undo.State, $"{label}: undo ({undo.Message})");
                if (content == null) Assert.False(File.Exists(file), "new file: gone again");
                else Assert.True(File.ReadAllBytes(file).SequenceEqual(content), $"{label}: byte-identical after undo");
                Assert.Equal("not-added", Codex(env, "server", undo: true).State, $"{label}: undo twice");
            }
            finally { Clean(t); }
        }
    }

    [Test]
    public static void Codex_files_that_are_not_utf8_are_refused_and_left_alone()
    {
        // 0.2.0 review, LATER 4: "é" saved as ANSI came back as a replacement character
        foreach (var (label, enc) in new[] { ("ANSI", Encoding.Latin1), ("UTF-16", Encoding.Unicode) })
        {
            var t = Temp();
            try
            {
                var env = Env(t, new() { ["CODEX_HOME"] = Path.Combine(t, "codex") });
                var plugin = Path.Combine(t, "plugin");
                Touch(Path.Combine(plugin, "skills", "concord", "SKILL.md"), "---\nname: concord\ndescription: x\n---\n\nBody.\n");
                var toml = Path.Combine(t, "codex", "config.toml");
                var md = Path.Combine(t, "codex", "AGENTS.md");
                Directory.CreateDirectory(Path.GetDirectoryName(toml)!);
                File.WriteAllBytes(toml, enc.GetBytes("# café\nmodel = \"x\"\n"));
                File.WriteAllBytes(md, enc.GetBytes("Règles.\n"));
                var (tomlWas, mdWas) = (File.ReadAllBytes(toml), File.ReadAllBytes(md));

                var r = Codex(env, "server");
                Assert.True(r.State == "failed" && r.Exit == 2, $"{label}: config.toml refused ({r.State})");
                Assert.Contains("not saved as UTF-8", r.Message, "the plain reason");
                Assert.True(File.ReadAllBytes(toml).SequenceEqual(tomlWas), $"{label}: config.toml as it was");

                r = Codex(env, "guide", note: true, plugin: plugin);
                Assert.Contains("not saved as UTF-8", string.Join(" ", r.Notes), "the note is refused");
                Assert.Equal(2, r.Exit, "exit 2");
                Assert.True(File.ReadAllBytes(md).SequenceEqual(mdWas), $"{label}: AGENTS.md as it was");
                Assert.Equal("removed", Codex(env, "guide", undo: true, plugin: plugin).State, "the undo still takes the skills out");
                Assert.True(File.ReadAllBytes(md).SequenceEqual(mdWas), $"{label}: AGENTS.md still as it was");
            }
            finally { Clean(t); }
        }
    }

    [Test]
    public static void Codex_never_cuts_an_edited_block_or_doubles_a_table()
    {
        var t = Temp();
        try
        {
            var env = Env(t, new() { ["CODEX_HOME"] = Path.Combine(t, "codex") });
            var file = Path.Combine(t, "codex", "config.toml");
            Touch(file, UserToml);
            Assert.Equal("added", Codex(env, "server").State, "added");
            // the user appends a server after ours: the undo still removes only Concord's block
            File.AppendAllText(file, "\r\n[mcp_servers.later]\r\ncommand = 'later.exe'\r\n");
            var withLater = File.ReadAllText(file);
            File.WriteAllText(file, withLater.Replace("tool_timeout_sec = 1260", "tool_timeout_sec = 99"));
            var edited = Codex(env, "server", undo: true);
            Assert.Equal("edited", edited.State, "an edited block is not cut");
            Assert.Contains("backup", edited.Message, "the backup is offered");
            Assert.Equal(2, edited.Exit, "exit 2");
            File.WriteAllText(file, withLater);
            Assert.Equal("removed", Codex(env, "server", undo: true).State, "unchanged block: removed");
            var after = File.ReadAllText(file);
            Assert.True(!after.Contains("concord") && after.Contains("[mcp_servers.later]") && after.StartsWith(UserToml), "the user's lines stay");

            Touch(file, "[mcp_servers.concord]\ncommand = 'mine.exe'\n");
            var outside = Codex(env, "server");
            Assert.Equal("exists-outside", outside.State, "a table added by hand is left alone");
            Assert.Equal("[mcp_servers.concord]\ncommand = 'mine.exe'\n", File.ReadAllText(file), "and the file unchanged");
            Touch(file, "[broken\n");
            Assert.Equal("toml-error", Codex(env, "server").State, "a file that does not parse is not written");

            Touch(file, "");
            var r = Codex(env, "server", onlyByEnv: true);
            Assert.Contains("CONCORD_HOUSECARL = 'C:\\hc\\housecarl-mcp.exe'", File.ReadAllText(file), "the env table when only CONCORD_HOUSECARL finds houseCARL");
            Assert.Equal("added", Codex(env, "housecarl").State, "houseCARL's own block beside it");
            Assert.Contains("[mcp_servers.housecarl]", File.ReadAllText(file), "houseCARL's table");
            Assert.Equal("removed", Codex(env, "server", undo: true).State, "Concord's block removed");
            Assert.Contains("# >>> concord housecarl", File.ReadAllText(file), "houseCARL's block stays");
            Assert.Equal("unavailable", Codex(env, "housecarl", hc: null).State, "houseCARL not installed: nothing to add");
        }
        finally { Clean(t); }
    }

    /// <summary>Grok p331: when the person wrote right before Concord's block, the undo cuts the block (and its line break)
    /// at the marker position only, keeps their line and says a blank line may stay.</summary>
    [Test]
    public static void Codex_undo_after_a_line_written_before_the_block_keeps_it()
    {
        var t = Temp();
        try
        {
            var env = Env(t, new() { ["CODEX_HOME"] = Path.Combine(t, "codex") });
            var file = Path.Combine(t, "codex", "config.toml");
            // no final line break: Concord adds two before its block; the person then writes a line between them
            Touch(file, UserToml.TrimEnd());
            Assert.Equal("added", Codex(env, "server").State, "added");
            var text = File.ReadAllText(file);
            Assert.True(text.Contains("\r\n\r\n# >>> concord\r\n"), "the start marker line after a blank line");
            File.WriteAllText(file, text.Replace("\r\n\r\n# >>> concord\r\n", "\r\n# my own note\r\n# >>> concord\r\n"));
            var undo = Codex(env, "server", undo: true);
            Assert.Equal("removed", undo.State, $"removed ({undo.Message})");
            Assert.Contains("may stay", undo.Message, "says a blank line may stay");
            var after = File.ReadAllText(file);
            Assert.True(after.StartsWith(UserToml.TrimEnd()) && after.Contains("# my own note") && !after.Contains("# >>> concord") && !after.Contains("concord.exe"),
                "the person's lines stay, Concord's block is gone");
            Tomlyn.Toml.ToModel(after);
        }
        finally { Clean(t); }
    }

    [Test]
    public static void Codex_guide_copies_skills_and_the_optional_note()
    {
        var t = Temp();
        try
        {
            var env = Env(t, new() { ["CODEX_HOME"] = Path.Combine(t, "codex") });
            var plugin = Path.Combine(t, "plugin");
            Touch(Path.Combine(plugin, "skills", "concord", "SKILL.md"), "---\nname: concord\ndescription: check a list\n---\n\nBody.\n");
            Touch(Path.Combine(plugin, "skills", "concord", "refs", "more.md"), "more");
            Touch(Path.Combine(plugin, "skills", "concord-update", "SKILL.md"), "---\nname: concord-update\ndescription: x\n---\nB\n");
            Touch(Path.Combine(plugin, "agents", "concord-mapper.md"), "---\nname: concord-mapper\ndescription: Drafts maps \"quoted\"\ntools: mcp__concord__concord_map, Read\nmodel: sonnet\n---\n\nYou draft maps.\n");
            var agentsMd = Touch(Path.Combine(t, "codex", "AGENTS.md"), "My own rules.\r\n");
            var mine = File.ReadAllBytes(agentsMd);

            var r = Codex(env, "guide", plugin: plugin);
            Assert.Equal("added", r.State, $"copied ({r.Message})");
            var skill = Path.Combine(env.Home, ".agents", "skills", "concord", "SKILL.md");
            Assert.Contains("## In Codex", File.ReadAllText(skill), "the Codex line in each skill");
            Assert.Contains("wait=600", File.ReadAllText(skill), "the wait limit");
            Assert.True(File.Exists(Path.Combine(env.Home, ".agents", "skills", "concord", "refs", "more.md")), "the skill's other files");
            var toml = Tomlyn.Toml.ToModel(File.ReadAllText(Path.Combine(t, "codex", "agents", "concord-mapper.toml")));
            Assert.Equal("concord-mapper", toml["name"], "agent name");
            Assert.Equal("Drafts maps \"quoted\"", toml["description"], "agent description");
            Assert.Contains("You draft maps.", (string)toml["developer_instructions"], "agent instructions");
            Assert.False(File.ReadAllText(Path.Combine(t, "codex", "agents", "concord-mapper.toml")).Contains("mcp__concord"), "Claude Code's tool ids dropped");
            Assert.True(File.ReadAllBytes(agentsMd).SequenceEqual(mine), "no note without --agents-note (off by default)");
            Assert.Equal(true, AiApps.Detect(env).Single(a => a.Id == "codex").Guide, "detected as copied");
            Assert.Equal("removed", Codex(env, "guide", undo: true, plugin: plugin).State, "undo");
            Assert.False(Directory.Exists(Path.Combine(env.Home, ".agents")), "every folder Concord made is gone");

            r = Codex(env, "guide", note: true, plugin: plugin);
            Assert.Equal("added", r.State, "with the note");
            var withNote = File.ReadAllText(agentsMd);
            Assert.True(withNote.StartsWith("My own rules.\r\n") && withNote.Contains("<!-- >>> concord -->"), "the note at the end, the user's text kept");
            var noteText = withNote[withNote.IndexOf("<!-- >>> concord -->", StringComparison.Ordinal)..];
            Assert.True(Encoding.UTF8.GetByteCount(noteText) < 2048, "under 2 KB");
            Assert.Equal("removed", Codex(env, "guide", undo: true, plugin: plugin).State, "undo with the note");
            Assert.True(File.ReadAllBytes(agentsMd).SequenceEqual(mine), "AGENTS.md byte-identical");

            var over = Touch(Path.Combine(t, "codex", "AGENTS.override.md"), "override");
            var stamp = File.GetLastWriteTimeUtc(over);
            r = Codex(env, "guide", note: true, plugin: plugin);
            Assert.Equal("override-present", r.State, "the note is skipped");
            Assert.Contains("AGENTS.override.md", string.Join(" ", r.Notes), "with the plain reason");
            Assert.True(File.ReadAllBytes(agentsMd).SequenceEqual(mine), "AGENTS.md untouched");
            Assert.True(File.ReadAllText(over) == "override" && File.GetLastWriteTimeUtc(over) == stamp, "the override file untouched");
            Assert.True(File.Exists(skill), "the skills copied all the same");
            File.AppendAllText(skill, "my edit");
            r = Codex(env, "guide", undo: true, plugin: plugin);
            Assert.True(File.Exists(skill) && r.Notes.Any(n => n.Contains("changed since")), "a changed copy is left in place");
        }
        finally { Clean(t); }
    }

    // ---------------- M23: Claude Code, lines to copy ----------------

    [Test]
    public static void Claude_code_goes_through_its_own_commands()
    {
        var t = Temp();
        var calls = new List<string>();
        var real = Connect.RunProgram;
        Connect.RunProgram = (exe, args) => { calls.Add(string.Join(" ", args)); return (0, ""); };
        try
        {
            var env = Env(t, new() { ["PATH"] = Path.Combine(t, "bin") });
            Touch(Path.Combine(t, "bin", "claude.exe"));
            var plugin = Path.Combine(t, "Concord", "plugin");
            ConnectResult Cc(string part, bool undo = false, bool dry = false) =>
                Connect.Run("claude-code", part, undo, dry, true, false, false, env, @"C:\Concord Folder\concord.exe", plugin, @"C:\hc\housecarl-mcp.exe", false);
            var dry = Cc("server", dry: true);
            Assert.True(dry.State == "dry-run" && calls.Count == 0, "a dry run runs nothing");
            Assert.Equal("claude mcp add --scope user concord -- \"C:\\Concord Folder\\concord.exe\" mcp", dry.Changes[0].Text, "the exact command shown");
            Assert.Equal("added", Cc("server").State, "added");
            Assert.Equal("mcp add --scope user concord -- C:\\Concord Folder\\concord.exe mcp", calls[0], "the arguments as a list");
            Touch(Path.Combine(env.Home, ".claude.json"), "{\"mcpServers\":{\"concord\":{}}}");
            Assert.Equal("already", Cc("server").State, "there already");
            Assert.Equal("removed", Cc("server", undo: true).State, "undo");
            Assert.Equal("mcp remove --scope user concord", calls[^1], "through claude mcp remove");
            Assert.Equal("unavailable", Cc("plugin").State, "no marketplace file: refused");
            Touch(Path.Combine(plugin, ".claude-plugin", "marketplace.json"), "{}");
            calls.Clear();
            Assert.Equal("added", Cc("plugin").State, "the plugin");
            Assert.Equal($"plugin marketplace add {plugin}|plugin install concord@concord --scope user", string.Join("|", calls), "marketplace, then install");
            Touch(Path.Combine(env.Home, ".claude", "plugins", "installed_plugins.json"), "{\"plugins\":{\"concord@concord\":[{\"scope\":\"user\"}]}}");
            calls.Clear();
            Assert.Equal("removed", Cc("plugin", undo: true).State, "plugin undo");
            Assert.Equal("plugin uninstall concord@concord --scope user|plugin marketplace remove concord", string.Join("|", calls), "uninstall, then remove");
            Connect.RunProgram = (_, _) => (1, "boom");
            Touch(Path.Combine(env.Home, ".claude.json"), "{}");
            var failed = Cc("server");
            Assert.True(failed.State == "failed" && failed.Exit == 1 && failed.Message.Contains("boom"), "a failing command is named");
            Assert.Equal("unavailable", Connect.Run("cursor", "server", false, false, true, false, false, env, "c.exe", plugin, null, false).State, "Cursor: never written");

            var lines = Connect.Run("cursor", null, false, false, false, true, false, env, @"C:\C\concord.exe", plugin, null, false);
            Assert.Equal("printed", lines.State, "lines to copy");
            var obj = JsonNode.Parse("{" + lines.Changes[0].Text + "}")!;
            Assert.Equal(@"C:\C\concord.exe", obj["concord"]!["command"]!.GetValue<string>(), "the entry in Cursor's shape");
            Touch(Path.Combine(env.AppData, "Code", "User", "mcp.json"), "{\"servers\":{}}");
            var vs = Connect.Run("vscode", null, false, false, false, true, false, env, @"C:\C\concord.exe", plugin, null, false);
            Assert.Contains("\"servers\"", string.Join(" ", vs.Notes), "the older VS Code file's own key");
            Assert.Equal(0, Directory.GetFiles(t, "*.concord-backup-*", SearchOption.AllDirectories).Length, "nothing written for lines");
        }
        finally
        {
            Connect.RunProgram = real;
            Clean(t);
        }
    }

    /// <summary>AI test 21 Dec, finding 1: a hand-made "concord" entry pointing at another Concord was reported as done and
    /// then removed by Undo. Now: named and left alone (add and undo), the checklist says Check, and --replace swaps it.</summary>
    [Test]
    public static void Claude_code_concord_entry_of_another_concord_is_named_not_taken()
    {
        var t = Temp();
        var calls = new List<string>();
        var real = Connect.RunProgram;
        Connect.RunProgram = (exe, args) => { calls.Add(string.Join(" ", args)); return (0, ""); };
        try
        {
            var env = Env(t, new() { ["PATH"] = Path.Combine(t, "bin") });
            Touch(Path.Combine(t, "bin", "claude.exe"));
            var mine = @"C:\Concord Folder\concord.exe";
            ConnectResult Cc(bool undo = false, bool replace = false) =>
                Connect.Run("claude-code", "server", undo, false, true, false, false, env, mine, Path.Combine(t, "plugin"), null, false, replace);
            Touch(Path.Combine(env.Home, ".claude.json"), """{"mcpServers":{"concord":{"type":"stdio","command":"C:\\Tools\\OtherConcord\\concord.exe","args":["mcp"]}}}""");
            var add = Cc();
            Assert.Equal("exists-outside", add.State, "not 'already'");
            Assert.Contains(@"C:\Tools\OtherConcord\concord.exe)", add.Message, "says what is there, not what stands behind the program");
            Assert.Contains("--replace", add.Message, "and asks");
            var undo = Cc(undo: true);
            Assert.Equal("exists-outside", undo.State, "undo leaves it");
            Assert.Equal(0, calls.Count, "no command ran");
            var app = AiApps.Detect(env).First(a => a.Id == "claude-code");
            var pre = new SetupReport { Profile = "Default", Checks = [] };
            var row = Checklist.Build(pre, new Concord.Core.Mo2.Instance(Mo2(Path.Combine(t, "mo2"))), "ai", [app], ["claude-code"], mine).Rows.First(r => r.Id == "concord_in_claude_code");
            Assert.Equal("warn", row.Status, "the checklist says Check, not Done");
            Assert.Contains("--replace", row.Action ?? "", "its action replaces");
            Assert.Equal("added", Cc(replace: true).State, "replaced when asked");
            Assert.Equal("mcp remove --scope user concord|mcp add --scope user concord -- C:\\Concord Folder\\concord.exe mcp", string.Join("|", calls), "remove, then add");
            Touch(Path.Combine(env.Home, ".claude.json"), """{"mcpServers":{"concord":{"type":"stdio","command":"C:\\Concord Folder\\concord.exe","args":["mcp"]}}}""");
            Assert.Equal("already", Cc().State, "this Concord's own entry: nothing to do");
            Assert.Equal("removed", Cc(undo: true).State, "and undo takes it out");
        }
        finally
        {
            Connect.RunProgram = real;
            Clean(t);
        }
    }

    /// <summary>no-AI 12 + 20, AI 6: the checklist talked to a developer (backticks, "Set folder..." beside a Set file...
    /// button) and an older companion was "Not found" with a build script to run.</summary>
    [Test]
    public static void Checklist_texts_are_for_a_user()
    {
        using var sb = new Sandbox();
        var pre = Preflight.Run(new Instance(sb.Root), "Test");
        var c = Checklist.Build(pre, new Instance(sb.Root), "solo", []);
        foreach (var r in c.Rows)
            Assert.False($"{r.Adds} {r.Fix} {r.Detail}".Contains('`'), $"{r.Id}: no backticks");
        var rs = c.Rows.Single(r => r.Id == "resaver");
        Assert.True(rs.Status == "ok" || (rs.Fix ?? "").Contains("Set file... and pick resaverpp-cli.exe"), "the button's own words: " + rs.Fix);
        var note = Concord.Core.Live.CompanionPackage.VersionNote("0.1.0", "0.1.2", fromSource: false)!;
        Assert.False(note.Contains("package-companion"), "a user is not told about the build script: " + note);
        Assert.Contains("still reads your menus", note, "and what the older one still does");
        // 22 Dec: the companion is its own download (an optional file), so a download without it is not told to wait
        Assert.Contains("download ConcordCompanion-0.1.2.zip", note, "names the zip to download: " + note);
        Assert.Contains("optional file \"Concord Companion\"", note, "and where it is: " + note);
        Assert.False(note.Contains("until a release") || note.Contains("has no"), "never 'wait for a release': " + note);
        Assert.Contains("package-companion", Concord.Core.Live.CompanionPackage.VersionNote("0.1.0", "0.1.2", fromSource: true)!, "a source checkout still is");
        // rctest1221: the download carries the zip in companion\, and the note said it had none
        Directory.CreateDirectory(Path.Combine(sb.Root, "app", "companion"));
        File.WriteAllText(Path.Combine(sb.Root, "app", "companion", "ConcordCompanion-0.1.2.zip"), "");
        var shipped = Concord.Core.Live.CompanionPackage.VersionNote("0.1.0", "0.1.2", fromSource: false, appDir: Path.Combine(sb.Root, "app"))!;
        Assert.Contains(Path.Combine("companion", "ConcordCompanion-0.1.2.zip") + " in Concord's folder", shipped, "the zip in companion\\ is named: " + shipped);
        Assert.False(shipped.Contains("has no"), "never 'has no' when the download has it");
    }

    /// <summary>AI test 21 Dec, finding 10: connect codex --print showed the lines for a config.toml with a TOML error
    /// without saying the file is broken.</summary>
    [Test]
    public static void Codex_print_says_when_config_toml_is_broken()
    {
        var t = Temp();
        try
        {
            var env = Env(t, new() { ["CODEX_HOME"] = Path.Combine(t, "codex") });
            var cfg = Touch(Path.Combine(t, "codex", "config.toml"), "model = \"x\"\n");
            ConnectResult P() => Connect.Run("codex", null, false, false, false, true, false, env, @"C:\C\concord.exe", Path.Combine(t, "plugin"), null, false);
            Assert.False(string.Join(" ", P().Notes).Contains("does not read as TOML"), "a good file: no note");
            File.WriteAllText(cfg, "model = \n[broken\n");
            var r = P();
            Assert.Equal("printed", r.State, "still the lines");
            Assert.Contains("does not read as TOML", string.Join(" ", r.Notes), "but says the file is broken");
            Assert.Equal("model = \n[broken\n", File.ReadAllText(cfg), "nothing written");
        }
        finally { Clean(t); }
    }

    // ---------------- M26 ----------------

    [Test]
    public static void Both_plugins_have_the_marketplace_file()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        foreach (var dir in new[] { Path.Combine(root, "plugin"), Path.Combine(root, "plugin", "part1") }
            .Where(d => d == Path.Combine(root, "plugin") || Directory.Exists(d)))
        {
            var m = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, ".claude-plugin", "marketplace.json")))!;
            Assert.Equal("concord", m["name"]!.GetValue<string>(), $"{dir}: marketplace name");
            Assert.True(m["owner"]?["name"] != null, $"{dir}: owner.name");
            var entry = m["plugins"]!.AsArray().Single()!;
            Assert.True(entry["name"]!.GetValue<string>() == "concord" && entry["source"]!.GetValue<string>() == "./", $"{dir}: concord@concord at ./");
            var plugin = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, ".claude-plugin", "plugin.json")))!;
            Assert.Equal("concord", plugin["name"]!.GetValue<string>(), $"{dir}: the plugin it names");
        }
    }
}
