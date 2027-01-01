using System.Diagnostics;

namespace Concord.Tests;

/// <summary>publish.ps1: it parses, keeps its switches, and -DryRun shows the plans of the package with .NET inside and
/// of the small one (-NoRuntime) without building, copying or removing anything.</summary>
public static class PublishScriptTests
{
    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Concord.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Concord.sln not found above the test binary");
    }

    /// <summary>Windows PowerShell 5, the shell publish.ps1 is written for: exit code and stdout + stderr.</summary>
    private static (int Exit, string Output) PowerShell(params string[] args)
    {
        var psi = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass" }.Concat(args)) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(60_000)) { p.Kill(true); throw new AssertException("powershell.exe did not finish in 60 s"); }
        return (p.ExitCode, output + err.Result);
    }

    private static string Version(string repo) =>
        System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(repo, "src", "Concord", "Concord.csproj")), @"<Version>([0-9.]+)</Version>").Groups[1].Value;

    [Test]
    public static void Publish_script_parses_and_keeps_every_switch()
    {
        var script = Path.Combine(Repo(), "publish.ps1");
        var (exit, output) = PowerShell("-Command",
            $"$e = $null; $t = $null; $ast = [System.Management.Automation.Language.Parser]::ParseFile('{script.Replace("'", "''")}', [ref]$t, [ref]$e); " +
            "'errors=' + $e.Count; $ast.ParamBlock.Parameters | ForEach-Object { 'param=' + $_.Name.VariablePath.UserPath }");
        Assert.Equal(0, exit, "the parse ran: " + output);
        Assert.Contains("errors=0", output, "publish.ps1 parses with no syntax errors");
        foreach (var name in new[] { "Configuration", "Package", "Desktop", "RequireCompanion", "BuildRoot", "SelfContained", "NoRuntime", "Private", "Runtime", "DryRun" })
            Assert.Contains("param=" + name + "\r\n", output + "\r\n", "publish.ps1 has -" + name);
    }

    /// <summary>25 Dec 2026: Nexus locked the 0.2.3 file because a zip (Concord Companion's) was inside Concord's zip.</summary>
    [Test]
    public static void A_package_with_any_archive_in_it_is_refused()
    {
        var check = Path.Combine(Repo(), "tools", "check-package.ps1");
        var dir = Directory.CreateTempSubdirectory("concord-package-").FullName;
        try
        {
            var pack = Path.Combine(dir, "Concord");
            Directory.CreateDirectory(Path.Combine(pack, "companion"));
            File.WriteAllText(Path.Combine(pack, "README.md"), "a text");
            File.WriteAllText(Path.Combine(pack, "short"), "PK");
            string Zip(string name) { var z = Path.Combine(dir, name); System.IO.Compression.ZipFile.CreateFromDirectory(pack, z, System.IO.Compression.CompressionLevel.Fastest, true); return z; }
            var (exit, output) = PowerShell("-File", check, pack);
            Assert.Equal(0, exit, "a folder without an archive passes: " + output);
            var good = Zip("good.zip");
            (exit, output) = PowerShell("-File", check, good);
            Assert.Equal(0, exit, "and so does its zip: " + output);

            string[] bad = ["ConcordCompanion-0.2.3.zip", "a.7z", "b.rar", "c.gz", "d.cab", "e.BSA"];
            foreach (var f in bad) File.WriteAllText(Path.Combine(pack, "companion", f), "x");
            File.Copy(good, Path.Combine(pack, "companion", "renamed.dat"));
            File.WriteAllText(Path.Combine(pack, "companion", "tar.dat"), new string('x', 257) + "ustar" + new string('x', 20));
            File.WriteAllBytes(Path.Combine(pack, "companion", "zst.dat"), [0x28, 0xB5, 0x2F, 0xFD, 0]);
            foreach (var what in new[] { pack, Zip("bad.zip") })
            {
                (exit, output) = PowerShell("-File", check, what);
                Assert.Equal(1, exit, "refused: " + output);
                foreach (var f in bad.Concat(["renamed.dat", "tar.dat", "zst.dat"])) Assert.Contains(f, output, "names " + f);
                Assert.False(output.Contains("README.md", StringComparison.Ordinal), "and nothing else: " + output);
            }
            Directory.CreateDirectory(Path.Combine(dir, "empty"));
            Assert.Equal(1, PowerShell("-File", check, Path.Combine(dir, "empty")).Exit, "an empty folder is no package");
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>The test behind it was always green, because nobody gave it a word to look for.</summary>
    [Test]
    public static void A_package_with_a_private_name_in_it_or_without_the_look_is_refused()
    {
        var dir = Directory.CreateTempSubdirectory("concord-names-").FullName;
        var was = new[] { "CONCORD_PRIVATE_NAMES", "CONCORD_PRIVACY_TERMS" }.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            var app = Directory.CreateDirectory(Path.Combine(dir, "Concord", "app")).FullName;
            foreach (var f in new[] { "concord.dll", "Concord.Core.dll" }) File.Copy(Path.Combine(AppContext.BaseDirectory, f), Path.Combine(app, f));
            Environment.SetEnvironmentVariable("CONCORD_PRIVACY_TERMS", null);
            var words = Path.Combine(dir, "words.txt");
            (int Exit, string Output) Check(string? text)
            {
                if (text != null) File.WriteAllText(words, text);
                Environment.SetEnvironmentVariable("CONCORD_PRIVATE_NAMES", text == null ? null : words);
                return PowerShell("-File", Path.Combine(Repo(), "tools", "check-names.ps1"), Path.Combine(dir, "Concord"), "-Tests", Path.Combine(AppContext.BaseDirectory, "Concord.Tests.dll"));
            }
            var (exit, output) = Check(null);
            Assert.True(exit == 1 && output.Contains("SKIP ") && output.Contains("nobody looked"), "no list: refused, and it says why: " + output);
            (exit, output) = Check("# notes only\n\n");
            Assert.True(exit == 1 && output.Contains("holds no word"), "an empty list: " + output);
            // made up at run time: a word that stood here would be in the source
            var nobody = "zq" + Guid.NewGuid().ToString("N")[..12];
            (exit, output) = Check(nobody + "   # made up\n");
            Assert.True(exit == 0 && output.Contains("no private name"), "looked and found none: " + output);
            (exit, output) = Check(nobody + "\nSkyrimNet\n");
            Assert.True(exit == 1 && output.Contains("holds 'skyrimnet'"), "one is in it: " + output);
        }
        finally { foreach (var (k, v) in was) Environment.SetEnvironmentVariable(k, v); Directory.Delete(dir, true); }

        var script = File.ReadAllText(Path.Combine(Repo(), "publish.ps1"));
        int look = script.IndexOf("check-names.ps1\") $pack", StringComparison.Ordinal), zips = script.IndexOf("ZipArchiveMode]::Create", StringComparison.Ordinal);
        Assert.True(look > 0 && look < zips, "publish.ps1 looks before it zips");
        Assert.True(script.IndexOf("a package for the public needs", StringComparison.Ordinal) is > 0 and var early && early < script.IndexOf("dotnet @mainArgs", StringComparison.Ordinal), "and says at once when there is no list");
    }

    [Test]
    public static void The_companion_is_a_download_of_its_own()
    {
        var script = File.ReadAllText(Path.Combine(Repo(), "publish.ps1"));
        Assert.False(System.Text.RegularExpressions.Regex.IsMatch(script, @"(Copy|Move)-Item[^\r\n]*\$companion"), "publish.ps1 does not put the companion into the package");
        int before = script.IndexOf("& $check $pack", StringComparison.Ordinal), zips = script.IndexOf("ZipArchiveMode]::Create", StringComparison.Ordinal), after = script.IndexOf("& $check $zip", StringComparison.Ordinal);
        Assert.True(before > 0 && before < zips && zips < after, "it checks the folder before it zips, and the zip");
        foreach (var f in new[] { "README.md", "companion/README.md" })
        {
            var text = File.ReadAllText(Path.Combine(Repo(), f));
            Assert.False(text.Contains(@"companion\ConcordCompanion-", StringComparison.Ordinal) || text.Contains("inside the Concord zip", StringComparison.Ordinal), f + " does not send people into Concord's zip for it");
        }
    }

    [Test]
    public static void The_folder_people_unzipped_is_the_one_above_app()
    {
        var dir = Directory.CreateTempSubdirectory("concord-home-").FullName;
        try
        {
            var app = Path.Combine(dir, "app");
            Directory.CreateDirectory(app);
            Assert.Equal(app, Concord.Core.Setup.ToolFinder.HomeOf(app), "a folder that is only called app");
            File.WriteAllText(Path.Combine(dir, "concord.exe"), "");
            Assert.Equal(dir, Concord.Core.Setup.ToolFinder.HomeOf(app + "\\"), "the download: concord.exe above app");
            Assert.Equal(dir, Concord.Core.Setup.ToolFinder.HomeOf(dir), "the small package and a build of one's own");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Dry_run_puts_dotnet_inside_the_package_and_touches_nothing()
    {
        var repo = Repo();
        var version = Version(repo);
        Assert.True(version.Length > 0, "Concord.csproj has a version");
        var script = Path.Combine(repo, "publish.ps1");
        string[] watched = [Path.Combine(repo, "dist"), Path.Combine(repo, "release"), Path.Combine(repo, "obj", "publish-stage"),
            Path.Combine(repo, "obj", "concord-stage"), Path.Combine(repo, "obj", "desktop-stage"), Path.Combine(repo, "obj", "package-stage")];
        string State() => string.Join("|", watched.Select(d => Directory.Exists(d)
            ? d + ":" + string.Join(",", Directory.EnumerateFileSystemEntries(d, "*", SearchOption.AllDirectories).Order()
                .Select(f => f + "@" + File.GetLastWriteTimeUtc(f).Ticks))
            : d + ":none"));
        var before = State();

        List<string> Publishes(string o) => o.Split('\n').Where(l => l.StartsWith("publish: dotnet publish", StringComparison.Ordinal)).Select(l => l.TrimEnd()).ToList();
        var (exit, inside) = PowerShell("-File", script, "-Package", "-DryRun");
        Assert.Equal(0, exit, "dry run: " + inside);
        Assert.Contains("dry run", inside, "says it is a dry run");
        Assert.Contains("zip: " + Path.Combine(repo, "release", $"Concord-{version}.zip"), inside, "the one download");
        var publishes = Publishes(inside);
        Assert.Equal(3, publishes.Count, "dist, and concord and the window for the package: " + inside);
        var bring = publishes.Where(l => l.EndsWith("--self-contained true -r win-x64", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, bring.Count, "the package's two bring .NET for win-x64, dist does not: " + inside);
        Assert.True(bring.Any(l => l.Contains("Concord.Desktop.csproj", StringComparison.Ordinal) && l.Contains("-p:PublishSingleFile=false", StringComparison.Ordinal)),
            "the window as loose files, so both use the same .NET files");

        Assert.Contains("CONCORD_PRIVATE_NAMES", inside, "the look for private names belongs to it");
        var mine = PowerShell("-File", script, "-Package", "-Private", "-DryRun");
        Assert.True(mine.Exit == 0 && mine.Output.Contains($"Concord-{version}-private.zip") && !mine.Output.Contains("CONCORD_PRIVATE_NAMES"), "a package of one's own says so in its name: " + mine.Output);

        var (exit2, small) = PowerShell("-File", script, "-Package", "-NoRuntime", "-DryRun");
        Assert.Equal(0, exit2, "small dry run: " + small);
        Assert.Contains("zip: " + Path.Combine(repo, "release", "small", $"Concord-{version}.zip"), small, "the small zip has its own folder");
        Assert.False(small.Contains("--self-contained", StringComparison.Ordinal), "and no .NET");
        Assert.Contains("Concord.Desktop.csproj", small, "the window is in it too");

        var (exit3, arm) = PowerShell("-File", script, "-Package", "-Runtime", "win-arm64", "-DryRun");
        Assert.Equal(0, exit3, "win-arm64 dry run: " + arm);
        Assert.Contains($"Concord-{version}-win-arm64.zip", arm, "another runtime is in the zip's name");
        Assert.Contains("--self-contained true -r win-arm64", arm, "and in the publish");

        Assert.True(PowerShell("-File", script, "-NoRuntime", "-DryRun").Exit != 0, "-NoRuntime without -Package is refused");
        Assert.True(PowerShell("-File", script, "-Package", "-NoRuntime", "-SelfContained", "-DryRun").Exit != 0, "with and without .NET at once is refused");
        Assert.True(PowerShell("-File", script, "-SelfContained", "-DryRun").Exit != 0, "-SelfContained without -Package is refused");
        Assert.True(PowerShell("-File", script, "-Package", "-SelfContained", "-Runtime", "linux-x64", "-DryRun").Exit != 0, "a non-Windows runtime is refused");
        Assert.Equal(before, State(), "a dry run leaves dist, release and the stage folders as they were");
    }
}
