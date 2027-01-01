using System.Diagnostics;
using System.Text;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>A step the player can take from Concord: the command as it stands is its preview, or only asks to be applied.</summary>
public sealed record WontStartFix(string Label, List<string> Command);

/// <summary>One plugin a finding is about, and where its winning file is.</summary>
public sealed record WontStartPlugin(string Plugin, string? Mod);

/// <summary>One finding. Severity is one of WontStart.Stops / May / Unknown, in these words everywhere.</summary>
public sealed class WontStartFinding
{
    /// <summary>1-8, the check it comes from (WontStart.CheckNames).</summary>
    public int Check { get; set; }
    public string Kind { get; set; } = "";
    public string Severity { get; set; } = "";
    public string Title { get; set; } = "";
    public string What { get; set; } = "";
    /// <summary>The mod with the fault; null = none (the game, SKSE) or not known.</summary>
    public string? Mod { get; set; }
    /// <summary>What to do, in words.</summary>
    public string Do { get; set; } = "";
    public string? Link { get; set; }
    public List<WontStartPlugin> Plugins { get; set; } = [];
    public List<WontStartFix> Fixes { get; set; } = [];
}

/// <summary>One of the eight checks. State: "ok", "found" (see the findings), "could not check", "not needed".</summary>
public sealed record WontStartCheck(int Number, string Name, string State, string What);

public sealed record WontStartLog(string Name, string Path, bool There, string? Written);

public sealed class WontStartReport
{
    public string Taken { get; set; } = "";
    public string Profile { get; set; } = "";
    public string? Game { get; set; }
    public string? Skse { get; set; }
    /// <summary>The one line to read first.</summary>
    public string Answer { get; set; } = "";
    public int Stops => Findings.Count(f => f.Severity == WontStart.Stops);
    public int May => Findings.Count(f => f.Severity == WontStart.May);
    public int Unknown => Findings.Count(f => f.Severity == WontStart.Unknown);
    /// <summary>What stops the start first, then what may, then what could not be checked; each group in the order of the checks.</summary>
    public List<WontStartFinding> Findings { get; set; } = [];
    public List<WontStartCheck> Checks { get; set; } = [];
    public List<string> NotChecked { get; set; } = [];
    /// <summary>The logs to look at when nothing was found.</summary>
    public List<WontStartLog> Logs { get; set; } = [];
    public string? LastGood { get; set; }
    public long Ms { get; set; }
}

/// <summary>What the check reads besides the profile.</summary>
public sealed class WontStartInput
{
    public string MyGames { get; set; } = GameLogs.DefaultMyGames();
    public DateTime Now { get; set; } = DateTime.Now;
    /// <summary>The player's own "it works now" marks (ledger\good.jsonl).</summary>
    public IReadOnlyList<GoodMark> Marks { get; set; } = [];
    /// <summary>The Nexus pages saved on this PC; null = none.</summary>
    public string? CatalogDir { get; set; }
}

/// <summary>concord wontstart: why Skyrim does not open, one answer first. Joins checks that lie apart elsewhere (the setup
/// page's SKSE and Address Library rows, missing masters, the slot count, SKSE's log, the crash logs) in the order the game
/// needs them, from the lists, the plugin headers and the logs alone: no record check, no houseCARL, no index of all files.
/// Reads only.</summary>
public static class WontStart
{
    public const string Stops = "stops the start", May = "may stop it", Unknown = "could not check";

    public static readonly string[] CheckNames =
    [
        "The game's files and version", "SKSE", "Address Library", "Missing or unticked masters", "Too many plugins",
        "Plugins for a newer game version", "SKSE plugins that did not load", "The newest crash log",
    ];

    /// <summary>A crash after this much play is no failed start: the game had opened.</summary>
    public static readonly TimeSpan StartTime = TimeSpan.FromMinutes(3);

    /// <summary>How long the saved Nexus pages may be searched for a missing master; not reached by then = not known.</summary>
    public static readonly TimeSpan NotesTime = TimeSpan.FromSeconds(2);

    private const string SksePage = "https://skse.silverlock.org", AddressPage = "https://www.nexusmods.com/skyrimspecialedition/mods/32444",
        VrAddressPage = "https://www.nexusmods.com/skyrimspecialedition/mods/58101",
        BackportPage = "https://www.nexusmods.com/skyrimspecialedition/mods/106441",
        VrEslPage = "https://www.nexusmods.com/skyrimspecialedition/mods/106712";
    private const StringComparison Oic = StringComparison.OrdinalIgnoreCase;

    /// <summary>A file's version, null = it has none (tests put their own in: a made-up game folder has no real .exe).</summary>
    public static Func<string, string?> FileVersion { get; set; } = WindowsVersion;

    public static string? WindowsVersion(string file) => FileVersionInfo.GetVersionInfo(file).FileVersion?.Replace(", ", ".");

    /// <param name="logs">false: only what the files say about the next start (checks 1 to 6), not the logs of the last one</param>
    public static WontStartReport Run(Profile profile, WontStartInput input, bool logs = true)
    {
        var clock = Stopwatch.StartNew();
        var r = new WontStartReport { Taken = input.Now.ToString("yyyy-MM-ddTHH:mm:ss"), Profile = profile.Name };
        var s = new State(profile, input, r);
        Game(s);
        Skse(s);
        AddressLib(s);
        Headers(s);
        Masters(s);
        Slots(s);
        NewerGame(s);
        if (logs)
        {
            SkseLog(s);
            Crash(s);
        }
        r.Findings = r.Findings.OrderBy(f => f.Severity == Stops ? 0 : f.Severity == May ? 1 : 2).ThenBy(f => f.Check).ToList();
        Finish(s);
        r.Ms = clock.ElapsedMilliseconds;
        return r;
    }

    private sealed class State(Profile profile, WontStartInput input, WontStartReport r)
    {
        public readonly Profile Profile = profile;
        public readonly Instance Inst = profile.Instance;
        public readonly WontStartInput In = input;
        public readonly WontStartReport R = r;
        public Dictionary<string, (string Layer, string Path)> Plugins = new(StringComparer.OrdinalIgnoreCase), Dlls = new(StringComparer.OrdinalIgnoreCase), Libraries = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>The Root folders of the mods that are on, the highest priority first (Root Builder).</summary>
        public readonly List<string> Roots = [];
        public List<string> Active = [];
        public readonly Dictionary<string, EspHeader> Heads = new(StringComparer.OrdinalIgnoreCase);
        public Version? Game;
        /// <summary>.NET Script Framework is there: it writes the crash logs then (games before 1.6).</summary>
        public volatile bool NetFramework;
        /// <summary>Skyrim VR: it has its own SKSE (SKSEVR), Address Library and log.</summary>
        public bool Vr;
        /// <summary>Folders Windows did not open (no rights, a link to a place that is gone), and its words.</summary>
        public readonly SortedDictionary<string, string> Closed = new(StringComparer.OrdinalIgnoreCase);
        private HashSet<string>? _ticked, _listed;
        /// <summary>The plugins with a tick of their own; one the game loads by itself has none to take away.</summary>
        public HashSet<string> Ticked => _ticked ??= Profile.Plugins().Where(p => p.Active).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        /// <summary>The plugins that have a line in plugins.txt, ticked or not.</summary>
        public HashSet<string> Listed => _listed ??= Profile.Plugins().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        public WontStartFinding Add(int check, string kind, string severity, string title, string what, string todo, string? layer = null, string? link = null)
        {
            var f = new WontStartFinding { Check = check, Kind = kind, Severity = severity, Title = title, What = what, Do = todo, Mod = layer != null && IsMod(layer) ? layer : null, Link = link };
            R.Findings.Add(f);
            return f;
        }

        /// <summary>Closes a check: what it found, or the line for "ok".</summary>
        public void Done(int check, string ok)
        {
            var mine = R.Findings.Where(f => f.Check == check).ToList();
            var state = mine.Count == 0 ? "ok" : mine.All(f => f.Severity == Unknown) ? Unknown : "found";
            R.Checks.Add(new(check, CheckNames[check - 1], state, mine.Count == 0 ? ok : Names(mine.Select(f => f.Title).ToList()) + "."));
        }

        public void Skip(int check, string why) => R.Checks.Add(new(check, CheckNames[check - 1], "not needed", why));

        /// <summary>One look into every place the game loads from, the lowest priority first: each folder is listed once, not
        /// once for each question (on a list of 4,200 mods that is most of the time this takes).</summary>
        public void Scan()
        {
            var places = Profile.EnabledModsLowToHigh().Select(m => (Layer: m, Dir: Path.Combine(Inst.ModsDir, m)))
                .Prepend((Layer: VirtualData.GameLayer, Dir: Inst.DataDir)).Append((Layer: VirtualData.OverwriteLayer, Dir: Inst.OverwriteDir)).ToList();
            var seen = new (List<string> Plugins, List<string> Skse, string? Root)[places.Count];
            Parallel.For(0, places.Count, TwoAtATime, i =>
            {
                var (plugins, skse) = (new List<string>(), new List<string>());
                string? root = null;
                var dir = new DirectoryInfo(places[i].Dir);
                try
                {
                    if (dir.Exists)
                        foreach (var x in dir.EnumerateFileSystemInfos())
                        {
                            if (x is FileInfo) { if (EspHeader.IsPlugin(x.FullName)) plugins.Add(x.FullName); }
                            else if (x.Name.Equals("Root", Oic)) root = x.FullName;
                            // Overwrite keeps its logs also when the mod is gone
                            else if (x.Name.Equals("NetScriptFramework", Oic) && places[i].Layer != VirtualData.OverwriteLayer)
                            {
                                // a mod with a plugin for it has the folder too
                                if (File.Exists(Path.Combine(x.FullName, "NetScriptFramework.config.txt"))) NetFramework = true;
                            }
                            else if (x.Name.Equals("SKSE", Oic) && Path.Combine(x.FullName, "Plugins") is var sub && Directory.Exists(sub)) skse.AddRange(Directory.EnumerateFiles(sub));
                        }
                }
                // one folder that does not open must not end the whole check
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lock (Closed) Closed[places[i].Layer] = e.Message; }
                seen[i] = (plugins, skse, root);
            });
            for (var i = 0; i < places.Count; i++)
            {
                var layer = places[i].Layer;
                foreach (var f in seen[i].Plugins) Plugins[Path.GetFileName(f)] = (layer, f);
                foreach (var f in seen[i].Skse)
                    if (f.EndsWith(".dll", Oic)) Dlls[Path.GetFileName(f)] = (layer, f);
                    else if (f.EndsWith(".bin", Oic) || f.EndsWith(".csv", Oic)) Libraries[Path.GetFileName(f)] = (layer, f);
                // the game's Data folder is no mod: a Root folder in it goes nowhere
                if (seen[i].Root is { } root && layer != VirtualData.GameLayer) Roots.Insert(0, root);
            }
        }
    }

    private static readonly ParallelOptions TwoAtATime = new() { MaxDegreeOfParallelism = 2 };

    private static bool IsMod(string layer) => layer != VirtualData.GameLayer && layer != VirtualData.OverwriteLayer;
    private static string LayerName(string layer) => layer == VirtualData.GameLayer ? "the game's Data folder" : layer == VirtualData.OverwriteLayer ? "MO2's Overwrite folder" : layer;
    private static string In(string layer) => IsMod(layer) ? $"the mod \"{layer}\"" : LayerName(layer);
    private static string Plural(int n, string one) => n == 1 ? $"1 {one}" : $"{n:N0} {one}s";
    private static string Names(IReadOnlyList<string> l, int max = 5) => string.Join(", ", l.Take(max)) + (l.Count > max ? $" and {l.Count - max:N0} more" : "");
    private static string Short(Version v) => $"{v.Major}.{v.Minor}.{v.Build}";
    private static string At(DateTime t) => t.ToString("yyyy-MM-dd HH:mm");

    // ---------------------------------------------------------------- 1 the game

    private static void Game(State s)
    {
        s.Scan();
        var seExe = Path.Combine(s.Inst.GamePath, "SkyrimSE.exe");
        var vrExe = Path.Combine(s.Inst.GamePath, "SkyrimVR.exe");
        s.Vr = !File.Exists(seExe) && File.Exists(vrExe);
        var exeName = s.Vr ? "SkyrimVR.exe" : "SkyrimSE.exe";
        var exe = s.Vr ? vrExe : seExe;
        if (!File.Exists(exe))
            s.Add(1, "game-exe", Stops, $"{exeName} is not there", $"Mod Organizer starts the game from {s.Inst.GamePath}, and that folder has no {exeName}.",
                "Check the game folder in Mod Organizer's settings. If it is right, let Steam or GOG verify the game's files.");
        else
        {
            string? version = null;
            try { version = FileVersion(exe); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (Version.TryParse(version, out var v) && v.Build >= 0) { s.Game = v; s.R.Game = version; }
            else s.Add(1, "game-version", Unknown, "The game's version", $"{exeName} is there, but Concord could not read its version. Without it Concord cannot tell which SKSE and Address Library fit.",
                $"Let Steam or GOG verify the game's files. A damaged {exeName} does not start.");
        }
        var masters = VirtualData.GameMasters(s.Inst);
        var gone = s.Closed.ContainsKey(VirtualData.GameLayer) ? [] : masters.Where(m => !s.Plugins.ContainsKey(m)).ToList();
        if (gone.Count > 0)
            s.Add(1, "game-files", Stops, $"{Names(gone)} {(gone.Count > 1 ? "are" : "is")} missing", $"The game does not start without its own master files. Concord looked in {s.Inst.DataDir} and in the mods that are on.",
                "Let Steam or GOG verify the game's files.");
        s.Done(1, $"{exeName} {s.R.Game} and the {(s.Vr ? "six" : "five")} master files are there.");
    }

    // ---------------------------------------------------------------- 2 SKSE

    private static void Skse(State s)
    {
        var prefix = s.Vr ? "sksevr" : "skse64";
        var loader = $"{prefix}_loader.exe";
        // Root Builder: the Root folder of a mod goes into the game folder when the game starts
        var roots = s.Roots.Prepend(s.Inst.GamePath).Where(Directory.Exists).ToList();
        var hasLoader = roots.Any(d => File.Exists(Path.Combine(d, loader)));
        var builds = roots.SelectMany(d => SkseFiles(s, d, prefix)).Select(f => (File: f, Build: BuildOf(f))).Where(x => x.Build != null).ToList();
        if (!hasLoader && builds.Count == 0)
        {
            if (s.Dlls.Count == 0) { s.Skip(2, "SKSE is not there, and no mod that is on brings an SKSE plugin."); return; }
            s.Add(2, "skse-missing", Stops, "SKSE is missing", $"Your mods bring {Plural(s.Dlls.Count, "SKSE plugin")}, but SKSE is not in the game folder, and not in the Root folder of a mod that is on. The SKSE entry in Mod Organizer has nothing to start.",
                $"Install {(s.Vr ? "SKSEVR" : "SKSE")} for {(s.Game != null ? $"game version {Short(s.Game)}" : "your game version")}.", link: SksePage);
            s.Done(2, "");
            return;
        }
        if (s.Game == null)
        {
            s.Add(2, "skse-version", Unknown, "Whether SKSE fits the game", "SKSE is there, but the game's version is not known, so Concord cannot tell if it is the right one.", "See the game's version above.", link: SksePage);
            s.Done(2, "");
            return;
        }
        var want = $"{prefix}_{s.Game.Major}_{s.Game.Minor}_{s.Game.Build}.dll";
        var right = builds.FirstOrDefault(b => Path.GetFileName(b.File).Equals(want, Oic)).File;
        if (right == null)
        {
            var has = builds.Select(b => b.Build!).Distinct().ToList();
            s.Add(2, "skse-version", Stops, "SKSE does not fit the game", $"Your game is {Short(s.Game)}. " +
                (has.Count > 0 ? $"The SKSE you have is for {string.Join(" and ", has)}." : $"SKSE's start program is there, but its file {want} is not.") + " SKSE does not start a game version it was not made for.",
                $"Install {(s.Vr ? "SKSEVR" : "SKSE")} for game version {Short(s.Game)}: the .exe and the .dll files.", link: SksePage);
        }
        else if (!hasLoader)
            s.Add(2, "skse-loader", Stops, $"{loader} is missing", $"SKSE's {want} is there, but the program that starts the game with it is not.",
                $"Copy {loader} from the {(s.Vr ? "SKSEVR" : "SKSE")} download for game version {Short(s.Game)} into the game folder. If your antivirus removed it, restore it there.", link: SksePage);
        else s.R.Skse = SkseVersion(right);
        s.Done(2, $"{want} and {loader} are there.");
    }

    private static string[] SkseFiles(State s, string dir, string prefix)
    {
        try { return Directory.GetFiles(dir, $"{prefix}_*.dll"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { s.Closed[dir] = e.Message; return []; }
    }

    /// <summary>"1.6.1170" of skse64_1_6_1170.dll; null for another file (skse64_steam_loader.dll).</summary>
    private static string? BuildOf(string file)
    {
        var p = Path.GetFileNameWithoutExtension(file).Split('_');
        return p.Length == 4 && p.Skip(1).All(x => x.Length > 0 && x.All(char.IsAsciiDigit)) ? string.Join('.', p.Skip(1)) : null;
    }

    /// <summary>SKSE's DLL carries 0.2.2.6 for SKSE 2.2.6.</summary>
    private static string? SkseVersion(string dll)
    {
        try { return FileVersion(dll)?.Split('.') is ["0", .. var rest] ? string.Join('.', rest) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ---------------------------------------------------------------- 3 Address Library

    private static void AddressLib(State s)
    {
        if (s.Dlls.Count == 0) { s.Skip(3, "No mod that is on brings an SKSE plugin."); return; }
        var page = s.Vr ? VrAddressPage : AddressPage;
        var label = s.Vr ? "VR Address Library for SKSEVR" : "Address Library for SKSE Plugins";
        if (s.Game == null)
        {
            s.Add(3, "address-library", Unknown, "Whether Address Library fits the game", "The game's version is not known, so Concord cannot tell which file of Address Library it needs.", "See the game's version above.", link: page);
            s.Done(3, "");
            return;
        }
        var name = AddressLibrary.FileName(s.R.Game!);
        if (s.Libraries.TryGetValue(name, out var at))
        {
            string? bad = null;
            try
            {
                var lib = AddressLibrary.Read(at.Path);
                if (!s.Vr && lib.Format != 0 && Version.TryParse(lib.Version, out var v) && Short(v) != Short(s.Game)) bad = $"its content is for {lib.Version}";
                else if (lib.Count == 0) bad = "it is empty";
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or EndOfStreamException) { bad = "it is damaged"; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                s.Add(3, "address-library", Unknown, "Whether Address Library fits the game", $"{name} is in {In(at.Layer)}, but it could not be read. {e.Message}", "Close the game and Mod Organizer, then check again.", at.Layer, page);
            }
            if (bad != null)
                s.Add(3, "address-library-damaged", Stops, "Address Library's file is no good", $"{name} is in {In(at.Layer)}, but {bad}. Most SKSE plugins need it and stop the game without it.",
                    $"Install {label} again, the file for game version {Short(s.Game)}.", at.Layer, page);
            s.Done(3, $"{name} is in {In(at.Layer)}.");
            return;
        }
        // from 1.6 on a plugin says in its version data that it needs the library; an older one says nothing
        var needs = s.Game >= new Version(1, 6) ? s.Dlls.FirstOrDefault(d => UsesAddressLibrary(d.Value.Path)) : default;
        var others = OtherLibraries(s);
        s.Add(3, "address-library", needs.Key != null ? Stops : May, others.Count > 0 ? "Address Library does not fit the game" : "Address Library is missing",
            (others.Count > 0 ? $"Your list has it for {Names(others)}, but your game is {Short(s.Game)}. " : $"No mod that is on has the file {name}. ") +
            (needs.Key != null ? $"{needs.Key}, in {In(needs.Value.Layer)}, says it needs that file. Without it such a plugin stops the game."
                : "Most SKSE plugins need that file and stop the game without it. Your SKSE plugins do not say whether they do."),
            $"Install {label}, the file for game version {Short(s.Game)}, and turn it on.", link: page);
        s.Done(3, "");
    }

    private static bool UsesAddressLibrary(string dll)
    {
        try { return SkseDll.Read(File.ReadAllBytes(dll)) is { } h && ((h.Independence & SkseDll.AddressLibraryPostAE) != 0 || (h.IndependenceEx & SkseDll.AddressLibraryV5) != 0); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static List<string> OtherLibraries(State s)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var f in s.Libraries.Keys)
            if (Path.GetFileNameWithoutExtension(f).Split('-') is { Length: 5 } p && p[0].ToLowerInvariant() is "version" or "versionlib")
                found.Add(string.Join('.', p.Skip(1).Take(3)));
        return [.. found];
    }

    // ---------------------------------------------------------------- 4 masters

    private static void Headers(State s)
    {
        s.Active = VirtualData.ActivePluginsInOrder(s.Profile, s.Plugins.ContainsKey).Where(s.Plugins.ContainsKey).ToList();
        // the game's own are in there already; VR has one more
        s.Active.AddRange(VirtualData.ImplicitPlugins(s.Inst).Append(s.Vr ? "SkyrimVR.esm" : "Skyrim.esm").Where(s.Plugins.ContainsKey).Except(s.Active, StringComparer.OrdinalIgnoreCase).ToList());
        foreach (var (layer, why) in s.Closed)
            s.Add(4, "folder-unread", Unknown, $"What is in {(IsMod(layer) ? layer : LayerName(layer))}", $"Windows did not open {(IsMod(layer) ? $"the folder of the mod \"{layer}\"" : LayerName(layer))}, so its plugins and SKSE plugins are missing in all checks here. {why}",
                "Look at that folder in Explorer: it may be a link to a place that is gone, or you may not have the rights to it.", layer);
        var read = new (EspHeader? Head, Exception? Error)[s.Active.Count];
        Parallel.For(0, read.Length, TwoAtATime, i =>
        {
            try { read[i].Head = EspHeader.Read(s.Plugins[s.Active[i]].Path); }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IOException or UnauthorizedAccessException) { read[i].Error = e; }
        });
        for (var i = 0; i < read.Length; i++)
        {
            var p = s.Active[i];
            var layer = s.Plugins[p].Layer;
            var e = read[i].Error;
            if (read[i].Head is { } head) s.Heads[p] = head;
            else if (e is InvalidDataException or ArgumentException or EndOfStreamException)
            {
                var ticked = s.Ticked.Contains(p);
                var f = s.Add(4, "plugin-damaged", May, $"{p} is damaged or empty", $"{(ticked ? "It is ticked" : "The game loads it by itself")}, and its file is in {In(layer)}, but it does not read as a plugin. The game can stop when it loads it.",
                    IsMod(layer) ? $"Install that mod again{(ticked ? ", or turn the plugin off" : "")}." : $"Let Steam or GOG verify the game's files, or install what brings it again{(ticked ? ", or turn the plugin off" : "")}.", layer);
                f.Plugins.Add(new(p, LayerName(layer)));
                if (ticked) f.Fixes.Add(new($"Turn {p} off", ["wontstart", "off", "--plugin", p]));
            }
            else
            {
                s.Add(4, "plugin-unread", Unknown, $"What {p} needs", $"Its file in {In(layer)} could not be read. {e?.Message}", "Close the game and other tools, then check again.", layer)
                    .Plugins.Add(new(p, LayerName(layer)));
            }
        }
    }

    private static void Masters(State s)
    {
        var active = s.Active.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var own = VirtualData.GameMasters(s.Inst);
        var need = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in s.Active.Where(s.Heads.ContainsKey))
            // the game's own are the first check's
            foreach (var m in s.Heads[p].Masters.Where(m => m.Length > 0 && !active.Contains(m) && !own.Contains(m, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase))
                (need.TryGetValue(m, out var l) ? l : need[m] = []).Add(p);
        var absent = need.Keys.Where(m => !s.Plugins.ContainsKey(m)).ToList();
        var off = InModsThatAreOff(s, absent);
        var pages = NexusNotes(s.In.CatalogDir, absent.Where(m => !off.ContainsKey(m)).ToList(), out var all);
        foreach (var (m, users) in need.OrderByDescending(x => x.Value.Count).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var first = users[0];
            var layer = s.Plugins[first].Layer;
            var who = $"{first}, in {In(layer)}," + (users.Count > 1 ? $" and {Plural(users.Count - 1, "other plugin")} need it." : " needs it.");
            WontStartFinding f;
            if (s.Plugins.TryGetValue(m, out var at))
            {
                f = s.Add(4, "master-unticked", Stops, $"{m} is not ticked", $"{who} You have it, in {In(at.Layer)}, but its tick is off.",
                    (s.Listed.Contains(m) ? $"Tick {m} in Mod Organizer's right pane" : $"The plugin list does not have it yet: start Mod Organizer, and tick {m} in its right pane") + ", or turn off what needs it.", layer);
                if (s.Listed.Contains(m)) f.Fixes.Add(new($"Tick {m}", ["mo2", "set", "--plugin", m, "--on"]));
            }
            else if (off.TryGetValue(m, out var mod))
            {
                f = s.Add(4, "master-mod-off", Stops, $"{m} is missing", $"{who} You have it, in the mod \"{mod}\", but that mod is off.", $"Turn on \"{mod}\", or turn off what needs it.", layer);
                f.Fixes.Add(new($"Turn on {mod}", ["mo2", "set", "--mod", mod, "--on", "--with-plugins"]));
            }
            else if (pages.TryGetValue(m, out var page))
                f = s.Add(4, "master-missing", Stops, $"{m} is missing", $"{who} It comes with \"{page.Name}\" on Nexus.", $"Install \"{page.Name}\", or turn off what needs it.", layer, $"https://www.nexusmods.com/skyrimspecialedition/mods/{page.Id}");
            else
                f = s.Add(4, "master-missing", Stops, $"{m} is missing", $"{who} None of your mods has it{(s.In.CatalogDir != null && all ? ", and the Nexus pages saved on this PC do not say which mod brings it" : "")}.",
                    "Look at the requirements on the Nexus page of the mod that needs it, or turn off what needs it.", layer);
            f.Plugins.AddRange(users.Select(u => new WontStartPlugin(u, LayerName(s.Plugins[u].Layer))));
            if (users.All(s.Ticked.Contains))
                f.Fixes.Add(new(users.Count == 1 ? $"Turn off {first} and what needs it" : $"Turn off the {users.Count:N0} plugins that need it", ["wontstart", "off", "--needs", m]));
        }
        s.Done(4, $"The {Plural(s.Active.Count, "plugin")} that load have all their masters.");
    }

    /// <summary>Which switched-off mod has a plugin. Only a mod in this profile's list has a line to turn on.</summary>
    private static Dictionary<string, string> InModsThatAreOff(State s, List<string> plugins)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (plugins.Count == 0) return map;
        foreach (var mod in s.Profile.ModList().Where(m => !m.Enabled && !m.Separator && !m.Unmanaged))
            foreach (var p in plugins)
                if (!map.ContainsKey(p) && File.Exists(Path.Combine(s.Inst.ModsDir, mod.Name, p))) map[p] = mod.Name;
        return map;
    }

    /// <summary>The Nexus page whose files list a plugin, from the pages saved on this PC (concord catalog). Nexus is not asked.</summary>
    /// <param name="all">every saved page was looked at (the time for it did not run out, and it could be read)</param>
    private static Dictionary<string, (int Id, string Name)> NexusNotes(string? dir, List<string> plugins, out bool all)
    {
        all = true;
        var map = new Dictionary<string, (int, string)>(StringComparer.OrdinalIgnoreCase);
        // opening the catalog makes its folder, so one that is not there is not opened
        if (plugins.Count == 0 || dir == null || !Directory.Exists(dir)) return map;
        var clock = Stopwatch.StartNew();
        try
        {
            using var catalog = new Steward.Catalog.NexusCatalog(new Steward.Catalog.NexusCatalogOptions { Dir = dir });
            foreach (var id in catalog.StoredPages())
            {
                if (map.Count == plugins.Count || clock.Elapsed > NotesTime) { all = map.Count == plugins.Count; break; }
                if (catalog.Peek(id) is not { } page) continue;
                var files = catalog.ContentsFor(page).Values.SelectMany(v => v.Entries).Select(e => e.Path[(e.Path.LastIndexOfAny(['/', '\\']) + 1)..]).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var p in plugins.Where(files.Contains)) map.TryAdd(p, (id, page.Name));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { all = false; }
        return map;
    }

    // ---------------------------------------------------------------- 5 slots, 6 newer plugins

    private static void Slots(State s)
    {
        int flagged = s.Heads.Count(x => x.Value.Light || x.Key.EndsWith(".esl", Oic));
        // VR does not know light plugins without Skyrim VR ESL Support: each one takes a full slot then
        var noLight = s.Vr && !s.Dlls.ContainsKey(VirtualData.VrLightDll);
        int light = noLight ? 0 : flagged, full = s.Heads.Count - light;
        void Over(string kind, int has, int limit, string todo)
        {
            if (has > limit)
                s.Add(5, $"too-many-{kind}", May, $"{Plural(has - limit, $"{kind} plugin")} too many", $"{has:N0} {kind} plugins are on, and the game has room for {limit:N0}. It can stop at the start, or run with broken mods.", todo, link: noLight ? VrEslPage : null);
        }
        if (noLight)
        {
            Over("full", full, EslSlots.FullLimit, $"Turn off plugins you can do without, or install Skyrim VR ESL Support: without it Skyrim VR counts light plugins as full ones{(flagged > 0 ? $", and you have {flagged:N0} of them" : "")}. Its author says that it needs a new game.");
            s.Done(5, $"{full:N0} of {EslSlots.FullLimit} plugins{(flagged > 0 ? $", with {flagged:N0} light ones that Skyrim VR counts as full without Skyrim VR ESL Support" : "")}.");
            return;
        }
        Over("full", full, EslSlots.FullLimit, "Turn off plugins you can do without. Some can be made light instead: the page Maintenance shows which ones, under Plugin slots. Read the note about saves there first.");
        Over("light", light, EslSlots.LightLimit, "Turn off light plugins you can do without.");
        s.Done(5, $"{full:N0} of {EslSlots.FullLimit} full plugins and {light:N0} of {EslSlots.LightLimit:N0} light ones.");
    }

    private static void NewerGame(State s)
    {
        // header 1.71 came with game 1.6.1130; an older SE reads it with Backported Extended ESL Support, VR with Skyrim VR ESL Support
        var newer = s.Active.Where(p => s.Heads.TryGetValue(p, out var h) && h.Version > 1.705f).ToList();
        if (newer.Count == 0) { s.Done(6, "None of your plugins has the newer plugin format."); return; }
        var have = $"{Names(newer)} {(newer.Count > 1 ? "have" : "has")} the plugin format of game version 1.6.1130 and later";
        var hasSupport = s.Vr ? s.Dlls.Keys.Any(d => d.StartsWith("skyrimvresl", Oic)) : s.Dlls.Keys.Any(d => d.StartsWith("BackportedESL", Oic));
        var supportName = s.Vr ? "Skyrim VR ESL Support" : "Backported Extended ESL Support";
        if (s.Game == null)
            s.Add(6, "newer-plugins", Unknown, "Whether your plugins fit the game", $"{have}, and the version of your game is not known.", "See the game's version above.");
        else if (s.Game < new Version(1, 6, 1130) && !hasSupport)
        {
            var f = s.Add(6, "newer-plugins", May, newer.Count == 1 ? $"{newer[0]} is made for a newer game version" : $"{newer.Count:N0} plugins are made for a newer game version", $"{have}. Your game is {Short(s.Game)}.",
                $"Install {supportName}, or get the file of the mod that is made for your game version.", newer.Count == 1 ? s.Plugins[newer[0]].Layer : null, s.Vr ? VrEslPage : BackportPage);
            f.Plugins.AddRange(newer.Select(p => new WontStartPlugin(p, LayerName(s.Plugins[p].Layer))));
            if (newer.Count == 1 && s.Ticked.Contains(newer[0])) f.Fixes.Add(new($"Turn off {newer[0]} and what needs it", ["wontstart", "off", "--plugin", newer[0]]));
        }
        s.Done(6, $"{Plural(newer.Count, "plugin")} in the newer format, and your game reads it{(s.Game < new Version(1, 6, 1130) ? $" with {supportName}" : "")}.");
    }

    // ---------------------------------------------------------------- 7 SKSE's log

    private static void SkseLog(State s)
    {
        if (s.Dlls.Count == 0) { s.Skip(7, "No mod that is on brings an SKSE plugin."); return; }
        var file = Path.Combine(s.In.MyGames, "SKSE", s.Vr ? "sksevr.log" : "skse64.log");
        GameLogs? log = null;
        string? why = null;
        try { log = File.Exists(file) ? GameLogs.ReadSkse(s.In.MyGames, s.Vr) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why = $"SKSE's log could not be read. {e.Message}"; }
        if (why == null && log == null) why = $"There is no SKSE log ({file}). SKSE writes it at every start, so it has not started the game yet, or it did not get that far.";
        else if (log is { SkseDlls.Count: 0 }) why = "SKSE's log names no plugin at all: SKSE stopped before it looked at them, or the log is cut off.";
        else if (log != null && OtherProfile(s, File.GetLastWriteTimeUtc(file)) is { } other) why = $"SKSE's log is from the profile \"{other}\", not from \"{s.Profile.Name}\".";
        else if (log != null && SkseDlls.OtherGame(file, s.Inst.GamePath, s.R.Game, s.R.Skse) is { } stranger) why = stranger + ".";
        if (why != null)
        {
            s.Add(7, "skse-log", Unknown, "Which SKSE plugins load", why, "Try to start the game once through Mod Organizer, then check again.");
            s.Done(7, "");
            return;
        }
        var written = File.GetLastWriteTime(file);
        var said = SkseDlls.ReadLog(file);
        foreach (var dll in log!.SkseIssues.Select(i => i.Dll).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // one that is off or gone by now does not matter any more
            if (!s.Dlls.TryGetValue(dll, out var at)) continue;
            // unpacking keeps the date the author's file had, so the day it came onto this PC counts too
            if (File.GetLastWriteTime(at.Path) > written || File.GetCreationTime(at.Path) > written)
            {
                s.Add(7, "skse-dll", Unknown, $"Whether {dll} loads now", $"It did not load at the start of {At(written)}, but its file in {In(at.Layer)} is newer than that.", "Start the game once, then check again.", at.Layer);
                continue;
            }
            var f = s.Add(7, "skse-dll", May, $"{dll} did not load", $"It is in {In(at.Layer)}. SKSE's log of {At(written)} " +
                (said.TryGetValue(dll, out var reason) ? $"says: {reason}." : "has no result for it, so SKSE may have stopped there."),
                (reason?.Contains("couldn't be loaded by Windows") == true ? "A file it needs may be missing. The mod's page says what it needs, for example the Visual C++ runtime. If that does not help, turn the mod off."
                    : "Get the file of that mod for your game version, or turn the mod off."), at.Layer);
            if (f.Mod != null) f.Fixes.Add(new($"Turn off {f.Mod}", ["mo2", "set", "--mod", f.Mod, "--off", "--with-plugins"]));
        }
        s.Done(7, $"SKSE's log of {At(written)} names none of your SKSE plugins as failed.");
    }

    /// <summary>The other profile the game ran with when a log was written; null = this one, or MO2's logs do not say.</summary>
    private static string? OtherProfile(State s, DateTime writtenUtc) =>
        Sessions.ProfileAt(s.Inst.Path, writtenUtc) is { } p && !p.Equals(s.Profile.Name, Oic) ? p : null;

    // ---------------------------------------------------------------- 8 the newest crash log

    private static void Crash(State s)
    {
        var good = LastGood(s);
        s.R.LastGood = good?.What;
        DateTime at;
        CrashLog c;
        try
        {
            var newest = NewestCrash(s);
            if (newest.File == null)
            {
                // with a crash logger no log means no crash it could write down; without one it means nothing
                var none = !s.Dlls.ContainsKey("CrashLogger.dll") && !s.Dlls.ContainsKey("Trainwreck.dll");
                if (none && (s.NetFramework || s.Dlls.ContainsKey("NetScriptFramework.Runtime.dll")) && LoggingCheck.NetFrameworkFor(s.R.Game))
                    s.Add(8, "other-crash-logger", Unknown, "Whether the game crashed", ".NET Script Framework writes the crash logs of this list, into its own folder. Concord does not read those.",
                        @"Look into NetScriptFramework\Crash (with Mod Organizer that is in Overwrite) and open the newest file there.");
                else if (none)
                    s.Add(8, "no-crash-logger", Unknown, "Whether the game crashed", "There is no crash log, and no crash logger is in your list, so a crash leaves nothing to read.",
                        "Install Crash Logger SSE AE VR. It writes down what crashed.", link: LoggingCheck.CrashLoggerPage);
                s.Done(8, "Your crash logger has written no crash log.");
                return;
            }
            at = newest.Time;
            if (good != null && at <= good.Value.When) { s.Done(8, $"The newest crash log ({At(at)}) is older than the last good start: {good.Value.What}."); return; }
            c = CrashLogs.Parse(newest.File);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            s.Add(8, "crash-log", Unknown, "The newest crash log", $"It could not be read. {e.Message}", "Open the Crashes page.");
            s.Done(8, "");
            return;
        }
        if (OtherProfile(s, at.ToUniversalTime()) is { } other)
        {
            s.Done(8, $"The newest crash log ({At(at)}) is from the profile \"{other}\".");
            return;
        }
        if (c.Uptime >= StartTime)
        {
            s.Done(8, $"The newest crash log ({At(at)}) is from a game that had run for {(int)c.Uptime.Value.TotalMinutes:N0} minutes, longer than a start takes on most lists. The Crashes page explains it.");
            return;
        }
        var module = c.Location.Contains('+') ? c.Location[..c.Location.LastIndexOf('+')] : null;
        var layer = module != null && !CrashLogs.IsGame(module) && !CrashLogs.IsSkse(module) && !CrashLogs.SystemModules.Contains(module) && !CrashLogs.Hosts.Contains(module) && s.Dlls.TryGetValue(module, out var w) ? w.Layer : null;
        // SKSE writes its log anew at every start
        var log = Path.Combine(s.In.MyGames, "SKSE", s.Vr ? "sksevr.log" : "skse64.log");
        var since = File.Exists(log) && File.GetLastWriteTime(log) > at.AddMinutes(1) && OtherProfile(s, File.GetLastWriteTimeUtc(log)) == null;
        s.Add(8, "crash-log", May, c.Uptime == null ? "The game crashed" : since ? "The game crashed at an earlier start" : "The game crashed at its last start",
            $"The crash log is from {At(at)}{(c.Uptime is { } up ? $", {(int)up.TotalSeconds} seconds after the start" : ". It does not say how long the game had run, so this may not have been at the start")}. " +
            (since ? "The game was started again since, and Concord does not know how that went. " : "") +
            (layer != null ? $"It names {module}, from {In(layer)}. " : module != null ? $"It names {module}, and that does not tell which mod did it. " : "It does not say where the game crashed. ") +
            (good != null ? $"The last good start before it: {good.Value.What}." : "Concord found no save and no good mark, so it does not know if the game ever ran with this list."),
            "Open the Crashes page. It explains the log.", layer);
        s.Done(8, "");
    }

    /// <summary>The newest crash log by the time in its name, or its file's when the name has none; File null = there is none.</summary>
    private static (string? File, DateTime Time) NewestCrash(State s) =>
        CrashLogs.Files(Path.Combine(s.In.MyGames, "SKSE")).Select(f => ((string?)f, Time: CrashLogs.NameTime(f) ?? File.GetLastWriteTime(f))).OrderBy(x => x.Time).LastOrDefault();

    /// <summary>The last time the game surely ran: its newest save, or the player's own good mark for this profile.</summary>
    private static (DateTime When, string What)? LastGood(State s)
    {
        (DateTime When, string What)? best = null;
        try
        {
            var saves = CoSave.SavesFolder(s.Profile, s.In.MyGames);
            if (Directory.Exists(saves) && new DirectoryInfo(saves).EnumerateFiles("*.ess").MaxBy(f => f.LastWriteTimeUtc) is { } f)
                best = (f.LastWriteTime, $"the game wrote a save on {At(f.LastWriteTime)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var mark = s.In.Marks.Where(m => m.Time <= s.In.Now && (m.Profile == null || m.Profile.Equals(s.Profile.Name, Oic))).MaxBy(m => m.Time);
        return mark != null && (best == null || mark.Time > best.Value.When) ? (mark.Time, $"you marked the game as good on {At(mark.Time)}") : best;
    }

    // ---------------------------------------------------------------- the answer

    private static void Finish(State s)
    {
        var r = s.R;
        r.Answer = r.Findings.FirstOrDefault(f => f.Severity != Unknown) is { } top
            ? top.Severity == Stops ? $"{top.Title}. This stops the start." : $"{top.Title}. This may stop it. Concord found nothing that stops the start for certain."
            : r.Unknown > 0 ? $"Concord found nothing that stops the start, but there {(r.Unknown == 1 ? "is 1 thing" : $"are {r.Unknown} things")} it could not check. It does not know the cause."
            : "Concord found nothing that stops the start. If the game still does not open, Concord does not know why: look at the logs.";
        void Log(string name, string? path)
        {
            if (path == null) return;
            var there = File.Exists(path);
            r.Logs.Add(new(name, path, there, there ? File.GetLastWriteTime(path).ToString("yyyy-MM-ddTHH:mm:ss") : null));
        }
        var skse = Path.Combine(s.In.MyGames, "SKSE");
        Log("SKSE: which SKSE plugins loaded", Path.Combine(skse, s.Vr ? "sksevr.log" : "skse64.log"));
        Log("SKSE's start program: whether it found the game", Path.Combine(skse, s.Vr ? "sksevr_loader.log" : "skse64_loader.log"));
        try { Log("The newest crash log", NewestCrash(s).File); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Log("Papyrus: the scripts, once the game is open", Path.Combine(s.In.MyGames, "Logs", "Script", "Papyrus.0.log"));
        Log("Mod Organizer's own log", Path.Combine(s.Inst.Path, "logs", "mo_interface.log"));
        r.NotChecked =
        [
            "What is inside your plugins (records, scripts), your meshes and textures, and the order of your plugins.",
            "The game's archives (.bsa). Steam or GOG can verify them.",
            "Graphics drivers, ENB, overlays, antivirus and Windows.",
            "Whether Steam runs and you are logged in.",
        ];
    }

    public static string Render(WontStartReport r)
    {
        var sb = new StringBuilder("# Skyrim won't start\n\n").AppendLine(r.Answer).AppendLine();
        if (r.Findings.Count > 0) sb.AppendLine("## What Concord found");
        foreach (var f in r.Findings)
        {
            sb.AppendLine($"- {f.Severity}: {f.Title}.{(f.Mod != null ? $" Mod: {f.Mod}." : "")} {f.What}").AppendLine($"  - What to do: {f.Do}{(f.Link != null ? " " + f.Link : "")}");
            if (f.Plugins.Count > 1) sb.AppendLine($"  - Plugins: {string.Join(", ", f.Plugins.Select(p => p.Plugin))}");
            foreach (var x in f.Fixes) sb.AppendLine($"  - {x.Label}: concord {Line(x.Command)}");
        }
        sb.AppendLine().AppendLine("## The checks");
        foreach (var c in r.Checks) sb.AppendLine($"{c.Number}. {c.Name}: {c.State}. {c.What}");
        sb.AppendLine().AppendLine("## Logs to look at");
        foreach (var l in r.Logs) sb.AppendLine($"- {l.Name}: {l.Path}{(l.There ? "" : " (not there)")}");
        sb.AppendLine().AppendLine("## What Concord did not check");
        foreach (var x in r.NotChecked) sb.AppendLine("- " + x);
        return sb.ToString();
    }

    /// <summary>A command as the player types it. A mod's name can hold any sign, and &amp; or ; would start a second command: everything but
    /// letters, digits and . _ - stands in quotes.</summary>
    public static string Line(IEnumerable<string> args) =>
        string.Join(' ', args.Select(a => a.Length > 0 && a.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-') ? a : $"\"{a}\""));
}
