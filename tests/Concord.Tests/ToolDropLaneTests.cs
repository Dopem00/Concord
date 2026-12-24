using System.Text.Json.Nodes;
using Concord.Core.Setup;

namespace Concord.Tests;

/// <summary>tooldrop_1224 (0.2.2): houseCARL on the .NET Concord brings, Found only after a start, tools found in an
/// Extract All folder, the zip lying in the tools folder.</summary>
public static class ToolDropLaneTests
{
    private const string Version = "10.0.14";

    /// <summary>A temp Concord folder with its own LOCALAPPDATA; all put back.</summary>
    private static void With(Action<string> body)
    {
        var root = Directory.CreateTempSubdirectory("concord-tooldrop-").FullName;
        var keep = new[] { "LOCALAPPDATA", "CONCORD_HOUSECARL" }.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(root, "Local"));
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", null);
            ToolFinder.ConcordDirOverride = Path.Combine(root, "Concord");
            Directory.CreateDirectory(ToolFinder.ToolsDir);
            DotNet.RootsOverride = [];
            body(root);
        }
        finally
        {
            ToolFinder.ConcordDirOverride = null;
            (DotNet.BaseOverride, DotNet.RootsOverride, DotNet.NoHardLinks) = (null, null, false);
            ToolStarted.FailedFor = TimeSpan.FromMinutes(1);
            foreach (var (k, v) in keep) Environment.SetEnvironmentVariable(k, v);
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Put(string path, string text = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>A program that needs .NET 10, as houseCARL's own file says it.</summary>
    private static string Program(string dir, string version = "10.0.0", string more = "")
    {
        Put(Path.Combine(dir, "housecarl-mcp.runtimeconfig.json"),
            """{"runtimeOptions":{"tfm":"net10.0",MORE"framework":{"name":"Microsoft.NETCore.App","version":"VER"}}}""".Replace("MORE", more).Replace("VER", version));
        return Put(Path.Combine(dir, "housecarl-mcp.exe"), "not a program");
    }

    /// <summary>The program folder of a published Concord: the runtime's files loose, and its list.</summary>
    private static void Published(string root, string version = Version, string text = "a")
    {
        DotNet.BaseOverride = Path.Combine(root, "Concord");
        foreach (var f in new[] { "System.Runtime.dll", "System.Private.CoreLib.dll", "coreclr.dll", "hostfxr.dll" }) Put(Path.Combine(DotNet.BaseOverride, f), text);
        Put(Path.Combine(DotNet.BaseOverride, "Microsoft.NETCore.App.deps.json"),
            """{"targets":{".NETCoreApp,Version=v10.0":{},".NETCoreApp,Version=v10.0/win-x64":{"Microsoft.NETCore.App.Runtime.win-x64/VER":{"runtime":{"System.Runtime.dll":{},"System.Private.CoreLib.dll":{}},"native":{"coreclr.dll":{}}}}}}""".Replace("VER", version));
    }

    private static string Windows(string root, string version)
    {
        var dir = Path.Combine(root, "dotnet");
        Directory.CreateDirectory(Path.Combine(dir, "host", "fxr", version));
        Directory.CreateDirectory(Path.Combine(dir, "shared", DotNet.Core, version));
        DotNet.RootsOverride = [Path.Combine(root, "gone"), dir];
        return dir;
    }

    [Test]
    public static void HouseCarl_runs_on_the_dotnet_concord_brings() => With(root =>
    {
        var exe = Program(Path.Combine(root, "hc"));
        Published(root);
        Windows(root, "10.0.3");
        var rt = DotNet.For("houseCARL", exe)!;
        Assert.Equal(("own", Version, "10.0.3"), (rt.State, rt.Version, rt.System), "Concord's own first, also with one in Windows");
        Assert.Equal("houseCARL runs on the .NET that comes with Concord. Nothing to install.", rt.Text, "the words");
        var env = DotNet.Environs(exe);
        var lent = env["DOTNET_ROOT"];
        Assert.Equal(lent, env["DOTNET_ROOT_X64"], "both variables");
        Assert.True(lent.StartsWith(ToolFinder.ToolsDir, StringComparison.OrdinalIgnoreCase), "beside Concord: " + lent);
        foreach (var f in new[] { @"host\fxr\10.0.14\hostfxr.dll", @"shared\Microsoft.NETCore.App\10.0.14\coreclr.dll", @"shared\Microsoft.NETCore.App\10.0.14\Microsoft.NETCore.App.deps.json" })
            Assert.True(File.Exists(Path.Combine(lent, f)), f);
        Assert.Equal(lent, DotNet.Lend(), "made once");

        // a file taken away: made whole again
        File.Delete(Path.Combine(lent, "shared", DotNet.Core, Version, "coreclr.dll"));
        Assert.True(DotNet.Lend() == lent && File.Exists(Path.Combine(lent, "shared", DotNet.Core, Version, "coreclr.dll")), "repaired");

        // Concord updated: a new folder, the old one gone
        Published(root, "10.0.15", "newer");
        var after = DotNet.Lend()!;
        Assert.True(after != lent && !Directory.Exists(lent), "the old one is gone");
        Assert.Equal("newer", File.ReadAllText(Path.Combine(after, "shared", DotNet.Core, "10.0.15", "coreclr.dll")), "the new files");

        Put(Path.Combine(after, "shared", "housecarl-mcp.exe"));
        Assert.True(ToolFinder.InFolder(ToolFinder.ToolsDir, "housecarl-mcp.exe") == null, "never searched for tools");
    });

    [Test]
    public static void Without_hard_links_the_dotnet_files_are_copied() => With(root =>
    {
        Published(root);
        DotNet.NoHardLinks = true;
        var lent = DotNet.Lend()!;
        Put(Path.Combine(DotNet.BaseOverride!, "coreclr.dll"), "changed");
        Assert.Equal("a", File.ReadAllText(Path.Combine(lent, "shared", DotNet.Core, Version, "coreclr.dll")), "a copy of its own");
    });

    [Test]
    public static void The_dotnet_a_program_needs_is_read_and_looked_for() => With(root =>
    {
        var exe = Program(Path.Combine(root, "hc"));
        var rt = DotNet.For("houseCARL", exe)!;
        Assert.Equal(("missing", ".NET Runtime 10 (x64)", (string?)null), (rt.State, rt.Name, rt.System), "nowhere");
        Assert.Contains("https://dotnet.microsoft.com/download/dotnet/10.0", rt.Text, "Microsoft's page");
        Assert.Contains(".NET Runtime 10, Installers, x64", rt.Text, "what to pick");
        Windows(root, "9.0.9");
        Assert.Equal("missing", DotNet.For("houseCARL", exe)!.State, "an older one does not count");
        Windows(root, "10.0.7");
        rt = DotNet.For("houseCARL", exe)!;
        Assert.Equal(("found", "10.0.7"), (rt.State, rt.Version), "Windows' own, seen without a restart");
        Assert.Equal(0, DotNet.Environs(exe).Count, "nothing to tell the program");
        Assert.Equal("missing", DotNet.For("x", Program(Path.Combine(root, "a"), "11.0.0"))!.State, "a program for 11");
        Assert.Equal("found", DotNet.For("x", Program(Path.Combine(root, "b"), "8.0.0", "\"rollForward\":\"LatestMajor\","))!.State, "rolls forward");
        Assert.True(DotNet.For("x", Put(Path.Combine(root, "c", "tool.exe"))) == null, "a program without .NET");
    });

    [Test]
    public static void Found_only_after_it_started_once() => With(root =>
    {
        var tool = ToolFinder.Get("housecarl");
        var exe = Program(Path.Combine(ToolFinder.ToolsDir, "houseCARL"));
        var (ok, line) = ToolStarted.Check(tool, exe);
        Assert.False(ok, "no .NET: not found");
        Assert.Contains("is missing. houseCARL cannot start without it", line, "why");
        Windows(root, "10.0.7");
        (ok, line) = ToolStarted.Check(tool, exe);
        Assert.False(ok || line.Contains("is missing"), ".NET came: asked again at once, and this file is no program: " + line);

        ToolStarted.Passed(tool, exe, "it answered");
        Assert.Equal((true, "it answered"), ToolStarted.Check(tool, exe), "remembered: not started again");
        File.WriteAllText(exe, "another file");
        Assert.False(ToolStarted.Check(tool, exe).Ok, "another file: started again");
        Assert.Equal((true, ""), ToolStarted.Check(ToolFinder.Get("7z"), exe), "no start test for 7-Zip");
    });

    [Test]
    public static void An_extract_all_folder_is_found() => With(root =>
    {
        var exe = Put(Path.Combine(ToolFinder.ToolsDir, "houseCARL", "houseCARL 181738 2.2.3 2026-12-08T09-34Z OyYrP2IC1", "houseCARL", "housecarl", "server", "housecarl-mcp.exe"));
        Assert.Equal(exe, ToolFinder.Find("housecarl").Path, "Windows' Extract All");
        Directory.Move(Path.Combine(ToolFinder.ToolsDir, "houseCARL"), Path.Combine(ToolFinder.ToolsDir, "houseCARL.kept-1"));
        Assert.True(ToolFinder.InFolder(ToolFinder.ToolsDir, "housecarl-mcp.exe") == null, "a removed copy stays out");
    });

    [Test]
    public static void A_zip_in_the_tools_folder_is_named() => With(root =>
    {
        Assert.True(ToolFinder.ZipHere("housecarl") == null, "none");
        var zip = Put(Path.Combine(ToolFinder.ToolsDir, "houseCARL", "houseCARL 181738 2.2.3 2026-12-08T09-34Z OyYrP2IC1.zip"));
        Assert.Equal(zip, ToolFinder.ZipHere("housecarl"), "in its folder");
        Assert.True(ToolFinder.ZipHere("resaver") == null, "another tool's");
        Assert.Equal(Put(Path.Combine(ToolFinder.ToolsDir, "ReSaver-1.2.7z")), ToolFinder.ZipHere("resaver"), "loose in tools");
    });
}
