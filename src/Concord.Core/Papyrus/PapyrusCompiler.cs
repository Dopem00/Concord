using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Vfs;

namespace Concord.Core.Papyrus;

public sealed record CompileResult(bool Ok, string? Pex, List<string> Errors, string Output);

/// <summary>Where the stock Papyrus sources are: SKSE's (Form.psc with SendModEvent) and the Creation Kit's vanilla set
/// (Scripts.zip extracted to Data\Source\Scripts). Searched in the game's Data folder first, then in the mods (an MO2 mod
/// can carry either set).</summary>
public sealed record StockSources(string? Skse, string? Vanilla, string? Flags, List<string> Problems)
{
    public IEnumerable<string> Dirs => new[] { Skse, Vanilla }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Is a type available as a full stock source (so it needs no header)?</summary>
    public bool Has(string type) => Dirs.Any(d => File.Exists(Path.Combine(d, type + ".psc")));
}

/// <summary>Runs the Creation Kit's PapyrusCompiler.exe so that it works on any Windows locale (DESIGN section 8). The
/// compiler is a .NET Framework program whose keyword checks break under a Turkish locale ("I" lowercases to a dotless
/// "ı"); it is loaded inside a Windows PowerShell 5.1 job (the .NET Framework runtime) with the invariant culture on every
/// thread, and its Main is invoked there. Nothing is installed; the wrapper script is written to a temp folder per run.</summary>
public static class PapyrusCompiler
{
    private const string Wrapper = """
        # Concord: run PapyrusCompiler.exe under the invariant culture (locale-proof). Arguments: see Compile().
        param([string]$Exe, [string]$Psc, [string]$OutDir, [string]$Imports, [string]$Flags, [string]$Log)
        $job = Start-Job -ArgumentList $Exe, $Psc, $OutDir, $Imports, $Flags -ScriptBlock {
            param($Exe, $Psc, $OutDir, $Imports, $Flags)
            $inv = [Globalization.CultureInfo]::InvariantCulture
            [Threading.Thread]::CurrentThread.CurrentCulture = $inv
            [Threading.Thread]::CurrentThread.CurrentUICulture = $inv
            [Globalization.CultureInfo]::DefaultThreadCurrentCulture = $inv
            [Globalization.CultureInfo]::DefaultThreadCurrentUICulture = $inv
            Set-Location -LiteralPath (Split-Path -LiteralPath $Exe)
            $asm = [Reflection.Assembly]::LoadFrom($Exe)
            $sw = New-Object IO.StringWriter
            [Console]::SetOut($sw); [Console]::SetError($sw)
            $a = [string[]]@($Psc, "-f=$Flags", "-i=$Imports", "-o=$OutDir")
            try { $asm.EntryPoint.Invoke($null, @(,$a)) | Out-Null } catch { $sw.WriteLine("CONCORD-EXCEPTION: " + $_.Exception.InnerException) }
            $sw.ToString()
        }
        $out = ''
        if (Wait-Job $job -Timeout 300) { $out = (Receive-Job $job) -join "`n" } else { Stop-Job $job; $out = 'CONCORD-TIMEOUT: the compiler did not finish within 300 s' }
        Remove-Job $job -Force
        [IO.File]::WriteAllText($Log, $out, (New-Object Text.UTF8Encoding($false)))
        """;

    private static readonly Regex ErrorLine = new(@"^(?<file>.+?\.psc)\((?<line>\d+),(?<col>\d+)\):\s*(?<msg>.+)$", RegexOptions.Multiline);

    public static string? CompilerExe(Instance inst)
    {
        var p = Path.Combine(inst.GamePath, "Papyrus Compiler", "PapyrusCompiler.exe");
        return File.Exists(p) ? p : null;
    }

    public static StockSources FindStock(Instance inst, VirtualData v)
    {
        var problems = new List<string>();
        var candidates = new List<string> { Path.Combine(inst.DataDir, "Scripts", "Source"), Path.Combine(inst.DataDir, "Source", "Scripts") };
        foreach (var rel in new[] { "scripts/source/form.psc", "source/scripts/form.psc", "scripts/source/actor.psc", "source/scripts/actor.psc" })
            if (v.Winner(rel) is { Loose: true } w) candidates.Add(Path.GetDirectoryName(w.FullPath)!);
        candidates = candidates.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        string? skse = candidates.FirstOrDefault(d => File.Exists(Path.Combine(d, "Form.psc")) &&
            File.ReadAllText(Path.Combine(d, "Form.psc")).Contains("SendModEvent", StringComparison.OrdinalIgnoreCase));
        string? vanilla = candidates.FirstOrDefault(d => new[] { "Actor", "ObjectReference", "Quest", "Game", "Debug", "Faction", "GlobalVariable", "ReferenceAlias" }
            .All(t => File.Exists(Path.Combine(d, t + ".psc"))));
        if (skse == null) problems.Add("SKSE's Papyrus sources (Form.psc with SendModEvent) were not found in Data\\Scripts\\Source or any mod - install SKSE's scripts");
        if (vanilla == null) problems.Add("the vanilla Papyrus sources were not found - extract the Creation Kit's Data\\Scripts.zip into Data\\Source\\Scripts");
        string? flags = new[] { vanilla, skse }.OfType<string>().Select(d => Path.Combine(d, "TESV_Papyrus_Flags.flg")).FirstOrDefault(File.Exists);
        if (flags == null) problems.Add("TESV_Papyrus_Flags.flg was not found next to the vanilla sources");
        return new StockSources(skse, vanilla, flags, problems);
    }

    /// <summary>Compiles one .psc into outDir. imports = source folders, highest precedence first; the script's own folder
    /// is put first (the compiler looks the script itself up on the import path).</summary>
    public static CompileResult Compile(string exe, string psc, string outDir, IEnumerable<string> imports, string flags)
    {
        imports = new[] { Path.GetDirectoryName(Path.GetFullPath(psc))! }.Concat(imports).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Directory.CreateDirectory(outDir);
        var pex = Path.Combine(outDir, Path.GetFileNameWithoutExtension(psc) + ".pex");
        if (File.Exists(pex)) File.Delete(pex);
        var tmp = Path.Combine(Path.GetTempPath(), "concord-papyrus-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            var script = Path.Combine(tmp, "compile.ps1");
            var log = Path.Combine(tmp, "out.txt");
            Concord.Core.Util.AtomicFile.WriteAllText(script, Wrapper, new UTF8Encoding(true));
            var ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            if (!File.Exists(ps)) return new CompileResult(false, null, ["Windows PowerShell 5.1 (powershell.exe) was not found"], "");
            var psi = new ProcessStartInfo(ps) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script,
                         "-Exe", exe, "-Psc", psc, "-OutDir", outDir, "-Imports", string.Join(";", imports), "-Flags", flags, "-Log", log })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("could not start powershell.exe");
            Concord.Core.Util.ChildInput.Close(p);
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(TimeSpan.FromMinutes(6))) { try { p.Kill(true); } catch (Exception) { } }
            var output = File.Exists(log) ? File.ReadAllText(log) : stdout.Result + stderr.Result;
            var errors = ErrorLine.Matches(output).Select(m => $"{Path.GetFileName(m.Groups["file"].Value)}({m.Groups["line"].Value},{m.Groups["col"].Value}): {m.Groups["msg"].Value.Trim()}")
                .Distinct().ToList();
            foreach (var l in output.Split('\n').Where(l => l.StartsWith("CONCORD-")))
                errors.Add(l.Trim());
            var ok = File.Exists(pex) && errors.Count == 0;
            if (!ok && errors.Count == 0) errors.Add("no .pex was written: " + (output.Trim().Length > 0 ? output.Trim() : "the compiler printed nothing (" + stderr.Result.Trim() + ")"));
            return new CompileResult(ok, ok ? pex : null, errors, output);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
