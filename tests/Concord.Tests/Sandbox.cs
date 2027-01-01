using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>A sandbox MO2 instance in a temp folder (no game) with fixture mods - by default two: a settings file and an
/// SKSE plugin that is no PE file - and a workspace on which inventory, deps and extract ran through the command line.
/// Nothing outside the temp folder is written (the workspace is made without 'concord init', which remembers it as the
/// user's last workspace).</summary>
public sealed class Sandbox : IDisposable
{
    public readonly string Root, Ws, MyGames;

    /// <param name="mods">Extra files, "mods/&lt;mod&gt;/&lt;path&gt;" -> text; each mod named is enabled.</param>
    public Sandbox(IReadOnlyDictionary<string, string>? mods = null)
    {
        // a sandbox has no game: a Skyrim open on the test machine must not stop the log copies
        Concord.Core.Verify.LogCopies.Running = () => false;
        Root = Directory.CreateTempSubdirectory("concord-test-").FullName;
        var game = Path.Combine(Root, "game");
        Directory.CreateDirectory(Path.Combine(game, "Data"));
        File.WriteAllText(Path.Combine(Root, "ModOrganizer.ini"), $"[General]\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
        var extra = (mods ?? new Dictionary<string, string>()).Keys.Select(k => k.Split('/')[1]).Distinct().ToList();
        Write("profiles/Test/modlist.txt", string.Concat(extra.Select(m => "+" + m + "\n")) + "+Config Mod\n+Dll Mod\n");
        Write("profiles/Test/plugins.txt", "");
        Write("mods/Config Mod/SKSE/Plugins/ConfigMod.ini", "[General]\n; turns the feature on\nbEnabled=1\nfChance=25.0\n");
        Write("mods/Dll Mod/SKSE/Plugins/DllMod.dll", "not a PE file");
        foreach (var (rel, text) in mods ?? new Dictionary<string, string>()) Write(rel, text);
        Directory.CreateDirectory(Path.Combine(Root, "overwrite"));
        MyGames = Path.Combine(Root, "My Games");
        Write("My Games/Logs/Script/Papyrus.0.log", "[10/19/2026 - 10:00:00AM] Papyrus log opened (PC)\n" +
                                                    "[10/19/2026 - 10:00:01AM] Memory page: 128 (min) 512 (max) 76800 (max total)\n");
        Ws = Path.Combine(Root, "ws");
        Workspace.Init(new Instance(Root), "Test", Ws);
        foreach (var step in new[] { "inventory", "deps", "extract" })
        {
            var (code, text) = Run(step);
            Assert.Equal(0, code, $"'concord {step}' on the sandbox ({text.Trim()})");
        }
    }

    public void Write(string rel, string text)
    {
        var file = TestSupport.Fence.Own(Root, Path.Combine(Root, rel));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    public string State(string file) => Path.Combine(Ws, "state", file);

    /// <summary>The files 'concord records' leaves when the list has no plugins (the census last): the record-reading
    /// commands then run.</summary>
    public void FakeRecords()
    {
        foreach (var f in new[] { "quests.jsonl", "dialogue.jsonl", "attachments.jsonl" }) File.WriteAllText(State(f), "");
        File.WriteAllText(State("plugin-census.json"), "[]");
    }

    /// <summary>One command on the sandbox workspace: its exit code and everything it printed (stdout and stderr).</summary>
    public (int Code, string Text) Run(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch([.. args, "--workspace", Ws]), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    /// <summary>One command on the sandbox workspace with stdout and stderr apart (a --json answer is stdout alone).</summary>
    public (int Code, string Out, string Err) RunSplit(params string[] args)
    {
        var (so, se) = (new StringWriter(), new StringWriter());
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(so);
        Console.SetError(se);
        try { return (Concord.Cli.Program.Dispatch([.. args, "--workspace", Ws]), so.ToString(), se.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    public MapContext Load(bool needsRecords, RunLog? log = null) =>
        MapContext.Load(Workspace.Open(Ws), new Instance(Root), log ?? new RunLog { Quiet = true }, needsRecords);

    public void Dispose()
    {
        try { Directory.Delete(TestSupport.Fence.Own(Path.GetTempPath(), Root), true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
