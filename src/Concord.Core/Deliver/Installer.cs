using System.Diagnostics;
using System.Text;
using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Core.Deliver;

/// <summary>Puts a built delivery into MO2 (rule A5) - into a NEW profile, never the one the workspace reads and the user
/// plays: the new profile is made from it (its lists, settings and game INIs; not its saves or backups), the delivery is
/// a separate mod enabled at the top of the new profile's modlist, and the patched game INIs go into the new profile.
/// Only with MO2 and the game closed; everything it replaces is backed up first. MO2's overwrite folder belongs to every
/// profile, so it is never touched: a file there that beats the delivery is reported.</summary>
public static class Installer
{
    private static readonly string[] Blocking = ["ModOrganizer", "SkyrimSE", "skse64_loader", "sksevr_loader", "SkyrimSELauncher", "SkyrimVR"];

    /// <summary>What a profile made by Concord carries, so a later install may update it (and nothing else).</summary>
    public const string Marker = "concord-profile.json";

    /// <summary>The files a new profile copies from its source: MO2's lists and settings, the game INIs.</summary>
    private static readonly string[] ProfileFiles =
        ["modlist.txt", "plugins.txt", "loadorder.txt", "lockedorder.txt", "archives.txt", "settings.ini", "initweaks.ini",
         "skyrim.ini", "skyrimprefs.ini", "skyrimcustom.ini"];

    private static readonly string[] GameIniFiles = ["skyrim.ini", "skyrimprefs.ini", "skyrimcustom.ini"];

    /// <summary>MO2's lists: what a resync copies again from the played profile (not settings.ini or the game INIs, which the
    /// delivery patches).</summary>
    private static readonly string[] ListFiles = ["modlist.txt", "plugins.txt", "loadorder.txt", "lockedorder.txt", "archives.txt"];

    /// <summary>The plugins of Concord's own packages (bridges, the Chronicle): their mods are Concord's too.</summary>
    private static readonly string[] OwnPlugins = [Bridges.BridgePackage.PatchName + ".esp", Chronicle.ChroniclePackage.PatchName + ".esp"];

    public static List<string> RunningBlockers() => Running();

    /// <summary>What RunningBlockers asks (tests swap it).</summary>
    internal static Func<List<string>> Running = () =>
        Blocking.SelectMany(n => Process.GetProcessesByName(n).Select(p => p.ProcessName)).Distinct().ToList();

    /// <summary>Collisions: files in MO2's overwrite folder that beat the delivered copy (relative paths).</summary>
    public sealed record InstallResult(string BackupDir, List<string> Log, List<string> Collisions);

    /// <summary>The profile <paramref name="name"/>, made from <paramref name="source"/> when it does not exist. Refuses the
    /// source's own name and an existing profile Concord did not make. A source that uses the global game INIs gives the
    /// new profile copies of them (from <paramref name="globalIniFolder"/>) and turns its own INIs on, so delivered INI
    /// values stay in the new profile. An existing Concord profile must still match the played one (<see cref="SyncCheck"/>):
    /// on a difference it is refused with the list, or with <paramref name="resync"/> its lists are copied again
    /// (<see cref="Resync"/>, backed up first).</summary>
    public static Profile MakeProfile(Profile source, string name, string globalIniFolder, string configModName, string backupsDir, bool resync, RunLog log) =>
        MakeProfile(source, name, globalIniFolder, configModName, backupsDir, resync, log, checkBlockers: true);

    internal static Profile MakeProfile(Profile source, string name, string globalIniFolder, string configModName, string backupsDir, bool resync, RunLog log, bool checkBlockers)
    {
        name = name.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidOperationException($"'{name}' is not a usable profile name");
        if (name.Equals(source.Name, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"'{name}' is the profile you play - Concord installs only into a new profile (--to \"Concord {source.Name}\")");
        var inst = source.Instance;
        var dir = Path.Combine(inst.ProfilesDir, name);
        if (Directory.Exists(dir))
        {
            if (!File.Exists(Path.Combine(dir, Marker)))
                throw new InvalidOperationException($"the profile '{name}' exists and Concord did not make it - pick a new name");
            var existing = inst.Profile(name);
            var own = OwnMods(inst, configModName);
            var diff = SyncCheck(source, existing, own);
            if (diff.Count == 0) { log.Info($"profile '{name}' exists (made by Concord) and matches '{source.Name}': updating it"); return existing; }
            if (!resync)
                throw new InvalidOperationException($"the profile '{name}' no longer matches '{source.Name}' (" + string.Join("; ", diff) +
                                                    $") - run again with --resync to copy the lists of '{source.Name}' into it (backed up first)");
            Blockers(checkBlockers);
            Resync(source, existing, own, backupsDir, log);
            return existing;
        }
        Blockers(checkBlockers);
        Directory.CreateDirectory(dir);
        try { FillProfile(source, name, dir, globalIniFolder, log); }
        catch
        {
            // half a profile without its marker would be refused as a stranger's on the next try
            try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Warn($"delete the unfinished profile {dir} before the next try"); }
            throw;
        }
        return inst.Profile(name);
    }

    private static void FillProfile(Profile source, string name, string dir, string globalIniFolder, RunLog log)
    {
        var copied = new List<string>();
        string[] inis = source.Instance.IsVr ? ["skyrimvr.ini", .. GameIniFiles] : GameIniFiles;
        foreach (var f in Directory.Exists(source.Path) ? Directory.GetFiles(source.Path) : [])
            if (ProfileFiles.Concat(inis).Contains(Path.GetFileName(f).ToLowerInvariant()))
            {
                File.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
                copied.Add(Path.GetFileName(f));
            }
        // own game INIs in the new profile, also when the source reads the global ones
        var settings = Path.Combine(dir, "settings.ini");
        var local = File.Exists(settings) && IniFile.Load(settings).Get("General", "LocalSettings") is "true";
        if (!local)
        {
            var fromGlobal = new List<string>();
            foreach (var ini in inis)
                if (Directory.Exists(globalIniFolder) &&
                    Directory.EnumerateFiles(globalIniFolder, "*.ini").FirstOrDefault(f => Path.GetFileName(f).Equals(ini, StringComparison.OrdinalIgnoreCase)) is { } g &&
                    !copied.Contains(Path.GetFileName(g), StringComparer.OrdinalIgnoreCase))
                {
                    File.Copy(g, Path.Combine(dir, Path.GetFileName(g)));
                    copied.Add(Path.GetFileName(g));
                    fromGlobal.Add(Path.GetFileName(g));
                }
            // no game INI to copy (another edition's folder, or the game never ran): own INIs on would leave the new
            // profile with none, so it keeps reading the same global INIs as the played one (review 22 Dec, C9)
            if (fromGlobal.Count > 0)
            {
                SetLocalSettings(settings);
                log.Info($"profile '{name}' uses its own game INIs ({string.Join(", ", fromGlobal)} copied from {globalIniFolder})");
            }
            else log.Warn($"profile '{name}' reads the same global game INIs as '{source.Name}': none found in {globalIniFolder} to copy " +
                          "(the game's My Games folder elsewhere? 'concord tools set logs <its My Games folder>' names it)");
        }
        Json.Write(Path.Combine(dir, Marker), new { MadeBy = "Concord", From = source.Name, At = DateTime.Now.ToString("s"), Copied = copied });
        log.Info($"made profile '{name}' from '{source.Name}': {string.Join(", ", copied)} (no saves: a new game)");
    }

    /// <summary>A new backup folder &lt;time&gt;-&lt;what&gt; (with -2, -3 ... when a run in the same second made one).</summary>
    public static string BackupDir(string backupsDir, string what)
    {
        var stem = Path.Combine(backupsDir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{what}");
        var dir = stem;
        for (var n = 2; Directory.Exists(dir); n++) dir = $"{stem}-{n}";
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Blockers(bool check)
    {
        var running = check ? RunningBlockers() : [];
        if (running.Count > 0) throw new InvalidOperationException($"close {string.Join(", ", running)} first (MO2 and the game must be closed)");
    }

    /// <summary>Concord's own mods: the delivery <paramref name="configModName"/> and the mods holding a package plugin.</summary>
    public static HashSet<string> OwnMods(Instance inst, string configModName)
    {
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { configModName };
        foreach (var plugin in OwnPlugins)
            if (ModPackageInstaller.FindPluginMod(inst, plugin) is { } dir) own.Add(Path.GetFileName(dir));
        return own;
    }

    /// <summary>How the Concord profile <paramref name="target"/> differs from the played <paramref name="source"/> it was made
    /// from: enabled mods, active plugins, and the order of both. Left out: Concord's own mods (<paramref name="ownMods"/>)
    /// and their plugins, and the mods the workspace ignores. Empty = in sync. A mod the user installs or enables later in
    /// the played profile shows here; its settings would be delivered but never load in the Concord profile.</summary>
    public static List<string> SyncCheck(Profile source, Profile target, IReadOnlySet<string> ownMods)
    {
        var diff = new List<string>();
        var ownPlugins = new HashSet<string>(OwnPlugins, StringComparer.OrdinalIgnoreCase);
        foreach (var mod in ownMods)
            if (Directory.Exists(Path.Combine(source.Instance.ModsDir, mod)))
                foreach (var f in Directory.EnumerateFiles(Path.Combine(source.Instance.ModsDir, mod)))
                    if (Path.GetExtension(f).ToLowerInvariant() is ".esp" or ".esm" or ".esl") ownPlugins.Add(Path.GetFileName(f));
        var ignoredPlugins = source.IgnoredPlugins();
        Compare("mod", Mods(source), Mods(target));
        Compare("plugin", Plugins(source), Plugins(target));
        return diff;

        List<string> Mods(Profile p) =>
            p.ModList().Where(m => m.Enabled && !m.Separator && !ownMods.Contains(m.Name) && !source.Ignored.Contains(m.Name)).Select(m => m.Name).ToList();
        List<string> Plugins(Profile p) =>
            p.Plugins().Where(x => x.Active && !ownPlugins.Contains(x.Name) && !ignoredPlugins.Contains(x.Name)).Select(x => x.Name).ToList();
        void Compare(string what, List<string> played, List<string> made)
        {
            var only = played.Except(made, StringComparer.OrdinalIgnoreCase).ToList();
            var extra = made.Except(played, StringComparer.OrdinalIgnoreCase).ToList();
            var verb = what == "mod" ? "enabled" : "active";
            if (only.Count > 0) diff.Add($"{only.Count} {what}(s) {verb} only in '{source.Name}': {Short(only)}");
            if (extra.Count > 0) diff.Add($"{extra.Count} {what}(s) {verb} only in '{target.Name}': {Short(extra)}");
            var a = played.Intersect(made, StringComparer.OrdinalIgnoreCase).ToList();
            var b = made.Intersect(played, StringComparer.OrdinalIgnoreCase).ToList();
            var at = Enumerable.Range(0, a.Count).FirstOrDefault(i => !a[i].Equals(b[i], StringComparison.OrdinalIgnoreCase), -1);
            if (at >= 0) diff.Add($"{what} order differs: '{a[at]}' comes before '{b[at]}' in '{source.Name}', after it in '{target.Name}'");
        }
        static string Short(List<string> names) => string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" and {names.Count - 5} more" : "");
    }

    /// <summary>Copies MO2's lists of <paramref name="source"/> into the Concord profile <paramref name="target"/> again (the old
    /// ones into a backup folder first), then enables Concord's own mods at the top and activates their plugins as before.
    /// The delivery's own line is put back by the install that follows.</summary>
    public static List<string> Resync(Profile source, Profile target, IReadOnlySet<string> ownMods, string backupsDir, RunLog log)
    {
        var backup = BackupDir(backupsDir, "resync");
        var lines = new List<string> { $"resync '{target.Name}' from '{source.Name}'" };
        var ownOn = target.ModList().Where(m => m.Enabled && ownMods.Contains(m.Name)).Select(m => m.Name).ToList();
        var ownActive = target.Plugins().Where(p => p.Active && ownMods.Any(m => File.Exists(Path.Combine(target.Instance.ModsDir, m, p.Name))))
            .Select(p => p.Name).ToList();
        foreach (var f in ListFiles)
            if (File.Exists(Path.Combine(target.Path, f))) Concord.Core.Util.AtomicFile.Copy(Path.Combine(target.Path, f), Path.Combine(backup, f));
        try { CopyLists(source, target, ownOn, ownActive, backup, lines); }
        catch (Exception e)
        {
            var left = PutBack(backup, target.Path, ListFiles);
            throw new InvalidOperationException($"'{target.Name}' was not matched to '{source.Name}': {e.Message.TrimEnd('.')}. " + (left.Count == 0 ? "Its lists are as they were"
                : $"Not put back: {string.Join(", ", left)}; the lists from before are in {backup}"), e);
        }
        Concord.Core.Util.AtomicFile.WriteAllLines(Path.Combine(backup, "resync.log"), lines);
        foreach (var l in lines) log.Info(l);
        return lines;
    }

    /// <summary>Puts these files of a folder back as they are in the backup (one that is not there did not exist: removed).
    /// Returns those that could not be put back.</summary>
    internal static List<string> PutBack(string backup, string dir, IEnumerable<string> files)
    {
        var left = new List<string>();
        foreach (var f in files)
        {
            var (kept, live) = (Path.Combine(backup, f), Path.Combine(dir, f));
            try
            {
                if (!File.Exists(kept)) { if (File.Exists(live)) File.Delete(live); }
                else if (!File.Exists(live) || !Concord.Core.Util.LiveFile.ReadAllBytes(live).AsSpan().SequenceEqual(File.ReadAllBytes(kept)))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(live)!);
                    Concord.Core.Util.AtomicFile.Copy(kept, live);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { left.Add(live); }
        }
        return left;
    }

    private static void CopyLists(Profile source, Profile target, List<string> ownOn, List<string> ownActive, string backup, List<string> lines)
    {
        foreach (var f in ListFiles)
        {
            var from = Path.Combine(source.Path, f);
            var to = Path.Combine(target.Path, f);
            if (File.Exists(from)) Concord.Core.Util.AtomicFile.Copy(from, to);
            else if (File.Exists(to)) File.Delete(to);
        }
        lines.Add($"copied {string.Join(", ", ListFiles.Where(f => File.Exists(Path.Combine(source.Path, f))))} from '{source.Name}' (the old lists in {backup})");
        var modlist = Path.Combine(target.Path, "modlist.txt");
        var ml = Concord.Core.Util.LiveFile.ReadLines(modlist, out var mlEncoding);
        ml.RemoveAll(l => l.Length > 1 && l[0] is '+' or '-' && ownOn.Contains(l[1..], StringComparer.OrdinalIgnoreCase));
        ml.InsertRange(ml.TakeWhile(l => l.StartsWith('#')).Count(), ownOn.Select(m => "+" + m));
        Concord.Core.Util.LiveFile.WriteLines(modlist, ml, mlEncoding);
        if (ownOn.Count > 0) lines.Add($"Concord's own mods enabled at the top again: {string.Join(", ", ownOn)}");
        foreach (var p in ownActive)
        {
            ModPackageInstaller.Activate(Path.Combine(target.Path, "plugins.txt"), "*" + p, lines);
            ModPackageInstaller.Activate(Path.Combine(target.Path, "loadorder.txt"), p, lines);
        }
    }

    /// <summary>LocalSettings=true under [General] of a profile's settings.ini, the rest of the file as it was.</summary>
    private static void SetLocalSettings(string settings)
    {
        Encoding encoding = new UTF8Encoding(false);
        var lines = File.Exists(settings) ? Concord.Core.Util.LiveFile.ReadLines(settings, out encoding) : [];
        var at = lines.FindIndex(l => l.Trim().StartsWith("LocalSettings=", StringComparison.OrdinalIgnoreCase));
        if (at >= 0) lines[at] = "LocalSettings=true";
        else
        {
            var general = lines.FindIndex(l => l.Trim().Equals("[General]", StringComparison.OrdinalIgnoreCase));
            if (general < 0) { lines.Insert(0, "[General]"); general = 0; }
            lines.Insert(general + 1, "LocalSettings=true");
        }
        Concord.Core.Util.LiveFile.WriteLines(settings, lines, encoding);
    }

    public static InstallResult Install(Profile target, string stagingMod, string? stagingInis, string modName, string backupsDir, RunLog log) =>
        Install(target, stagingMod, stagingInis, modName, backupsDir, log, checkBlockers: true);

    /// <summary>The installer self-test: a throwaway MO2 instance inside the workspace's staging folder (never a path from
    /// outside) with a played profile, an earlier delivery and a user file in overwrite; the new profile is made and
    /// installed into with the process check off - the only calls that skip it.</summary>
    public static List<string> SelfTest(string stagingDir, string builtMod, string? builtInis, RunLog log)
    {
        var box = Path.Combine(stagingDir, "install-test");
        if (Directory.Exists(box)) Directory.Delete(box, true);
        var modName = "Concord - Test";
        var play = Path.Combine(box, "profiles", "Play");
        Directory.CreateDirectory(play);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(box, "ModOrganizer.ini"), "[General]\ngamePath=C:/nowhere\nselected_profile=Play\n");
        Concord.Core.Util.AtomicFile.WriteAllLines(Path.Combine(play, "modlist.txt"), ["# This file was automatically generated by Mod Organizer.", "+Some Mod", "-Disabled Mod", "+Base Mod"]);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(play, "plugins.txt"), "*Some.esp\n");
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(play, "settings.ini"), "[General]\nLocalSaves=true\nLocalSettings=false\n");
        Directory.CreateDirectory(Path.Combine(play, "saves"));
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(play, "saves", "save1.ess"), "a save");
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(play, "modlist.txt.bak"), "a backup");
        var global = Path.Combine(box, "My Games");
        Directory.CreateDirectory(global);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(global, "Skyrim.ini"), "[General]\nsLanguage=ENGLISH\n");
        var before = Directory.GetFiles(play, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);
        // the built delivery, or a sample when nothing is decided yet: the installer is tested either way
        var stagingCopy = Path.Combine(box, "staging", modName);
        if (Directory.Exists(builtMod)) CopyDir(builtMod, stagingCopy);
        if (!Directory.Exists(stagingCopy) || !Directory.EnumerateFiles(stagingCopy, "*", SearchOption.AllDirectories).Any())
        {
            Directory.CreateDirectory(Path.Combine(stagingCopy, "MCM", "Settings"));
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(stagingCopy, "MCM", "Settings", "ConcordSelfTest.ini"), "[General]\nbSample=1\n");
        }
        var inis = Path.Combine(box, "staging", "profile-ini");
        if (builtInis != null && Directory.Exists(builtInis)) CopyDir(builtInis, inis);
        if (!Directory.Exists(inis) || Directory.GetFiles(inis, "*.ini").Length == 0)
        {
            Directory.CreateDirectory(inis);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(inis, "Skyrim.ini"), "[General]\nsLanguage=ENGLISH\nuGridsToLoad=5\n");
        }
        // an earlier delivery, and a user file in overwrite that a delivered file collides with
        Directory.CreateDirectory(Path.Combine(box, "mods", modName, "old"));
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(box, "mods", modName, "old", "stale.txt"), "from an earlier run");
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(box, "mods", modName, "meta.ini"), $"[General]\nmodid=0\ncomments={MadeComment} 'Concord Play'.\n");
        var firstFile = Directory.EnumerateFiles(stagingCopy, "*", SearchOption.AllDirectories).First();
        var rel = Path.GetRelativePath(stagingCopy, firstFile);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(box, "overwrite", rel))!);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(box, "overwrite", rel), "the user's own copy");

        var problems = new List<string>();
        var backups = Path.Combine(box, "backups");
        var source = new Instance(box).Profile("Play");
        try { MakeProfile(source, "Play", global, modName, backups, false, log, checkBlockers: false); problems.Add("installing into the played profile was not refused"); }
        catch (InvalidOperationException) { }
        Directory.CreateDirectory(Path.Combine(box, "profiles", "Someone Else"));
        try { MakeProfile(source, "Someone Else", global, modName, backups, false, log, checkBlockers: false); problems.Add("a profile Concord did not make was not refused"); }
        catch (InvalidOperationException) { }
        var target = MakeProfile(source, "Concord Play", global, modName, backups, false, log, checkBlockers: false);
        var r = Install(target, stagingCopy, inis, modName, backups, log, checkBlockers: false);

        foreach (var (f, bytes) in before)
            if (!File.Exists(f) || !File.ReadAllBytes(f).AsSpan().SequenceEqual(bytes)) problems.Add($"the played profile changed: {Path.GetRelativePath(play, f)}");
        if (Directory.GetFiles(play).Length != before.Keys.Count(f => Path.GetDirectoryName(f) == play)) problems.Add("the played profile gained files");
        var np = Path.Combine(box, "profiles", "Concord Play");
        if (!File.Exists(Path.Combine(np, Marker))) problems.Add("the new profile has no Concord marker");
        if (Directory.Exists(Path.Combine(np, "saves")) || File.Exists(Path.Combine(np, "modlist.txt.bak"))) problems.Add("saves or backups were copied into the new profile");
        if (!File.Exists(Path.Combine(np, "plugins.txt"))) problems.Add("plugins.txt was not copied");
        if (!File.Exists(Path.Combine(np, "Skyrim.ini"))) problems.Add("the global Skyrim.ini was not copied into the new profile");
        if (IniFile.Load(Path.Combine(np, "settings.ini")).Get("General", "LocalSettings") != "true") problems.Add("the new profile does not use its own INIs");
        var ml = File.ReadAllLines(Path.Combine(np, "modlist.txt"));
        if (ml.Length != 5 || ml[1] != "+" + modName || ml.Count(l => l.EndsWith(modName)) != 1) problems.Add("modlist.txt: the mod is not enabled exactly once at the top");
        if (!ml[0].StartsWith('#')) problems.Add("modlist.txt: header comment moved");
        if (File.Exists(Path.Combine(box, "mods", modName, "old", "stale.txt"))) problems.Add("the earlier delivery was not replaced");
        if (!File.Exists(Path.Combine(r.BackupDir, "previous mod", modName, "old", "stale.txt"))) problems.Add("the earlier delivery was not backed up");
        if (!File.Exists(Path.Combine(box, "overwrite", rel))) problems.Add("a file in MO2's overwrite folder (every profile's) was touched");
        if (!r.Collisions.Contains(rel.Replace('\\', '/'))) problems.Add("the overwrite file that beats the delivery was not reported");
        foreach (var f in Directory.EnumerateFiles(stagingCopy, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(box, "mods", modName, Path.GetRelativePath(stagingCopy, f));
            if (!File.Exists(dest) || !File.ReadAllBytes(dest).AsSpan().SequenceEqual(File.ReadAllBytes(f))) problems.Add($"not installed byte-identical: {Path.GetRelativePath(stagingCopy, f)}");
        }
        if (!File.Exists(Path.Combine(box, "mods", modName, "meta.ini"))) problems.Add("meta.ini missing");
        foreach (var f in Directory.GetFiles(inis))
                if (!File.Exists(Path.Combine(np, Path.GetFileName(f))) || File.ReadAllText(Path.Combine(np, Path.GetFileName(f))) != File.ReadAllText(f))
                    problems.Add($"the patched {Path.GetFileName(f)} is not in the new profile");
        GainedMod(box, source, target, modName, stagingCopy, inis, global, backups, log, problems);
        return problems;
    }

    /// <summary>The self-test's second install: MO2 lists the delivery in the played profile too (disabled), a bridge package
    /// is enabled only in the Concord profile (both are Concord's own: no difference), and then the played profile gains a
    /// mod and its plugin. The install is refused with the new mod named; --resync copies the lists again, keeps the
    /// package, and the delivery ends up enabled once at the top.</summary>
    private static void GainedMod(string box, Profile source, Profile target, string modName, string stagingCopy, string inis, string global,
                                  string backups, RunLog log, List<string> problems)
    {
        var play = source.Path;
        File.AppendAllLines(Path.Combine(play, "modlist.txt"), ["-" + modName, "-Concord Bridges"]);
        Directory.CreateDirectory(Path.Combine(box, "mods", "Concord Bridges"));
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(box, "mods", "Concord Bridges", OwnPlugins[0]), "stand-in plugin");
        var ml = File.ReadAllLines(Path.Combine(target.Path, "modlist.txt")).ToList();
        ml.Insert(1, "+Concord Bridges");
        Concord.Core.Util.AtomicFile.WriteAllLines(Path.Combine(target.Path, "modlist.txt"), ml);
        File.AppendAllLines(Path.Combine(target.Path, "plugins.txt"), ["*" + OwnPlugins[0]]);
        try { MakeProfile(source, target.Name, global, modName, backups, false, log, checkBlockers: false); }
        catch (InvalidOperationException e) { problems.Add($"Concord's own mods counted as a difference: {e.Message}"); }

        var pl = File.ReadAllLines(Path.Combine(play, "modlist.txt")).ToList();
        pl.Insert(1, "+New Mod");
        Concord.Core.Util.AtomicFile.WriteAllLines(Path.Combine(play, "modlist.txt"), pl);
        File.AppendAllLines(Path.Combine(play, "plugins.txt"), ["*New.esp"]);
        try
        {
            MakeProfile(source, target.Name, global, modName, backups, false, log, checkBlockers: false);
            problems.Add("a Concord profile that lacks a mod of the played profile was not refused");
        }
        catch (InvalidOperationException e) when (!e.Message.Contains("New Mod") || !e.Message.Contains("New.esp") || !e.Message.Contains("--resync"))
        {
            problems.Add($"the out-of-sync refusal does not name the new mod, its plugin and --resync: {e.Message}");
        }
        catch (InvalidOperationException) { }
        var listsBefore = File.ReadAllText(Path.Combine(target.Path, "modlist.txt"));
        var synced = MakeProfile(source, target.Name, global, modName, backups, true, log, checkBlockers: false);
        Install(synced, stagingCopy, inis, modName, backups, log, checkBlockers: false);
        var ml2 = File.ReadAllLines(Path.Combine(target.Path, "modlist.txt"));
        var pl2 = File.ReadAllLines(Path.Combine(target.Path, "plugins.txt"));
        if (!ml2.Contains("+New Mod") || !pl2.Contains("*New.esp")) problems.Add("--resync did not bring the played profile's new mod and plugin");
        if (ml2.Length < 2 || ml2[1] != "+" + modName || ml2.Count(l => l.EndsWith(modName)) != 1) problems.Add("after --resync the delivery is not enabled exactly once at the top");
        if (!ml2.Contains("+Concord Bridges") || ml2.Contains("-Concord Bridges") || pl2.Count(l => l == "*" + OwnPlugins[0]) != 1)
            problems.Add("--resync dropped Concord's bridge package or its plugin");
        if (SyncCheck(source, synced, OwnMods(source.Instance, modName)) is { Count: > 0 } left) problems.Add("still out of sync after --resync: " + string.Join("; ", left));
        if (!Directory.EnumerateFiles(backups, "modlist.txt", SearchOption.AllDirectories).Any(f => Path.GetFileName(Path.GetDirectoryName(f)!).Contains("-resync") && File.ReadAllText(f) == listsBefore))
            problems.Add("--resync did not back up the old modlist.txt");
    }

    internal static InstallResult Install(Profile target, string stagingMod, string? stagingInis, string modName, string backupsDir, RunLog log, bool checkBlockers)
    {
        var running = checkBlockers ? RunningBlockers() : [];
        if (running.Count > 0) throw new InvalidOperationException($"close {string.Join(", ", running)} first (MO2 and the game must be closed)");
        if (!Directory.Exists(stagingMod)) throw new DirectoryNotFoundException($"no built delivery at {stagingMod} - run 'concord deliver build'");
        if (!File.Exists(Path.Combine(target.Path, Marker)))
            throw new InvalidOperationException($"'{target.Name}' was not made by Concord - Concord installs only into a profile it made");
        var inst = target.Instance;
        var mod = Path.Combine(inst.ModsDir, modName);
        var (building, old) = (mod + ".concord-new", mod + ".concord-old");
        foreach (var dir in new[] { mod, building, old })
            if (Directory.Exists(dir) && !IsDelivery(dir))
                throw new InvalidOperationException($"the mod folder {dir} was not made by Concord, so nothing was installed - rename that mod in MO2 and run the install again");
        // an install stopped half way: between the two renames the earlier delivery is only in .concord-old
        if (Directory.Exists(old) && !Directory.Exists(mod)) Util.SafeMove.Patient(() => Directory.Move(old, mod));
        foreach (var dir in new[] { building, old })
            if (Directory.Exists(dir)) Util.SafeMove.Patient(() => Directory.Delete(dir, true));
        var backup = BackupDir(backupsDir, "deliver");
        var lines = new List<string> { $"target profile '{target.Name}'" };

        // 1. the new profile's modlist.txt
        var modlist = Path.Combine(target.Path, "modlist.txt");
        File.Copy(modlist, Path.Combine(backup, "modlist.txt"));
        lines.Add($"backed up {modlist}");

        // 2. an earlier delivery of the same name
        var replaces = Directory.Exists(mod);
        if (replaces) CopyDir(mod, Path.Combine(backup, "previous mod", modName));

        // 3. the new mod, built beside the old one and then swapped in: a copy that stops half way leaves the old one whole.
        // meta.ini first, so a half-built folder is known as Concord's
        try
        {
            Directory.CreateDirectory(building);
            var meta = $"[General]\nmodid=0\nversion={DateTime.Now:yyyy.MM.dd}\ninstalled=true\ncomments={MadeComment} '{target.Name}'. Keep at TOP priority. Rebuild with 'concord deliver build'.\n" +
                       $"\n[Concord]\ndelivery={(modName.StartsWith("Concord - ", StringComparison.Ordinal) ? modName[10..] : modName)}\n";
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(building, "meta.ini"), meta, new UTF8Encoding(false));
            CopyDir(stagingMod, building);
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(building, "meta.ini"), meta, new UTF8Encoding(false));
            if (replaces) Util.SafeMove.Patient(() => Directory.Move(mod, old));
            try { Util.SafeMove.Patient(() => Directory.Move(building, mod)); }
            catch when (replaces) { Util.SafeMove.Patient(() => Directory.Move(old, mod)); throw; }
        }
        catch
        {
            try { if (Directory.Exists(building)) Directory.Delete(building, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        if (replaces)
        {
            lines.Add($"previous '{modName}' backed up and replaced");
            try { Directory.Delete(old, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lines.Add($"the old copy {old} could not be removed ({e.Message.Trim()}): delete that folder by hand");
            }
        }
        lines.Add($"installed {mod}");

        // 4. MO2's overwrite folder is every profile's: a file there beats the delivery - reported, never moved
        var collisions = new List<string>();
        foreach (var file in Directory.EnumerateFiles(mod, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(mod, file);
            if (rel.Equals("meta.ini", StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(Path.Combine(inst.OverwriteDir, rel))) continue;
            collisions.Add(rel.Replace('\\', '/'));
            lines.Add($"NOT WINNING overwrite\\{rel} beats the delivered copy - MO2's overwrite belongs to every profile, so Concord leaves it: " +
                      "move it into a mod (MO2: right-click Overwrite > Create Mod) and keep that mod below the delivery in the new profile");
        }

        // 5. enable the mod at the top of the new profile's modlist (first line after MO2's comment header = highest priority).
        // Asked again first: MO2 started during the copy would overwrite the list on its exit (review C29)
        if (checkBlockers && RunningBlockers() is { Count: > 0 } late)
            throw new InvalidOperationException($"{string.Join(", ", late)} started during the install: '{modName}' was copied to {mod} but is NOT " +
                                                $"enabled in '{target.Name}' and its INIs are not patched - close {string.Join(", ", late)} and run the install again");
        var ml = Concord.Core.Util.LiveFile.ReadLines(modlist, out var mlEncoding);
        ml.RemoveAll(l => l.Length > 1 && l[1..].Equals(modName, StringComparison.OrdinalIgnoreCase) && l[0] is '+' or '-');
        var at = ml.TakeWhile(l => l.StartsWith('#')).Count();
        ml.Insert(at, "+" + modName);
        Concord.Core.Util.LiveFile.WriteLines(modlist, ml, mlEncoding);
        lines.Add($"'{modName}' enabled at the top of {modlist}");

        // 6. the patched game INIs into the new profile (it uses its own INIs when MakeProfile found the global ones to copy)
        var ownInis = File.Exists(Path.Combine(target.Path, "settings.ini")) &&
                      IniFile.Load(Path.Combine(target.Path, "settings.ini")).Get("General", "LocalSettings") is "true";
        if (stagingInis != null && Directory.Exists(stagingInis))
            foreach (var ini in Directory.GetFiles(stagingInis, "*.ini"))
            {
                if (!ownInis)
                {
                    lines.Add($"NOT INSTALLED {Path.GetFileName(ini)}: '{target.Name}' reads the global game INIs, so a copy in the profile would not be read - set its keys by hand (MANUAL.md)");
                    continue;
                }
                var dest = Directory.EnumerateFiles(target.Path, "*.ini").FirstOrDefault(f => Path.GetFileName(f).Equals(Path.GetFileName(ini), StringComparison.OrdinalIgnoreCase))
                           ?? Path.Combine(target.Path, Path.GetFileName(ini));
                if (File.Exists(dest))
                {
                    Directory.CreateDirectory(Path.Combine(backup, "profile"));
                    Concord.Core.Util.AtomicFile.Copy(dest, Path.Combine(backup, "profile", Path.GetFileName(dest)));
                }
                Concord.Core.Util.AtomicFile.Copy(ini, dest);
                lines.Add($"patched {Path.GetFileName(dest)} into the profile");
            }
        Concord.Core.Util.AtomicFile.WriteAllLines(Path.Combine(backup, "install.log"), lines);
        foreach (var l in lines) log.Info(l);
        return new InstallResult(backup, lines, collisions);
    }

    private const string MadeComment = "Built by Concord: decided settings for profile";

    /// <summary>A delivery mod Concord made: [Concord] delivery= in its meta.ini (MO2 keeps keys it does not know), or, from
    /// 0.2.0 and before, Concord's comment there.</summary>
    internal static bool IsDelivery(string dir)
    {
        var file = Path.Combine(dir, "meta.ini");
        if (!File.Exists(file)) return false;
        var meta = IniFile.Load(file);
        return meta.Get("Concord", "delivery") is { Length: > 0 } || (meta.Get("General", "comments") ?? "").Trim('"').StartsWith(MadeComment, StringComparison.Ordinal);
    }

    private static void CopyDir(string from, string to)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            Concord.Core.Util.AtomicFile.Copy(f, dest);
        }
    }
}
