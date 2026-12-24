using Concord.Core.Mo2;
using Concord.Core.Steward.PatchFind;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord patches local | pool | fomod: patches already on this PC (SkySteward's patch discovery by Piranha91,
/// ported into Concord.Core.Steward.PatchFind). Reads only: the workspace's MO2 instance, other MO2 instances under the
/// search roots and the download folder; archives are listed or extracted into a fresh temp folder by 7-Zip and nothing
/// in them is run. Each run writes its hit list (schema 1) to state\patches\&lt;probe&gt;.json.</summary>
public static partial class Program
{
    /// <summary>The options `patches` reads off the command line itself: --pair takes two plugin names.</summary>
    private static readonly HashSet<string> PatchesValueOptions = new(StringComparer.OrdinalIgnoreCase)
        { "roots", "downloads", "profile", "list", "out", "7z", "jobs", "max", "mod", "workspace", "with" };

    internal static int RunPatches(Workspace ws, string[] args)
    {
        var sub = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : "local";
        if (sub is not ("local" or "pool" or "fomod")) return Fail($"unknown: concord patches {sub} - use local | pool | fomod ('concord help patches' shows each)");
        var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pairs = new List<(string A, string B)>();
        var noDownloads = false;
        for (var i = args.Length > 1 && !args[1].StartsWith("--") ? 2 : 1; i < args.Length; i++)
        {
            var a = args[i];
            if (a == "--pair")
            {
                if (sub != "local") return Fail("--pair is for 'concord patches local'");
                if (i + 2 >= args.Length || args[i + 1].StartsWith("--") || args[i + 2].StartsWith("--") ||
                    string.IsNullOrWhiteSpace(args[i + 1]) || string.IsNullOrWhiteSpace(args[i + 2]))
                    return Fail("--pair needs two plugin filenames: --pair A.esp B.esp");
                pairs.Add((args[i + 1], args[i + 2]));
                i += 2;
            }
            else if (a == "--no-downloads") noDownloads = true;
            else if (a.StartsWith("--") && PatchesValueOptions.Contains(a[2..]))
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--")) return Fail($"{a} needs a value");
                o[a[2..]] = args[++i];
            }
            // never drop an argument: an ignored one would answer a different question than the one asked
            else return Fail($"unknown option {a} for 'concord patches {sub}' - 'concord help patches' lists them");
        }
        int Int(string key, int fallback)
        {
            if (!o.TryGetValue(key, out var v)) return fallback;
            return int.TryParse(v, out var n) && n >= 0 ? n : throw new InvalidOperationException($"--{key} needs a whole number (got '{v}')");
        }

        // said before the minutes of reading, not after them (review M1)
        if (o.TryGetValue("out", out var given) && File.Exists(given)) return Fail($"--out {given} exists already, so nothing was written. Name a new file");
        var inst = new Instance(ws.Config.Instance);
        var profile = o.GetValueOrDefault("profile") ?? ws.Config.Profile;
        var ignored = ws.IgnoredMods();
        // the other lists: --roots, else this Windows user's MO2 instances (%LOCALAPPDATA%\ModOrganizer); the workspace's
        // instance is always read
        var localMo2 = Path.Combine(Concord.Core.Util.UserFolders.LocalAppData(), "ModOrganizer");
        var roots = o.TryGetValue("roots", out var r)
            ? r.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            : Directory.Exists(localMo2) ? [localMo2] : new List<string>();
        var downloads = noDownloads ? null : o.GetValueOrDefault("downloads") ?? inst.DownloadsDir;
        var json = o.GetValueOrDefault("out") ?? Path.Combine(ws.StateDir, "patches", sub switch
        {
            "local" => "patchfind.json", "pool" => "poolprobe.json", _ => "fomodprobe.json",
        });
        var outW = Console.Out;
        var errW = Console.Error;
        int code;
        switch (sub)
        {
            case "local":
                code = PatchFindRun.Run(new PatchFindOptions(inst.Path, profile, roots, downloads, pairs, Int("list", 30), json, ignored), outW, errW);
                break;
            case "pool":
                if (downloads is null) return Fail("'patches pool' reads the download folder: leave out --no-downloads");
                code = PoolProbe.Run(new PoolProbeOptions(inst.Path, profile, downloads, roots, o.GetValueOrDefault("7z"), Int("list", 40),
                    Int("jobs", 0), Int("max", int.MaxValue), json, ignored), outW, errW);
                break;
            default:
                if (downloads is null) return Fail("'patches fomod' reads the download folder: leave out --no-downloads");
                code = FomodProbe.Run(new FomodProbeOptions(inst.Path, profile, downloads, o.GetValueOrDefault("7z"), Int("list", 40),
                    o.GetValueOrDefault("mod"), Int("jobs", 0), json, ignored), outW, errW);
                break;
        }
        if (code == 0)
            Console.WriteLine("(patch finding from SkySteward by Piranha91; every hit is a candidate, not a fix - read its records or page first)");
        return code;
    }
}
