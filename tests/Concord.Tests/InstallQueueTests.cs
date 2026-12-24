using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>A stand-in for MO2 with MO2 Agent Control and Concord Install (no MO2 is ever reached): 'call install' opens
/// the dialogs a script gives (FOMOD pages, the name dialog, anything else) and waits until they are answered through
/// ui_set / ui_click / ui_answer_modal, then makes the mod folder with the plugins; set_mods / set_plugins / refresh write
/// the profile's lists on disk as MO2 would.</summary>
internal sealed class FakeMo2 : IMo2Agent
{
    /// <summary>One dialog: a FOMOD page (options, with "Next" or "Install"), the name dialog, or a message box.</summary>
    public sealed record Dialog(string Kind, string Title, List<(string Text, string Kind, bool Checked, bool Enabled)> Options, string? Text = null);

    public readonly string Instance, Profile, ModsDir;
    public readonly Dictionary<string, Queue<Dialog>> Dialogs = new(StringComparer.Ordinal);
    public readonly Dictionary<string, List<string>> PluginsOf = new(StringComparer.Ordinal);
    public readonly List<string> Log = [];
    /// <summary>What each install's FOMOD dialog had ticked when its last page was finished.</summary>
    public readonly Dictionary<string, List<string>> Chosen = new(StringComparer.Ordinal);
    public bool InUse;
    public string[] Extensions = [InstallQueue.Extension];
    private readonly object _gate = new();
    private Dialog? _open;
    private string? _name;
    private readonly List<string> _ticks = [];
    private ManualResetEventSlim? _closed;
    private bool _cancelled;

    public FakeMo2(string instance, string profile, string modsDir) { Instance = instance; Profile = profile; ModsDir = modsDir; }

    private string ProfileDir => Path.Combine(Instance, "profiles", Profile);
    private static JsonObject Ok(JsonObject? o = null) { o ??= []; o["ok"] = true; return o; }

    private List<string> ModLines() => File.ReadAllLines(Path.Combine(ProfileDir, "modlist.txt")).Where(l => l.Length > 1).ToList();

    public JsonObject Send(string cmd, JsonObject? args, TimeSpan timeout)
    {
        args ??= [];
        lock (_gate) Log.Add(cmd + " " + args.ToJsonString());
        switch (cmd)
        {
            case "info":
                return Ok(new JsonObject { ["instance"] = Instance, ["profile"] = Profile, ["in_use"] = InUse, ["in_use_why"] = InUse ? "MO2 is in front" : "",
                    ["extensions"] = new JsonArray(Extensions.Select(e => (JsonNode)e).ToArray()) });
            case "call":
                return Install(args["args"]!["archive"]!.ToString(), args["args"]!["name"]!.ToString());
            case "ui_tree":
                lock (_gate) return Ok(Tree());
            case "ui_set":
                lock (_gate)
                {
                    if (_open == null) return new JsonObject { ["ok"] = false, ["error"] = "no dialog" };
                    var text = args["text"]?.ToString();
                    if (_open.Kind == "name") { _name = args["value"]!.ToString(); return Ok(); }
                    var i = _open.Options.FindIndex(o => o.Text == text);
                    if (i < 0) return new JsonObject { ["ok"] = false, ["error"] = $"no {text}" };
                    var on = args["value"]!.GetValue<bool>();
                    if (_open.Options[i].Kind == "radio" && on)
                        for (var k = 0; k < _open.Options.Count; k++) if (_open.Options[k].Kind == "radio") _open.Options[k] = _open.Options[k] with { Checked = false };
                    _open.Options[i] = _open.Options[i] with { Checked = on };
                    return Ok();
                }
            case "ui_click" or "ui_answer_modal":
                lock (_gate)
                {
                    if (_open == null) return new JsonObject { ["ok"] = false, ["error"] = "no dialog" };
                    var b = args["text"]?.ToString() ?? (args["role"]?.ToString() == "reject" ? "Cancel" : "OK");
                    if (b == "Cancel") _cancelled = true;
                    else if (_open.Kind == "fomod") _ticks.AddRange(_open.Options.Where(o => o.Checked).Select(o => o.Text));
                    _open = null;
                    _closed!.Set();
                    return Ok(new JsonObject { ["pressed"] = b });
                }
            case "mods":
            {
                var rows = ModLines().Select(l => new JsonObject { ["name"] = l[1..], ["active"] = l[0] == '+' })
                    .Where(r => args["active_only"]?.GetValue<bool>() != true || r["active"]!.GetValue<bool>());
                return Ok(new JsonObject { ["mods"] = new JsonArray(rows.Select(r => (JsonNode)r).ToArray()) });
            }
            case "set_mods":
            {
                var names = args["names"]!.AsArray().Select(n => n!.ToString()).ToList();
                var lines = ModLines();
                foreach (var n in names)
                {
                    var i = lines.FindIndex(l => l[1..] == n);
                    if (i < 0) return new JsonObject { ["ok"] = false, ["error"] = "ValueError: not in this profile: " + n };
                    lines[i] = (args["active"]!.GetValue<bool>() ? "+" : "-") + n;
                }
                File.WriteAllLines(Path.Combine(ProfileDir, "modlist.txt"), lines);
                return Ok();
            }
            case "refresh":
                return Ok(new JsonObject { ["refreshed"] = true });
            case "plugins":
            {
                var ticked = File.ReadAllLines(Path.Combine(ProfileDir, "plugins.txt")).Where(l => l.StartsWith('*')).Select(l => l[1..]).ToHashSet();
                var rows = ModLines().Where(l => l[0] == '+').SelectMany(l => PluginsOf.GetValueOrDefault(l[1..]) is { } ps ? ps.Select(p => (p, l[1..])) : [])
                    .Select(x => new JsonObject { ["name"] = x.p, ["active"] = ticked.Contains(x.p), ["origin"] = x.Item2 });
                return Ok(new JsonObject { ["plugins"] = new JsonArray(rows.Select(r => (JsonNode)r).ToArray()) });
            }
            case "set_plugins":
            {
                var file = Path.Combine(ProfileDir, "plugins.txt");
                var lines = File.ReadAllLines(file).Where(l => l.Length > 0).ToList();
                foreach (var n in args["names"]!.AsArray().Select(x => x!.ToString()))
                {
                    lines.RemoveAll(l => l.TrimStart('*') == n);
                    lines.Add("*" + n);
                }
                File.WriteAllText(file, string.Join("\r\n", lines) + "\r\n");
                return Ok();
            }
            default:
                return new JsonObject { ["ok"] = false, ["error"] = "unknown command " + cmd };
        }
    }

    private JsonObject Install(string archive, string name)
    {
        if (!File.Exists(archive)) return new JsonObject { ["ok"] = false, ["error"] = "ValueError: no archive " + archive };
        _name = name;
        _cancelled = false;
        _ticks.Clear();
        foreach (var d in Dialogs.GetValueOrDefault(name) ?? new Queue<Dialog>())
        {
            var closed = new ManualResetEventSlim();
            lock (_gate) { _open = d with { Options = d.Options.ToList() }; _closed = closed; }
            if (!closed.Wait(TimeSpan.FromSeconds(20))) return new JsonObject { ["ok"] = false, ["error"] = "nobody answered " + d.Title };
            if (_cancelled) return Ok(new JsonObject { ["result"] = new JsonObject { ["installed"] = null } });
        }
        Chosen[name] = _ticks.ToList();
        var dir = Path.Combine(ModsDir, _name!);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "readme.txt"), "x");
        foreach (var p in PluginsOf.GetValueOrDefault(name) ?? []) File.WriteAllText(Path.Combine(dir, p), "TES4");
        File.WriteAllText(Path.Combine(dir, "meta.ini"), "[General]\r\n");
        // MO2 puts a new mod in the list turned off
        var lines = ModLines();
        lines.Insert(0, "-" + _name);
        File.WriteAllLines(Path.Combine(ProfileDir, "modlist.txt"), lines);
        return Ok(new JsonObject { ["result"] = new JsonObject { ["installed"] = _name } });
    }

    private JsonObject Tree()
    {
        if (_open is not { } d) return new JsonObject { ["modal"] = null, ["controls"] = new JsonArray() };
        var buttons = d.Kind switch
        {
            "fomod" => new[] { ("Back", ""), (d.Title.EndsWith("(last)") ? "Install" : "Next", ""), ("Cancel", "") },
            "name" => [("OK", "accept"), ("Manual", ""), ("Cancel", "reject")],
            "exists" => [("Merge", ""), ("Replace", ""), ("Rename", ""), ("Cancel", "reject")],
            "progress" => [("Cancel", "reject")],
            _ => [("OK", "accept")],
        };
        var modal = new JsonObject
        {
            ["title"] = d.Title, ["class"] = d.Kind == "progress" ? "QProgressDialog" : d.Kind == "message" ? "QMessageBox" : "QDialog",
            ["buttons"] = new JsonArray(buttons.Select(b => (JsonNode)new JsonObject { ["text"] = b.Item1, ["role"] = b.Item2, ["enabled"] = true }).ToArray()),
        };
        if (d.Text != null) modal["text"] = d.Text;
        var controls = new JsonArray();
        if (d.Kind == "fomod") controls.Add(new JsonObject { ["kind"] = "label", ["text"] = d.Title.Replace(" (last)", "") });
        if (d.Kind is "fomod" or "name")
            controls.Add(new JsonObject { ["kind"] = "combo", ["name"] = "nameCombo", ["value"] = _name, ["editable"] = true, ["enabled"] = true, ["visible"] = true });
        foreach (var o in d.Options)
            controls.Add(new JsonObject { ["kind"] = o.Kind, ["text"] = o.Text, ["checked"] = o.Checked, ["enabled"] = o.Enabled, ["visible"] = true });
        return new JsonObject { ["modal"] = modal, ["controls"] = controls };
    }

    /// <summary>A FOMOD page: options as "text" (checkbox), "(text)" (radio), "*" prefix = ticked, "!" prefix = locked.</summary>
    public static Dialog Page(string title, params string[] options) => new("fomod", title, options.Select(o =>
    {
        var on = o.Contains('*');
        var locked = o.Contains('!');
        var t = o.Replace("*", "").Replace("!", "");
        return t.StartsWith('(') ? (t.Trim('(', ')'), "radio", on, !locked) : (t, "checkbox", on, !locked);
    }).ToList());
}

public static class InstallQueueTests
{
    private static readonly HashSet<string> None = [];

    /// <summary>A scratch MO2 instance (no MO2, no game): profile Test with two mods and two ticked plugins, a downloads
    /// folder with the archives named, and a workspace-like state / backups / ledger.</summary>
    private static (string Inst, string Profile, string Mods, string Downloads, InstallQueueContext Ctx) Scratch(string tag, params string[] archives)
    {
        var root = Directory.CreateTempSubdirectory("concord-installq-" + tag + "-").FullName;
        var profile = Path.Combine(root, "profiles", "Test");
        Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(profile, "modlist.txt"), "+Base Mod\r\n+Other Mod\r\n");
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), "*Base.esp\r\n*Other.esp\r\n");
        File.WriteAllText(Path.Combine(profile, "loadorder.txt"), "Base.esp\r\nOther.esp\r\n");
        var mods = Path.Combine(root, "mods");
        Directory.CreateDirectory(Path.Combine(mods, "Base Mod"));
        var downloads = Path.Combine(root, "downloads");
        Directory.CreateDirectory(downloads);
        foreach (var a in archives) File.WriteAllText(Path.Combine(downloads, a), "7z archive bytes");
        var ctx = new InstallQueueContext
        {
            StateDir = Path.Combine(root, "ws", "state"), BackupsRoot = Path.Combine(root, "ws", "backups", "mo2"), LedgerFile = Path.Combine(root, "ws", "ledger", "changes.jsonl"),
            ProfileDir = profile, Instance = root, ModsDir = mods, LockFile = Path.Combine(root, "MO2_WRITE.lock"), Holder = "test", Running = None,
            Poll = TimeSpan.FromMilliseconds(20), InstallTimeout = TimeSpan.FromSeconds(30),
        };
        Directory.CreateDirectory(ctx.StateDir);
        return (root, profile, mods, downloads, ctx);
    }

    private static string Queue(string dir, string json)
    {
        var f = Path.Combine(dir, "queue.json");
        File.WriteAllText(f, json);
        return f;
    }

    [Test]
    public static void Plan_checks_every_item_and_never_downloads()
    {
        var (inst, _, mods, downloads, _) = Scratch("plan", "A-1-0.7z");
        Directory.CreateDirectory(Path.Combine(mods, "Taken"));
        File.WriteAllText(Path.Combine(inst, "Elsewhere.7z"), "7z");
        var plan = InstallQueue.Plan(Queue(inst, """
            {"items": [
              {"archive": "A-1-0.7z", "folder": "New A", "plugins": ["A.esp"], "fomod": [{"select": ["Main"]}]},
              {"archive": "https://www.nexusmods.com/skyrimspecialedition/mods/1", "folder": "B"},
              {"archive": "nxm://skyrimspecialedition/mods/1/files/2", "folder": "C"},
              {"archive": "Gone.7z", "folder": "D"},
              {"archive": "A-1-0.7z", "folder": "Taken"},
              {"archive": "A-1-0.7z", "folder": "New A"},
              {"archive": "A-1-0.7z", "folder": "Bad:Name"},
              {"archive": "../Elsewhere.7z", "folder": "F"},
              {"archive": "A-1-0.7z", "folder": "E", "plugins": ["textures\\x.dds"], "fomod": [{"select": []}]}
            ]}
            """), downloads, mods);
        Assert.False(plan.Ok, "not ready");
        Assert.Equal(0, plan.Items[0].Problems.Count, "the first is fine: " + string.Join("; ", plan.Items[0].Problems));
        Assert.Equal(Path.Combine(downloads, "A-1-0.7z"), plan.Items[0].Path, "a bare name is found in MO2's downloads");
        Assert.Contains("never downloads", plan.Items[1].Problems.Single(), "a page link");
        Assert.Contains("never downloads", plan.Items[2].Problems.Single(), "an nxm link");
        Assert.Contains("no archive", plan.Items[3].Problems.Single(), "a missing archive");
        Assert.Contains("NEW folders only", plan.Items[4].Problems.Single(), "an existing folder");
        Assert.Contains("named twice", plan.Items[5].Problems.Single(), "a folder twice");
        Assert.Contains("cannot be a folder name", plan.Items[6].Problems.Single(), "a bad name");
        // review 22 Dec, S5: MO2 refuses it in the real run, with the change open by then
        Assert.Contains("not in MO2's downloads folder", string.Join("; ", plan.Items[7].Problems), "an archive outside downloads");
        Assert.Equal(2, plan.Items[8].Problems.Count, "a non-plugin and an empty FOMOD page");
        var md = InstallQueue.Render(plan, null);
        Assert.Contains("NOT READY", md, "the preview says so");
        Assert.Contains("FOMOD page 1: Main", md, "choices shown");
        var bad = InstallQueue.Plan(Queue(inst, "{ not json"), downloads, mods);
        Assert.Contains("cannot read", bad.Problems.Single(), "a broken file");
        // a bare list works too
        Assert.True(InstallQueue.Plan(Queue(inst, """[{"archive": "A-1-0.7z", "folder": "Z"}]"""), downloads, mods).Ok, "a list of items");
    }

    private static InstallQueuePlanItem Item(params FomodStep[] steps) => new() { N = 1, Folder = "New A", Fomod = [.. steps] };

    private static JsonObject TreeOf(FakeMo2.Dialog d, string name = "New A")
    {
        var fake = new FakeMo2("x", "Test", "x");
        typeof(FakeMo2).GetField("_open", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(fake, d);
        typeof(FakeMo2).GetField("_name", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(fake, name);
        return fake.Send("ui_tree", null, TimeSpan.Zero);
    }

    [Test]
    public static void Dialogs_are_answered_from_the_item_or_cancelled()
    {
        var page = FakeMo2.Page("Main", "*Textures 2K", "Textures 4K", "*!Core", "Extra");
        var d = InstallDialogs.Decide(TreeOf(page), Item(new FomodStep { Select = ["Textures 4K", "Core"] }, new FomodStep { Select = ["X"] }), 0, false);
        Assert.Null(d.Error, "answered");
        var lines = d.Requests.Select(r => r.Cmd + " " + r.Args.ToJsonString()).ToList();
        Assert.Contains("ui_set {\"text\":\"Textures 4K\",\"value\":true}", lines[0], "the named option ticked");
        Assert.Contains("ui_set {\"text\":\"Textures 2K\",\"value\":false}", lines[1], "an option not named comes off");
        Assert.False(lines.Any(l => l.Contains("Core") && l.Contains("false")), "a locked option stays");
        Assert.Contains("ui_click {\"text\":\"Next\"}", lines[^1], "then Next");
        Assert.Equal(1, d.NextStep, "on to page 2");
        var last = InstallDialogs.Decide(TreeOf(FakeMo2.Page("Main (last)", "(A)", "(B)")), Item(new FomodStep { Select = ["B"] }), 0, false);
        Assert.Contains("\"Install\"", last.Requests[^1].Args.ToJsonString(), "the last page: Install");
        Assert.Contains("no fomod choices", InstallDialogs.Decide(TreeOf(page), Item(), 0, false).Error!, "a FOMOD the item does not expect");
        var missing = InstallDialogs.Decide(TreeOf(page), Item(new FomodStep { Select = ["Nope"] }), 0, false);
        Assert.Contains("no option 'Nope'", missing.Error!, "a missing option");
        Assert.Equal("ui_answer_modal", missing.Requests.Single().Cmd, "and the installer is cancelled");
        Assert.Contains("is not 'Options'", InstallDialogs.Decide(TreeOf(page), Item(new FomodStep { Page = "Options", Select = ["Extra"] }), 0, false).Error!, "the page name checked");
        Assert.Contains("more than", InstallDialogs.Decide(TreeOf(page), Item(new FomodStep { Select = ["Extra"] }), 1, false).Error!, "more pages than given");
        Assert.Contains("locks it", InstallDialogs.Decide(TreeOf(FakeMo2.Page("Main", "!Off")), Item(new FomodStep { Select = ["Off"] }), 0, false).Error!, "a locked option");
        var name = InstallDialogs.Decide(TreeOf(new FakeMo2.Dialog("name", "Quick Install", []), "a-1-0"), Item(), 0, false);
        Assert.Null(name.Error, "the name dialog is answered");
        Assert.Contains("{\"name\":\"nameCombo\",\"value\":\"New A\"}", name.Requests[0].Args.ToJsonString(), "the folder name");
        Assert.Contains("OK", name.Requests[1].Args.ToJsonString(), "then OK");
        Assert.Equal(1, InstallDialogs.Decide(TreeOf(new FakeMo2.Dialog("name", "Quick Install", [])), Item(), 0, false).Requests.Count, "the right name: OK alone");
        Assert.Contains("new folders only", InstallDialogs.Decide(TreeOf(new FakeMo2.Dialog("exists", "Mod Exists", [])), Item(), 0, false).Error!, "an existing folder");
        var wait = InstallDialogs.Decide(TreeOf(new FakeMo2.Dialog("progress", "Extracting files", [])), Item(), 0, false);
        Assert.True(wait.Requests.Count == 0 && wait.Error == null, "MO2's progress is never cancelled");
        var msg = InstallDialogs.Decide(TreeOf(new FakeMo2.Dialog("message", "Mod Organizer", [], "Some files could not be extracted")), Item(), 0, false);
        Assert.Contains("could not be extracted", msg.Error!, "an unknown question is named and cancelled");
    }

    private static FakeMo2 Fake((string Inst, string Profile, string Mods, string Downloads, InstallQueueContext Ctx) s) => new(s.Inst, "Test", s.Mods);

    [Test]
    public static void Run_installs_all_in_one_window_with_a_check_after_each()
    {
        var s = Scratch("run", "A-1-0.7z", "B-2-0.zip");
        var fake = Fake(s);
        fake.PluginsOf["New A"] = ["A.esp"];
        fake.PluginsOf["New B"] = ["B.esp", "B - Extra.esp"];
        fake.Dialogs["New A"] = new([FakeMo2.Page("Main", "*Textures 2K", "Textures 4K"), FakeMo2.Page("Patches (last)", "(None)", "(USSEP patch)")]);
        fake.Dialogs["New B"] = new([new FakeMo2.Dialog("progress", "Extracting", []), new FakeMo2.Dialog("name", "Quick Install", [])]);
        var plan = InstallQueue.Plan(Queue(s.Inst, """
            {"items": [
              {"archive": "A-1-0.7z", "folder": "New A", "plugins": ["A.esp"], "fomod": [{"page": "Main", "select": ["Textures 4K"]}, {"select": ["USSEP patch"]}]},
              {"archive": "B-2-0.zip", "folder": "New B", "plugins": ["B.esp"]}
            ]}
            """), s.Downloads, s.Mods);
        // the progress dialog is "answered" by MO2 itself in real life: the fake closes it when the poll has seen it twice
        var said = new List<string>();
        var closer = Task.Run(async () =>
        {
            for (var i = 0; i < 400; i++)
            {
                await Task.Delay(25);
                var t = fake.Send("ui_tree", null, TimeSpan.Zero);
                if (t["modal"]?["class"]?.ToString() == "QProgressDialog" && fake.Log.Count(l => l.StartsWith("ui_tree")) > 3) { fake.Send("ui_click", new JsonObject { ["text"] = "Done" }, TimeSpan.Zero); return; }
            }
        });
        var run = InstallQueue.Run(plan, fake, s.Ctx, said.Add);
        closer.Wait(TimeSpan.FromSeconds(15));
        Assert.Equal("ended", run.Outcome, "all done: " + run.Error + " | " + string.Join(" | ", said));
        Assert.True(run.Items.All(i => i.State == "installed" && i.Created), "both installed");
        Assert.Equal("Textures 4K,USSEP patch", string.Join(",", fake.Chosen["New A"]), "the FOMOD got exactly the choices");
        Assert.Equal(1, fake.Log.Count(l => l.StartsWith("info")), "the agent and the guard asked once per batch");
        Assert.Equal(2, fake.Log.Count(l => l.StartsWith("call")), "each install through MO2's installer");
        var modlist = File.ReadAllText(Path.Combine(s.Profile, "modlist.txt"));
        Assert.Contains("+New A", modlist, "enabled");
        Assert.Contains("+New B", modlist, "enabled");
        var plugins = File.ReadAllText(Path.Combine(s.Profile, "plugins.txt"));
        Assert.Contains("*A.esp", plugins, "ticked");
        Assert.Contains("*B.esp", plugins, "ticked");
        Assert.False(plugins.Contains("B - Extra.esp"), "only the plugins named");
        Assert.Null(Mo2Change.Open(s.Ctx.StateDir), "the window ended");
        Assert.Null(InstallQueue.Open(s.Ctx.StateDir), "the run is closed");
        Assert.False(File.Exists(s.Ctx.LockFile), "no lock before = none after");
        var e = Ledger.Read(s.Ctx.LedgerFile).Single();
        Assert.Equal("mo2", e.Kind, "one ledger entry for the batch");
        Assert.Contains("install queue", e.What, "says what");
        Assert.Contains("ticked 2 -> 4", e.What, "and the count");
        Assert.True(File.Exists(InstallQueue.DoneFile(s.Ctx.StateDir, run.Id)), "the run kept for undo");
        Assert.True(said.Count(l => l.Contains("mo2 check: no errors")) == 2, "a check after each: " + string.Join(" | ", said));
    }

    [Test]
    public static void The_first_error_stops_with_the_window_open_and_rollback_takes_it_all_back()
    {
        using var sb = new Sandbox();
        var inst = sb.Root;
        var downloads = Path.Combine(inst, "downloads");
        Directory.CreateDirectory(downloads);
        foreach (var a in new[] { "A.7z", "B.7z", "C.7z" }) File.WriteAllText(Path.Combine(downloads, a), "7z");
        var mods = Path.Combine(inst, "mods");
        var profile = Path.Combine(inst, "profiles", "Test");
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), "*Skyrim.esm\r\n");
        var lists = Mo2Change.Lists.Where(f => File.Exists(Path.Combine(profile, f))).ToDictionary(f => f, f => File.ReadAllBytes(Path.Combine(profile, f)));
        var fake = new FakeMo2(inst, "Test", mods);
        fake.PluginsOf["New A"] = ["A.esp"];
        fake.PluginsOf["New B"] = ["B.esp"];
        fake.Dialogs["New B"] = new([FakeMo2.Page("Main (last)", "Lite", "Full")]);
        var q = Path.Combine(inst, "queue.json");
        File.WriteAllText(q, """
            {"items": [
              {"archive": "A.7z", "folder": "New A", "plugins": ["A.esp"]},
              {"archive": "B.7z", "folder": "New B", "plugins": ["B.esp"], "fomod": [{"select": ["Ultra"]}]},
              {"archive": "C.7z", "folder": "New C"}
            ]}
            """);
        var lockFile = Path.Combine(inst, "MO2_WRITE.lock");
        var (keepRun, keepAgent) = (Concord.Cli.Program.RunningNow, Concord.Cli.Program.AgentFor);
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            Concord.Cli.Program.AgentFor = (i, c) => (fake, "");
            var (code, text) = sb.Run("mo2", "queue", q);
            Assert.Equal(0, code, "preview: " + text);
            Assert.Contains("Preview: nothing has changed yet", text, "says so");
            Assert.Equal(0, fake.Log.Count, "a preview never talks to MO2");
            (code, text) = sb.Run("mo2", "queue", q, "--apply", "--lock", lockFile, "--floor", "0");
            Assert.Equal(2, code, "stopped: " + text);
            Assert.Contains("STOPPED at 2. New B", text, "names the item");
            Assert.Contains("no option 'Ultra'", text, "and why");
            Assert.Contains("concord mo2 rollback", text, "rollback offered");
            Assert.True(Directory.Exists(Path.Combine(mods, "New A")), "the first is installed");
            Assert.False(Directory.Exists(Path.Combine(mods, "New B")), "the cancelled one made nothing");
            Assert.Equal(2, fake.Log.Count(l => l.StartsWith("call")), "the third never ran");
            Assert.NotNull(Mo2Change.Open(sb.State("")), "the window stays open");
            Assert.Contains("HELD", File.ReadAllText(lockFile), "and holds the lock");
            // MO2 still running: rollback refuses
            Concord.Cli.Program.RunningNow = () => new HashSet<string> { "ModOrganizer" };
            (code, text) = sb.Run("mo2", "rollback", "--force", "--lock", lockFile);
            Assert.Equal(1, code, "refused beside MO2: " + text);
            Assert.True(Directory.Exists(Path.Combine(mods, "New A")), "nothing moved");
            Concord.Cli.Program.RunningNow = () => [];
            (code, text) = sb.Run("mo2", "rollback", "--force", "--lock", lockFile);
            Assert.Equal(0, code, "rolled back: " + text);
            Assert.Contains("New A moved into", text, "the new folder moved out");
            Assert.False(Directory.Exists(Path.Combine(mods, "New A")), "gone from mods");
            var backup = Directory.GetDirectories(Path.Combine(sb.Ws, "backups", "mo2")).Single();
            Assert.True(File.Exists(Path.Combine(backup, "installed", "New A", "A.esp")), "kept in the backup, never deleted");
            foreach (var (f, bytes) in lists) Assert.True(File.ReadAllBytes(Path.Combine(profile, f)).SequenceEqual(bytes), f + " byte for byte back");
            Assert.False(File.Exists(lockFile), "the lock given back");
            var kinds = Ledger.Read(Path.Combine(sb.Ws, "ledger", "changes.jsonl")).Select(x => x.Kind).ToList();
            Assert.Equal("revert,revert", string.Join(",", kinds), "the list restore and the folder move are in the ledger");
            Assert.Null(InstallQueue.Open(sb.State("")), "the run is closed");
        }
        finally { (Concord.Cli.Program.RunningNow, Concord.Cli.Program.AgentFor) = (keepRun, keepAgent); }
    }

    [Test]
    public static void A_finished_queue_is_undone_with_its_folders()
    {
        using var sb = new Sandbox();
        var downloads = Path.Combine(sb.Root, "downloads");
        Directory.CreateDirectory(downloads);
        File.WriteAllText(Path.Combine(downloads, "A.7z"), "7z");
        var profile = Path.Combine(sb.Root, "profiles", "Test");
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), "*Skyrim.esm\r\n");
        var modlist = File.ReadAllBytes(Path.Combine(profile, "modlist.txt"));
        var fake = new FakeMo2(sb.Root, "Test", Path.Combine(sb.Root, "mods"));
        fake.PluginsOf["New A"] = ["A.esp"];
        var q = Path.Combine(sb.Root, "queue.json");
        File.WriteAllText(q, """{"items": [{"archive": "A.7z", "folder": "New A", "plugins": ["A.esp"]}]}""");
        var lockFile = Path.Combine(sb.Root, "MO2_WRITE.lock");
        var (keepRun, keepAgent) = (Concord.Cli.Program.RunningNow, Concord.Cli.Program.AgentFor);
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            Concord.Cli.Program.AgentFor = (i, c) => (fake, "");
            var (code, text) = sb.Run("mo2", "queue", q, "--apply", "--lock", lockFile, "--floor", "0");
            Assert.Equal(0, code, "done: " + text);
            var id = System.Text.RegularExpressions.Regex.Match(text, @"mo2 undo (\S+) --apply").Groups[1].Value;
            Assert.True(id.Length > 0, "the undo id printed: " + text);
            Assert.True(File.Exists(sb.State("mo2-queue.md")), "its report");
            (code, text) = sb.Run("mo2", "undo", id, "--apply", "--lock", lockFile);
            Assert.Equal(0, code, "undone: " + text);
            Assert.Contains("New A moved into", text, "the folder moved out");
            Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", "New A")), "gone from mods");
            Assert.True(File.ReadAllBytes(Path.Combine(profile, "modlist.txt")).SequenceEqual(modlist), "modlist.txt back");
            Assert.Contains("\"outcome\": \"undone\"", File.ReadAllText(InstallQueue.DoneFile(sb.State(""), id)), "the run says undone");
            Assert.Equal("mo2,mo2,revert", string.Join(",", Ledger.Read(Path.Combine(sb.Ws, "ledger", "changes.jsonl")).Select(x => x.Kind)), "install, undo, folder move");
            // --json for the window: stdout is the run alone, the progress on stderr
            var (jc, jout, jerr) = sb.RunSplit("mo2", "queue", q, "--apply", "--json", "--lock", lockFile, "--floor", "0");
            Assert.Equal(0, jc, "again, as JSON: " + jout + jerr);
            var parsed = JsonNode.Parse(jout)!.AsObject();
            Assert.Equal("ended", parsed["outcome"]?.ToString(), "the run as JSON");
            Assert.Equal("installed", parsed["items"]![0]!["state"]?.ToString(), "with each item's state");
            Assert.Contains("MO2 installs A.7z", jerr, "the progress on stderr");
        }
        finally { (Concord.Cli.Program.RunningNow, Concord.Cli.Program.AgentFor) = (keepRun, keepAgent); }
    }

    /// <summary>A sandbox instance with MO2 closed to the rollback, and a queue of New A and New B.</summary>
    private static void WithQueue(Action<Sandbox, FakeMo2, string, string> run)
    {
        using var sb = new Sandbox();
        Directory.CreateDirectory(Path.Combine(sb.Root, "downloads"));
        foreach (var a in new[] { "A.7z", "B.7z" }) File.WriteAllText(Path.Combine(sb.Root, "downloads", a), "7z");
        File.WriteAllText(Path.Combine(sb.Root, "profiles", "Test", "plugins.txt"), "*Skyrim.esm\r\n");
        var fake = new FakeMo2(sb.Root, "Test", Path.Combine(sb.Root, "mods"));
        var q = Path.Combine(sb.Root, "queue.json");
        File.WriteAllText(q, """{"items": [{"archive": "A.7z", "folder": "New A"}, {"archive": "B.7z", "folder": "New B"}]}""");
        var (keepRun, keepAgent) = (Concord.Cli.Program.RunningNow, Concord.Cli.Program.AgentFor);
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            Concord.Cli.Program.AgentFor = (i, c) => (fake, "");
            run(sb, fake, q, Path.Combine(sb.Root, "MO2_WRITE.lock"));
        }
        finally { (Concord.Cli.Program.RunningNow, Concord.Cli.Program.AgentFor) = (keepRun, keepAgent); }
    }

    /// <summary>Review 22 Dec, M2: a file of a new mod is open in another program while the queue is taken back. The folder
    /// stays whole, the other one still moves, and the same command finishes it later.</summary>
    [Test]
    public static void An_open_file_never_halves_a_folder_and_the_second_run_finishes()
    {
        foreach (var undo in new[] { false, true })
            WithQueue((sb, fake, q, lockFile) =>
            {
                var list = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
                var modlist = File.ReadAllText(list);
                // a rollback takes back a run that stopped: New B's plugin is not in its archive
                if (!undo) File.WriteAllText(q, File.ReadAllText(q).Replace("\"New B\"", "\"New B\", \"plugins\": [\"Missing.esp\"]"));
                var (code, text) = sb.Run("mo2", "queue", q, "--apply", "--lock", lockFile, "--floor", "0");
                Assert.Equal(undo ? 0 : 2, code, "the queue: " + text);
                var id = System.Text.RegularExpressions.Regex.Match(text, undo ? @"mo2 undo (\S+) --apply" : @"the MO2 change (\S+) is still open").Groups[1].Value;
                string[] back = undo ? ["mo2", "undo", id, "--apply", "--lock", lockFile] : ["mo2", "rollback", "--force", "--lock", lockFile];
                var a = Path.Combine(sb.Root, "mods", "New A");
                using (new FileStream(Path.Combine(a, "readme.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    (code, text) = sb.Run(back);
                    Assert.Equal(2, Directory.GetFiles(a).Length, "New A is whole in mods: " + text);
                    Assert.Equal(2, code, "not finished: " + text);
                    Assert.Contains("NOT FINISHED", text, "it says so");
                    Assert.Contains("New A could not be moved", text, "and names the folder");
                }
                Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", "New B")), "New B moved all the same");
                Assert.Equal(modlist, File.ReadAllText(list), "the list is back");
                (code, text) = sb.Run("mo2", "queue", q, "--apply", "--lock", lockFile, "--floor", "0");
                Assert.True(code != 0, "no new queue into the folder that is left: " + text);
                // a folder the user makes under the moved one's name is not the queue's
                Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "New B"));
                (code, text) = sb.Run(back);
                Assert.Equal(0, code, "the second run finishes: " + text);
                Assert.False(Directory.Exists(a), "New A moved now");
                Assert.True(Directory.Exists(Path.Combine(sb.Root, "mods", "New B")), "the user's own folder stays");
                var kept = Directory.GetDirectories(Path.Combine(sb.Ws, "backups", "mo2"), "New *", SearchOption.AllDirectories).Select(d => $"{Path.GetFileName(d)} {Directory.GetFiles(d).Length}");
                Assert.Equal("New A 2,New B 2", string.Join(",", kept.Order()), "both whole in the backup");
                Assert.Null(InstallQueue.Open(sb.State("")), "the run is closed");
                (code, _) = sb.Run(back);
                Assert.True(code != 0, "nothing left to take back");
            });
    }

    /// <summary>Review 22 Dec, M3: Concord stopped while MO2 installed. Its record of the run, as it was on disk at that
    /// moment, is all that is left; the rollback still moves the folder out.</summary>
    [Test]
    public static void Concord_stopped_during_an_install_still_knows_the_folder() => WithQueue((sb, fake, q, lockFile) =>
    {
        string? atThatMoment = null;
        var open = InstallQueue.OpenFile(sb.State(""));
        Concord.Cli.Program.AgentFor = (i, c) => (new Spy(fake, cmd => { if (cmd == "call") atThatMoment = File.ReadAllText(open); }), "");
        File.WriteAllText(q, """{"items": [{"archive": "A.7z", "folder": "New A", "plugins": ["Missing.esp"]}]}""");
        var (code, text) = sb.Run("mo2", "queue", q, "--apply", "--lock", lockFile, "--floor", "0");
        Assert.NotNull(atThatMoment, "the run was on disk: " + text);
        File.WriteAllText(open, atThatMoment!);
        (code, text) = sb.Run("mo2", "rollback", "--force", "--lock", lockFile);
        Assert.Equal(0, code, "rolled back: " + text);
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", "New A")), "the folder MO2 made moved out: " + text);
    });

    /// <summary>Windows refuses a file or folder in the middle (review 22 Dec, C): the run stops like at any other error.</summary>
    [Test]
    public static void Access_denied_stops_the_queue_with_its_record() => WithQueue((sb, fake, q, lockFile) =>
    {
        Concord.Cli.Program.AgentFor = (i, c) => (new Spy(fake, cmd => { if (cmd == "set_mods") throw new UnauthorizedAccessException("Access to the path is denied."); }), "");
        var (code, text) = sb.Run("mo2", "queue", q, "--apply", "--lock", lockFile, "--floor", "0");
        Assert.Equal(2, code, "stopped: " + text);
        Assert.Contains("STOPPED at 1. New A: Access to the path is denied.", text, "where and why");
        Assert.Contains("concord mo2 rollback", text, "and the way back");
        Assert.Equal("stopped", InstallQueue.Open(sb.State(""))!.Outcome, "on record");
        (code, text) = sb.Run("mo2", "rollback", "--lock", lockFile);
        Assert.Equal(0, code, "rolled back: " + text);
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", "New A")), "the folder moved out");
    });

    /// <summary>A folder somebody else made since the preview is not the queue's to move.</summary>
    [Test]
    public static void A_folder_that_appeared_since_the_preview_stays() => WithQueue((sb, fake, q, lockFile) =>
    {
        var mine = Path.Combine(sb.Root, "mods", "New B");
        Concord.Cli.Program.AgentFor = (i, c) => (new Spy(fake, cmd => { if (cmd == "call") Directory.CreateDirectory(mine); }), "");
        var (code, text) = sb.Run("mo2", "queue", q, "--apply", "--lock", lockFile, "--floor", "0");
        Assert.Equal(2, code, "stopped: " + text);
        Assert.Contains("appeared since the preview", text, "why");
        (code, text) = sb.Run("mo2", "rollback", "--force", "--lock", lockFile);
        Assert.Equal(0, code, "rolled back: " + text);
        Assert.True(Directory.Exists(mine), "the user's folder stays: " + text);
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", "New A")), "the queue's own moved");
    });

    /// <summary>Review 22 Dec, S4: the game is started after the first archive.</summary>
    [Test]
    public static void The_game_started_during_the_queue_stops_it_before_the_next_archive() => WithQueue((sb, fake, q, lockFile) =>
    {
        Concord.Cli.Program.AgentFor = (i, c) => (new Spy(fake, cmd => { if (cmd == "refresh") Concord.Cli.Program.RunningNow = () => ["SkyrimSE"]; }), "");
        var (code, text) = sb.Run("mo2", "queue", q, "--apply", "--lock", lockFile, "--floor", "0");
        Assert.Equal(2, code, "stopped: " + text);
        Assert.Contains("SkyrimSE", text, "names the game");
        Assert.Equal(1, fake.Log.Count(l => l.StartsWith("call")), "the second archive never went to MO2");
        Assert.NotNull(Mo2Change.Open(sb.State("")), "the window stays open for a rollback");
    });

    private sealed class Spy(IMo2Agent to, Action<string> before) : IMo2Agent
    {
        public JsonObject Send(string cmd, JsonObject? args, TimeSpan timeout) { before(cmd); return to.Send(cmd, args, timeout); }
    }

    [Test]
    public static void Preflight_refuses_before_anything_is_taken()
    {
        var s = Scratch("pre", "A.7z");
        File.WriteAllText(Path.Combine(s.Inst, "queue.json"), """{"items": [{"archive": "A.7z", "folder": "New A"}]}""");
        var plan = InstallQueue.Plan(Path.Combine(s.Inst, "queue.json"), s.Downloads, s.Mods);
        string? Why(FakeMo2 f, InstallQueueContext c) => InstallQueue.Run(plan, f, c, _ => { }) is { Outcome: "refused" } r ? r.Error : "RAN";
        InstallQueueContext With(Func<InstallQueueContext, InstallQueueContext> f) => f(s.Ctx);
        Assert.Contains("instance", Why(new FakeMo2(Path.Combine(s.Inst, "other"), "Test", s.Mods), s.Ctx)!, "another MO2 instance");
        Assert.Contains("select it in MO2", Why(new FakeMo2(s.Inst, "Other", s.Mods), s.Ctx)!, "another profile");
        Assert.Contains("concord_install", Why(new FakeMo2(s.Inst, "Test", s.Mods) { Extensions = [] }, s.Ctx)!, "no Concord Install");
        Assert.Contains("in use", Why(new FakeMo2(s.Inst, "Test", s.Mods) { InUse = true }, s.Ctx)!, "MO2 in use without the user's note");
        Assert.Contains("game", Why(Fake(s), new InstallQueueContext
        {
            StateDir = s.Ctx.StateDir, BackupsRoot = s.Ctx.BackupsRoot, LedgerFile = s.Ctx.LedgerFile, ProfileDir = s.Ctx.ProfileDir, Instance = s.Ctx.Instance,
            ModsDir = s.Ctx.ModsDir, LockFile = s.Ctx.LockFile, Holder = "t", Running = new HashSet<string> { "SkyrimSE" },
        })!, "the game running");
        Assert.Contains("ticked plugins", Why(Fake(s), new InstallQueueContext
        {
            StateDir = s.Ctx.StateDir, BackupsRoot = s.Ctx.BackupsRoot, LedgerFile = s.Ctx.LedgerFile, ProfileDir = s.Ctx.ProfileDir, Instance = s.Ctx.Instance,
            ModsDir = s.Ctx.ModsDir, LockFile = s.Ctx.LockFile, Holder = "t", Floor = 3,
        })!, "under the floor");
        File.WriteAllText(s.Ctx.LockFile, "HELD by someone 10:00 (2026-12-22): a write");
        Assert.Contains("write lock", Why(Fake(s), s.Ctx)!, "the lock held");
        Assert.Contains("HELD by someone", File.ReadAllText(s.Ctx.LockFile), "their lock untouched");
        File.Delete(s.Ctx.LockFile);
        Assert.Null(Mo2Change.Open(s.Ctx.StateDir), "no window was opened");
        Assert.False(Directory.Exists(s.Ctx.BackupsRoot), "nothing backed up");
        Assert.True(File.ReadAllText(Path.Combine(s.Profile, "modlist.txt")) == "+Base Mod\r\n+Other Mod\r\n", "the lists untouched");
        // with the user's note, MO2 in use goes ahead
        Assert.Equal("RAN", Why(new FakeMo2(s.Inst, "Test", s.Mods) { InUse = true }, With(c => new InstallQueueContext
        {
            StateDir = c.StateDir, BackupsRoot = c.BackupsRoot, LedgerFile = c.LedgerFile, ProfileDir = c.ProfileDir, Instance = c.Instance, ModsDir = c.ModsDir,
            LockFile = c.LockFile, Holder = "t", Confirmed = true, Poll = c.Poll,
        })), "the note lets it run");
    }

    [Test]
    public static void Mcp_queue_is_a_preview_until_the_user_says_yes()
    {
        (string Cmd, string? Outside) P(JsonObject a)
        {
            var (call, problem) = Concord.Cli.McpServer.Prepare("concord_release", a);
            Assert.Null(problem, "prepared");
            return (string.Join(" ", call!.Cmd!), call.Outside);
        }
        var preview = P(new() { ["action"] = "mo2 queue", ["workspace"] = "W", ["file"] = "q.json" });
        Assert.True(preview.Cmd.StartsWith("mo2 queue") && preview.Cmd.Contains("q.json") && !preview.Cmd.Contains("--apply"), preview.Cmd);
        Assert.Null(preview.Outside, "a preview asks nothing");
        var apply = P(new() { ["action"] = "mo2 queue", ["workspace"] = "W", ["file"] = "q.json", ["apply"] = true, ["approved"] = "the user, in chat" });
        Assert.True(apply.Cmd.Contains("--confirm the user, in chat") && apply.Cmd.EndsWith("--apply"), apply.Cmd);
        Assert.Contains("INSTALL the archives", apply.Outside ?? "", "apply asks the user first");
    }

    /// <summary>The real client against a loopback stand-in of the plugin's socket: the token and the request line go out,
    /// one reply line comes back; a channel file naming another host or a dead MO2 is refused.</summary>
    [Test]
    public static void Agent_client_speaks_the_protocol_on_loopback_only()
    {
        var root = Directory.CreateTempSubdirectory("concord-agentclient-").FullName;
        var channel = Path.Combine(root, Mo2AgentClient.ChannelFile);
        Directory.CreateDirectory(Path.GetDirectoryName(channel)!);
        Assert.Contains("no MO2 Agent Control channel", Mo2AgentClient.Connect(root, null).Why, "no MO2");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string? got = null;
        var server = Task.Run(() =>
        {
            using var c = listener.AcceptTcpClient();
            using var st = c.GetStream();
            var r = new StreamReader(st, Encoding.UTF8);
            got = r.ReadLine();
            var w = Encoding.UTF8.GetBytes("{\"ok\": true, \"profile\": \"Test\"}\n");
            st.Write(w);
        });
        File.WriteAllText(channel, $$"""{"host": "127.0.0.1", "port": {{port}}, "token": "abc", "pid": {{Environment.ProcessId}}}""");
        var (client, why) = Mo2AgentClient.Connect(root, "the user, in chat");
        Assert.NotNull(client, "connected: " + why);
        var reply = client!.Send("info", null, TimeSpan.FromSeconds(10));
        server.Wait(TimeSpan.FromSeconds(10));
        listener.Stop();
        Assert.Equal("Test", reply["profile"]?.ToString(), "the reply read");
        var req = JsonNode.Parse(got!)!.AsObject();
        Assert.Equal("abc", req["token"]?.ToString(), "the token sent");
        Assert.Equal("info", req["cmd"]?.ToString(), "the command");
        Assert.Equal("the user, in chat", req["confirm"]?.ToString(), "the user's note, when given");
        File.WriteAllText(channel, """{"host": "10.0.0.5", "port": 1, "token": "abc", "pid": 1}""");
        Assert.Contains("another host", Mo2AgentClient.Connect(root, null).Why, "never another host");
        File.WriteAllText(channel, """{"host": "127.0.0.1", "port": 1, "token": "abc", "pid": 2147483000}""");
        Assert.Contains("not running", Mo2AgentClient.Connect(root, null).Why, "a stale channel file");
    }
}
