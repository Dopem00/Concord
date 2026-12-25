using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Setup;

/// <summary>The .NET a helper program needs (tooldrop_1224; the owner, 24 Dec: "it should let housecarl use its own .net if
/// it's installed through concord too"). Read from the program's own runtimeconfig.json, never assumed. First Concord's own:
/// the download brings .NET for concord.exe as loose files, and Lend lays the same files out the way another program looks
/// for them (hard links, so no room; a copy on a drive without them). Only a child process Concord starts is told of it
/// (DOTNET_ROOT), nothing in Windows changes. Else Windows' .NET, looked for where the start itself looks; else missing,
/// with Microsoft's page.</summary>
public static class DotNet
{
    public const string Core = "Microsoft.NETCore.App";

    /// <summary>One framework a program asks for. AnyMajor: its roll forward setting takes a newer major version too.</summary>
    public sealed record Need(string Name, Version Version, bool AnyMajor = false)
    {
        public bool Takes(Version have) => have >= Version && (AnyMajor || have.Major == Version.Major);
    }

    /// <summary>What houseCARL 2.2.3 asks for, for its row while it is not here yet; once it is, its own file says it.</summary>
    public static readonly Need HouseCarlNeeds = new(Core, new Version(10, 0, 0));

    /// <summary>The line on the tool's row. State: own (Concord lends its .NET) | found (Windows' .NET) | missing. System:
    /// Windows' own version or null: an AI app starts the program without Concord. Page, Pick: Microsoft's page and what to
    /// take there.</summary>
    public sealed record Runtime(string Name, string Tool, string State, string? Version, string? System, string Page, string Pick, string Text);

    /// <summary>What a program needs, from NAME.runtimeconfig.json beside it; empty = nothing (no such file, or it brings
    /// its own .NET).</summary>
    public static IReadOnlyList<Need> Needs(string exe)
    {
        try
        {
            var file = Path.ChangeExtension(exe, ".runtimeconfig.json");
            if (!File.Exists(file) || JsonNode.Parse(File.ReadAllText(file))?["runtimeOptions"] is not JsonObject o) return [];
            var any = o["rollForward"]?.GetValue<string>() is { } roll && roll.Contains("Major", StringComparison.OrdinalIgnoreCase);
            var all = (o["frameworks"] as JsonArray)?.ToList() ?? [];
            if (o["framework"] is { } one) all.Add(one);
            return all.Select(f => (Name: f?["name"]?.GetValue<string>(), Version: Parse(f?["version"]?.GetValue<string>())))
                .Where(f => f.Name != null && f.Version != null).Select(f => new Need(f.Name!, f.Version!, any)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return []; }
    }

    private static Version? Parse(string? v) => System.Version.TryParse(v?.Split('-', '+')[0], out var p) ? p : null;

    /// <summary>The runtime line for a tool; null when it needs none. exe null = not here yet: need is what the copy on
    /// Concord's own list needs.</summary>
    public static Runtime? For(string label, string? exe, Need? need = null)
    {
        var needs = exe != null ? Needs(exe) : need != null ? [need] : [];
        if (needs.Count == 0) return null;
        // the one that decides: a framework that is not there, else the first
        var system = needs.Select(InWindows).ToList();
        var gone = system.FindIndex(v => v == null);
        var n = needs[Math.Max(gone, 0)];
        var name = $"{(n.Name == Core ? ".NET Runtime" : n.Name == "Microsoft.WindowsDesktop.App" ? ".NET Desktop Runtime" : n.Name)} {n.Version.Major}";
        var windows = gone >= 0 ? null : system[0]!.ToString();
        var page = $"https://dotnet.microsoft.com/download/dotnet/{n.Version.Major}.{n.Version.Minor}";
        var pick = $"{name}, Installers, x64";
        if (Lends(needs) is { } own)
            return new(name + " (x64)", label, "own", own, windows, page, pick, $"{label} runs on the .NET that comes with Concord. Nothing to install.");
        return windows != null ? new(name + " (x64)", label, "found", windows, windows, page, pick, $"{name} (x64): found ({windows})")
            : new(name + " (x64)", label, "missing", null, null, page, pick,
                $"{name} (x64) is missing. {label} cannot start without it. Get it from Microsoft: {page} and pick \"{pick}\". The .NET inside Concord only works for Concord");
    }

    // ---------- Windows' .NET ----------

    /// <summary>Tests: the folders looked in instead of this PC's (null = this PC's).</summary>
    public static IReadOnlyList<string>? RootsOverride { get; set; }

    /// <summary>The newest version of a framework the program's own start would take: the first of DOTNET_ROOT_X64,
    /// DOTNET_ROOT, the registered install folder and Program Files\dotnet that is there, and only that one.</summary>
    public static Version? InWindows(Need need)
    {
        if (Roots().FirstOrDefault(Directory.Exists) is not { } root || !Directory.Exists(Path.Combine(root, "host", "fxr"))) return null;
        try
        {
            var dir = Path.Combine(root, "shared", need.Name);
            return !Directory.Exists(dir) ? null : Directory.GetDirectories(dir).Select(d => Parse(Path.GetFileName(d))).OfType<Version>().Where(need.Takes).Max();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static IEnumerable<string> Roots()
    {
        if (RootsOverride != null) return RootsOverride;
        string? registered = null;
        if (OperatingSystem.IsWindows())
            try
            {
                using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry32);
                using var key = hklm.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64");
                registered = key?.GetValue("InstallLocation") as string;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return new[] { Environment.GetEnvironmentVariable("DOTNET_ROOT_X64"), Environment.GetEnvironmentVariable("DOTNET_ROOT"), registered,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet") }.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!);
    }

    // ---------- Concord's own .NET, lent ----------

    /// <summary>Tests: the folder Concord's program files are in (null = where concord.exe runs from).</summary>
    public static string? BaseOverride { get; set; }

    /// <summary>Tests: a drive without hard links.</summary>
    public static bool NoHardLinks { get; set; }

    private static string Base => BaseOverride ?? AppContext.BaseDirectory;
    private static string ListFile => Path.Combine(Base, Core + ".deps.json");
    private const string Hostfxr = "hostfxr.dll";
    /// <summary>In Concord's tools folder: the same drive as Concord, so hard links work, and it goes when Concord goes.
    /// ToolFinder never searches it.</summary>
    public const string FolderName = ".dotnet";

    /// <summary>Microsoft's own list of the runtime's files, which the download carries (Concord.csproj, LendableRuntime):
    /// version and file names. Null in a build that brings no .NET, or when a file of it is not there.</summary>
    private static (string Version, List<string> Files)? Own()
    {
        try
        {
            if (!File.Exists(ListFile)) return null;
            foreach (var (_, target) in JsonNode.Parse(File.ReadAllText(ListFile))?["targets"] as JsonObject ?? [])
            foreach (var (pack, parts) in target as JsonObject ?? [])
            {
                if (!pack.StartsWith(Core + ".Runtime.", StringComparison.OrdinalIgnoreCase)) continue;
                var files = new[] { "runtime", "native" }.SelectMany(k => (parts?[k] as JsonObject ?? []).Select(f => Path.GetFileName(f.Key)))
                    .Append(Hostfxr).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return files.All(f => File.Exists(Path.Combine(Base, f))) ? (pack[(pack.IndexOf('/') + 1)..], files) : null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        return null;
    }

    /// <summary>The version Concord lends to a program with these needs; null = it cannot.</summary>
    private static string? Lends(IReadOnlyList<Need> needs) =>
        needs.All(n => n.Name == Core) && Own() is { } own && Parse(own.Version) is { } v && needs.All(n => n.Takes(v)) ? own.Version : null;

    /// <summary>The variables for a child process that runs this program: Concord's own .NET, laid out now when it is not
    /// yet. Empty when the program needs none or Concord cannot lend it (Windows' .NET is used then).</summary>
    public static IReadOnlyDictionary<string, string> Environs(string exe)
    {
        var none = new Dictionary<string, string>();
        if (Needs(exe) is not { Count: > 0 } needs || Lends(needs) == null || Lend() is not { } root) return none;
        return new Dictionary<string, string> { ["DOTNET_ROOT"] = root, ["DOTNET_ROOT_X64"] = root };
    }

    /// <summary>Lays the files out as an installed .NET is: shared\Microsoft.NETCore.App\VERSION\ and host\fxr\VERSION\.
    /// The folder's name holds the version and a mark of the files, so an updated Concord makes a new one and removes the
    /// old. Built under another name and moved at the end: a half-made one is never used. Null when it cannot be made.</summary>
    public static string? Lend()
    {
        if (Own() is not { } own) return null;
        var mark = new StringBuilder();
        foreach (var f in new[] { Core + ".deps.json", Hostfxr, "coreclr.dll", "System.Private.CoreLib.dll" }.Select(f => new FileInfo(Path.Combine(Base, f))).Where(f => f.Exists))
            mark.Append(f.Name).Append(f.Length).Append('|').Append(f.LastWriteTimeUtc.Ticks).Append(';');
        var name = own.Version + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(mark.ToString())))[..8].ToLowerInvariant();
        foreach (var home in new[] { Path.Combine(ToolFinder.ToolsDir, FolderName), Path.Combine(Util.UserFolders.LocalAppData(), "Concord", "dotnet") })
        {
            var root = Path.Combine(home, name);
            if (Whole(root, own)) return root;
            var making = $"{root}.new-{Environment.ProcessId}";
            try
            {
                var shared = Directory.CreateDirectory(Path.Combine(making, "shared", Core, own.Version)).FullName;
                var fxr = Directory.CreateDirectory(Path.Combine(making, "host", "fxr", own.Version)).FullName;
                foreach (var f in own.Files.Append(Core + ".deps.json"))
                    Put(Path.Combine(Base, f), Path.Combine(f == Hostfxr ? fxr : shared, f));
                // not whole (a file was taken away): made again; another Concord may have made it meanwhile
                if (Directory.Exists(root) && !Whole(root, own)) Directory.Delete(root, true);
                if (!Directory.Exists(root)) Util.SafeMove.Patient(() => Directory.Move(making, root));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Away(making);
            if (!Whole(root, own)) continue;
            foreach (var old in Directory.GetDirectories(home).Where(d => !Same(d, root) && !Path.GetFileName(d).Contains(".new-"))) Away(old);
            return root;
        }
        return null;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool Whole(string root, (string Version, List<string> Files) own)
    {
        var shared = Path.Combine(root, "shared", Core, own.Version);
        return File.Exists(Path.Combine(root, "host", "fxr", own.Version, Hostfxr)) && Directory.Exists(shared)
            // the files without hostfxr, and the list itself
            && Directory.EnumerateFiles(shared).Count() == own.Files.Count;
    }

    private static void Put(string from, string to)
    {
        if (NoHardLinks || !OperatingSystem.IsWindows() || !CreateHardLinkW(to, from, IntPtr.Zero)) File.Copy(from, to);
    }

    /// <summary>A folder this class made; one in use stays until the next time.</summary>
    private static void Away(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newName, string existing, IntPtr security);
}
