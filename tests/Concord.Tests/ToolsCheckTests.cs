using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Setup;

namespace Concord.Tests;

/// <summary>toolscheck020: every tool on the window's Your tools page gets a real, read-only check in `setup --json`
/// (the owner saw "not checked" on git, WHAM and RIC, and Check again could never change it), and every tool not part of
/// Concord has its download page in tools.json, the same page ToolFinder names.</summary>
public static class ToolsCheckTests
{
    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Concord.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Concord.sln not found above the test binary");
    }

    private static JsonArray ToolsJson() =>
        (JsonNode.Parse(File.ReadAllText(Path.Combine(Repo(), "src", "Concord.Desktop", "web", "js", "pages", "tools", "tools.json")))!["tools"] as JsonArray)!;

    private static void Write(string root, string rel, string text = "x")
    {
        var f = Path.Combine(root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, text);
    }

    /// <summary>A scratch MO2 instance (ModOrganizer.ini, one profile, the mods named enabled) under root\instance.</summary>
    private static Instance Mo2(string root, string extraIni = "", params string[] mods)
    {
        var inst = Path.Combine(root, "instance");
        Write(inst, "ModOrganizer.ini", $"[General]\ngamePath={Path.Combine(root, "game").Replace('\\', '/')}\nselected_profile=Test\n{extraIni}");
        Write(inst, "profiles/Test/modlist.txt", string.Concat(mods.Select(m => "+" + m + "\n")));
        Directory.CreateDirectory(Path.Combine(inst, "mods"));
        return new Instance(inst);
    }

    private static void InTemp(Action<string> body)
    {
        var root = Directory.CreateTempSubdirectory("concord-toolscheck-").FullName;
        try { body(root); }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    [Test]
    public static void A_portable_mo2_is_its_own_folder_and_its_plugins_are_found_by_folder()
    {
        InTemp(root =>
        {
            var inst = Mo2(root);
            Write(inst.Path, "ModOrganizer.exe");
            Write(inst.Path, "plugins/remember_installation_choices/__init__.py", "# RIC");
            var (dir, how, _) = ToolChecks.Mo2Dir(inst, Path.Combine(root, "la"), []);
            Assert.Equal(inst.Path, dir, "a portable instance holds its own ModOrganizer.exe");
            Assert.Contains("portable", how, "how it was found");
            var ric = ToolChecks.Plugins.Single(p => p.Id == "ric");
            Assert.Equal(Path.Combine(inst.Path, "plugins", "remember_installation_choices"), ToolChecks.FindPlugin(Path.Combine(dir!, "plugins"), ric), "RIC's own folder name");
            Assert.Null(ToolChecks.FindPlugin(Path.Combine(dir!, "plugins"), ToolChecks.Plugins.Single(p => p.Id == "concord_capture")), "no Concord Capture there");
        });
    }

    [Test]
    public static void A_global_instance_finds_its_mo2_through_nxmhandler_and_never_another_portable_mo2()
    {
        InTemp(root =>
        {
            var inst = Mo2(root);
            var la = Path.Combine(root, "la");
            // a portable MO2 of another list (its own ModOrganizer.ini) first, then the global MO2
            var other = Path.Combine(root, "OtherList");
            Write(other, "ModOrganizer.exe");
            Write(other, "ModOrganizer.ini", "[General]\n");
            var mo2 = Path.Combine(root, "MO2");
            Write(mo2, "ModOrganizer.exe");
            Write(la, "ModOrganizer/nxmhandler.ini",
                "[handlers]\nsize=2\n" +
                $"1\\executable={Path.Combine(other, "ModOrganizer.exe").Replace("\\", "\\\\")}\n" +
                $"2\\executable={Path.Combine(mo2, "ModOrganizer.exe").Replace("\\", "\\\\")}\n");
            var (dir, how, _) = ToolChecks.Mo2Dir(inst, la, [Path.Combine(other, "ModOrganizer.exe")]);
            Assert.Equal(mo2, dir, "the global MO2 nxmhandler.ini registers");
            Assert.Contains("nxmhandler", how, "how it was found");
            // the running MO2 wins when it is a global one
            var (run, runHow, _) = ToolChecks.Mo2Dir(inst, Path.Combine(root, "nowhere"), [Path.Combine(mo2, "ModOrganizer.exe")]);
            Assert.Equal(mo2, run, "the running global MO2");
            Assert.Contains("running", runHow, "how it was found");
            var (none, _, looked) = ToolChecks.Mo2Dir(inst, Path.Combine(root, "nowhere"), []);
            Assert.Null(none, "no MO2 anywhere");
            Assert.True(looked.Count >= 3, "where Concord looked is said");
        });
    }

    [Test]
    public static void A_renamed_plugin_folder_is_found_by_the_name_it_gives_mo2()
    {
        InTemp(root =>
        {
            var plugins = Path.Combine(root, "plugins");
            // this PC's MO2 Agent Control is kept as plugins\ApocryphaAgentControl; another name still declares it
            Write(plugins, "SomeAgent/__init__.py", "PLUGIN_NAME = \"MO2 Agent Control\"\n");
            Write(plugins, "capture.py", "NAME = \"Concord Capture\"\n");
            Write(plugins, "unrelated/__init__.py", "NAME = \"Something Else\"\n");
            Assert.Equal(Path.Combine(plugins, "SomeAgent"), ToolChecks.FindPlugin(plugins, ToolChecks.Plugins.Single(p => p.Id == "mo2_agent_control")), "a folder's __init__.py");
            Assert.Equal(Path.Combine(plugins, "capture.py"), ToolChecks.FindPlugin(plugins, ToolChecks.Plugins.Single(p => p.Id == "concord_capture")), "a loose .py");
            Assert.Null(ToolChecks.FindPlugin(plugins, ToolChecks.Plugins.Single(p => p.Id == "ric")), "a plugin nobody declares");
            // an empty folder of the right name is no plugin
            Directory.CreateDirectory(Path.Combine(plugins, "remember_installation_choices"));
            Assert.Null(ToolChecks.FindPlugin(plugins, ToolChecks.Plugins.Single(p => p.Id == "ric")), "an empty folder");
        });
    }

    [Test]
    public static void A_missing_ric_names_another_fomod_choices_plugin_that_is_there()
    {
        InTemp(root =>
        {
            var inst = Mo2(root);
            Write(inst.Path, "ModOrganizer.exe");
            Write(inst.Path, "plugins/other.dll");
            var plain = ToolChecks.Run(inst, (_, _) => ("missing", "not installed"), Path.Combine(root, "la"), []).Single(c => c.Id == "ric");
            Assert.Equal("info", plain.Status, "RIC not there");
            Assert.False(plain.Detail.Contains("FOMOD Memory"), "no look-alike named when there is none");
            // this PC keeps FOMOD Memory Native, not RIC: the row says so instead of a bare Not found
            Write(inst.Path, "plugins/fomod_memory_native.dll");
            var ric = ToolChecks.Run(inst, (_, _) => ("missing", "not installed"), Path.Combine(root, "la"), []).Single(c => c.Id == "ric");
            Assert.Equal("info", ric.Status, "still not RIC");
            Assert.Contains("FOMOD Memory Native", ric.Detail, "the plugin that is there");
            Assert.Contains("which Concord does not read", ric.Detail, "why it does not count");
            Assert.Contains("140678", ric.Fix!, "where to get RIC");
        });
    }

    [Test]
    public static void Git_is_found_on_path_else_in_its_install_folder_as_check()
    {
        InTemp(root =>
        {
            Write(root, "bin/git.exe");
            Write(root, "pf/Git/cmd/git.exe");
            var (onPath, yes) = ToolChecks.FindGit($"{Path.Combine(root, "nothing")};{Path.Combine(root, "bin")}", []);
            Assert.Equal(Path.Combine(root, "bin", "git.exe"), onPath, "git on PATH");
            Assert.True(yes, "said to be on PATH");
            var (installed, no) = ToolChecks.FindGit(Path.Combine(root, "nothing"), [Path.Combine(root, "pf")]);
            Assert.Equal(Path.Combine(root, "pf", "Git", "cmd", "git.exe"), installed, "git in Git for Windows' folder");
            Assert.False(no, "not on PATH");
            Assert.Null(ToolChecks.FindGit(Path.Combine(root, "nothing"), [Path.Combine(root, "nothing")]).Path, "no git");
        });
    }

    [Test]
    public static void The_checks_end_found_not_found_switched_off_or_check_with_what_and_where()
    {
        InTemp(root =>
        {
            var inst = Mo2(root, "[PluginPersistance]\nRemember%20Installation%20Choices\\enabled=false\n", "SkyLink AI");
            Write(inst.Path, "ModOrganizer.exe");
            Write(inst.Path, "plugins/concord_capture/__init__.py", "NAME = \"Concord Capture\"\n");
            Write(inst.Path, "plugins/remember_installation_choices/__init__.py", "# RIC\n");
            (string, string) Mod(string rel, string label) =>
                File.Exists(Path.Combine(inst.ModsDir, "SkyLink AI", rel)) ? ("ok", "enabled (SkyLink AI)") : ("missing", "not installed");
            var checks = ToolChecks.Run(inst, Mod, Path.Combine(root, "la"), []);
            SetupCheck C(string id) => checks.Single(c => c.Id == id);
            Assert.Equal("ok", C("concord_capture").Status, "Concord Capture in the plugins folder");
            Assert.Contains(Path.Combine(inst.Path, "plugins", "concord_capture"), C("concord_capture").Detail, "where it is");
            Assert.Equal("off", C("ric").Status, "RIC switched off in MO2's settings");
            Assert.Equal("info", C("mo2_agent_control").Status, "MO2 Agent Control not there");
            Assert.Contains(Path.Combine(inst.Path, "plugins"), C("mo2_agent_control").Detail, "the folder looked in");
            Assert.Contains("196723", C("mo2_agent_control").Fix!, "where to get it");
            Assert.Equal("info", C("skylink").Status, "SkyLink AI's mod has no SKSE plugin yet");
            Write(inst.ModsDir, "SkyLink AI/SKSE/Plugins/SkyrimMCPPlugin.dll");
            var again = ToolChecks.Run(inst, Mod, Path.Combine(root, "la"), []);
            Assert.Equal("ok", again.Single(c => c.Id == "skylink").Status, "SkyLink AI found through the profile");
            Assert.Null(again.Single(c => c.Id == "skylink").Fix, "no fix for a found tool");
            foreach (var id in new[] { "git", "7z", "wham" })
                Assert.True(new[] { "ok", "warn", "info" }.Contains(C(id).Status) && C(id).Detail.Length > 0, $"{id}: a status and what was found");
            Assert.True(checks.All(c => c.Group == "tools"), "one group");
        });
    }

    [Test]
    public static void Without_mo2s_own_folder_the_plugins_say_why_they_were_not_checked()
    {
        InTemp(root =>
        {
            var inst = Mo2(root);
            var checks = ToolChecks.Run(inst, (_, _) => ("missing", "not installed"), Path.Combine(root, "la"), []);
            foreach (var p in ToolChecks.Plugins)
            {
                var c = checks.Single(x => x.Id == p.Id);
                Assert.Equal("warn", c.Status, $"{p.Name}: Check, not Not found");
                Assert.Contains("could not find Mod Organizer's own folder", c.Detail, $"{p.Name}: why");
            }
        });
    }

    [Test]
    public static void Every_setup_id_in_tools_json_is_answered_by_setup()
    {
        using var sb = new Sandbox();
        var pre = Preflight.Run(new Instance(sb.Root), "Test", Concord.Core.Work.Workspace.Open(sb.Ws));
        var ids = new HashSet<string>(pre.Checks.Select(c => c.Id));
        foreach (var mode in Checklist.ModeNames)
            foreach (var r in Checklist.Build(pre, new Instance(sb.Root), mode, []).Rows) ids.Add(r.Id);
        foreach (var t in ToolsJson())
        {
            var id = t!["id"]!.GetValue<string>();
            var setup = t["setup"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
            if (t["goes"]!.GetValue<string>() == "part") { Assert.Equal(0, setup.Count, $"{id} is part of Concord"); continue; }
            Assert.True(setup.Count > 0, $"{id}: a tool not part of Concord has a check");
            foreach (var s in setup) Assert.True(ids.Contains(s), $"{id}: setup id '{s}' is in setup --json (checks or rows)");
        }
    }

    [Test]
    public static void Every_tool_not_part_of_concord_has_its_page_and_toolfinder_agrees()
    {
        foreach (var t in ToolsJson())
        {
            var id = t!["id"]!.GetValue<string>();
            if (t["goes"]!.GetValue<string>() == "part") continue;
            var page = t["page"]?.GetValue<string>();
            Assert.True(page != null, $"{id}: has a page field");
            Assert.True(page!.StartsWith("https://", StringComparison.Ordinal) || t["no_page"] != null, $"{id}: a page, or why it has none");
            if (t["finder"]?.GetValue<string>() is { } finder)
                Assert.Equal(ToolFinder.Get(finder).Page, page, $"{id}: tools.json and ToolFinder name the same page");
        }
        foreach (var p in ToolChecks.Plugins)
            Assert.Equal(p.Page, ToolsJson().Single(t => t!["id"]!.GetValue<string>() == p.Id)!["page"]!.GetValue<string>(), $"{p.Id}: the plugin check and tools.json agree");
        Assert.Equal(ToolChecks.GitPage, ToolsJson().Single(t => t!["id"]!.GetValue<string>() == "git")!["page"]!.GetValue<string>(), "git's page");
        Assert.Equal(ToolChecks.SkyLinkPage, ToolsJson().Single(t => t!["id"]!.GetValue<string>() == "skylink")!["page"]!.GetValue<string>(), "SkyLink AI's page");
    }

    [Test]
    public static void The_window_data_file_is_generated_from_tools_json()
    {
        var root = Repo();
        var psi = new System.Diagnostics.ProcessStartInfo(TestSupport.Fence.Python ?? "python", ["-I", Path.Combine(root, "tools", "gen_tools_json.py"), "--check"])
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        System.Diagnostics.Process? p;
        try { p = System.Diagnostics.Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception) { Console.WriteLine("note: no Python on this PC, so tools.data.js was not compared here (the web tests read it too)"); return; }
        using (p)
        {
            var o = p!.StandardOutput.ReadToEnd();
            p.WaitForExit();
            Assert.Equal(0, p.ExitCode, $"tools.data.js matches tools.json ({o.Trim()})");
        }
    }
}
