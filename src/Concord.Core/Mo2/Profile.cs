namespace Concord.Core.Mo2;

/// <summary>One entry of modlist.txt. Priority 0 = lowest (loaded first, loses every conflict).</summary>
public sealed record ModEntry(string Name, bool Enabled, bool Unmanaged, bool Separator, int Priority);

/// <summary>One entry of plugins.txt.</summary>
public sealed record PluginEntry(string Name, bool Active);

/// <summary>One MO2 profile: modlist.txt (priority), plugins.txt (active plugins), loadorder.txt (order). Read-only.</summary>
public sealed class Profile
{
    public Instance Instance { get; }
    public string Name { get; }
    public string Path { get; }

    /// <summary>Mods the analysis treats as disabled although MO2 has them enabled (the workspace's ignore list, e.g. a
    /// mod still in development). Their files, archives and plugins are left out of everything.</summary>
    public IReadOnlySet<string> Ignored { get; }

    /// <summary>Mods the analysis treats as enabled at top priority although MO2 has them disabled ("what if I enable
    /// this"): checking a mod before it goes live. Nothing is written to the profile.</summary>
    public IReadOnlyList<string> Assumed { get; }

    public Profile(Instance inst, string name, IEnumerable<string>? ignored = null, IEnumerable<string>? assumed = null)
    {
        Instance = inst;
        Name = name;
        Path = System.IO.Path.Combine(inst.ProfilesDir, name);
        if (!Directory.Exists(Path))
        {
            var names = Directory.Exists(inst.ProfilesDir) ? inst.ProfileNames() : [];
            throw new DirectoryNotFoundException($"profile '{name}' is not in {inst.ProfilesDir}; profiles there: " +
                (names.Count > 0 ? string.Join(", ", names) : "none") + ". Pass --profile NAME.");
        }
        Ignored = new HashSet<string>(ignored ?? [], StringComparer.OrdinalIgnoreCase);
        Assumed = (assumed ?? []).Where(m => Directory.Exists(System.IO.Path.Combine(inst.ModsDir, m))).ToList();
    }

    /// <summary>What the profile's text files hold that MO2 would not (a hand edit, a script): duplicate or empty mod
    /// lines, a file not in UTF-8, plugins.txt lines that name no plugin. Filled as the files are read; the line is
    /// skipped or read the way MO2 shows it.</summary>
    public IReadOnlyCollection<string> Problems => problems;
    private readonly SortedSet<string> problems = new(StringComparer.Ordinal);

    // trimmed, without blank and comment lines; plugins.txt is in the code page of this Windows (as MO2 and the game keep
    // it), the other two in UTF-8: one that is not (a hand editor's ANSI) is read in the code page too
    private IEnumerable<(string Text, int Line)> Lines(string file)
    {
        var p = System.IO.Path.Combine(Path, file);
        if (!File.Exists(p)) return [];
        if (file == "plugins.txt")
            return Util.ListText.ReadLines(p).Select((l, i) => (Text: l.Trim(), Line: i + 1)).Where(l => l.Text.Length > 0 && !l.Text.StartsWith('#')).ToList();
        var bytes = Util.LiveFile.ReadAllBytes(p); // MO2 may rewrite it now: read with sharing
        string text;
        try { text = new System.Text.UTF8Encoding(false, true).GetString(bytes); }
        catch (System.Text.DecoderFallbackException)
        {
            lock (problems) problems.Add($"{file} is not UTF-8 (MO2 writes UTF-8): read in the code page of this Windows - check names with accents");
            text = Util.ListText.Ansi.GetString(bytes);
        }
        return text.TrimStart('﻿').Split('\n').Select((l, i) => (Text: l.Trim(), Line: i + 1))
            .Where(l => l.Text.Length > 0 && !l.Text.StartsWith('#')).ToList();
    }

    /// <summary>All modlist.txt entries, HIGHEST priority first (MO2's own file order). A name listed twice counts once
    /// (the first, as MO2 keeps it); a line with no name is skipped.</summary>
    public IReadOnlyList<ModEntry> ModList()
    {
        var raw = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (l, line) in Lines("modlist.txt"))
        {
            var name = l[1..].Trim();
            if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(['\\', '/']) >= 0)
            {
                lock (problems) problems.Add($"modlist.txt line {line} '{l}' names no mod folder - skipped");
                continue;
            }
            if (!seen.Add(name))
            {
                lock (problems) problems.Add($"modlist.txt: '{name}' listed twice (line {line}) - the first one counts");
                continue;
            }
            raw.Add(l[0] + name);
        }
        var n = raw.Count;
        return raw.Select((l, i) => new ModEntry(l[1..], l[0] == '+', l[0] == '*', l.EndsWith("_separator"), n - 1 - i))
            .ToList();
    }

    /// <summary>Enabled real mods (no separators, no unmanaged entries), LOWEST priority first: the layering order.</summary>
    public IReadOnlyList<string> EnabledModsLowToHigh()
    {
        var list = ModList().Where(m => m.Enabled && !m.Separator && !Ignored.Contains(m.Name)).Reverse().Select(m => m.Name).ToList();
        list.AddRange(Assumed.Where(a => !list.Contains(a, StringComparer.OrdinalIgnoreCase)));
        return list;
    }

    /// <summary>Ignored mods that MO2 has enabled (the ones actually being left out).</summary>
    public IReadOnlyList<string> IgnoredEnabled() =>
        ModList().Where(m => m.Enabled && !m.Separator && Ignored.Contains(m.Name)).Select(m => m.Name).ToList();

    /// <summary>Plugin files that only ignored mods provide (top level of their folders). Left out of the load order.</summary>
    public IReadOnlySet<string> IgnoredPlugins()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Ignored.Count == 0) return set;
        var others = EnabledModsLowToHigh().Select(m => System.IO.Path.Combine(Instance.ModsDir, m)).Append(Instance.DataDir).ToList();
        foreach (var mod in IgnoredEnabled())
        {
            var dir = System.IO.Path.Combine(Instance.ModsDir, mod);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var name = System.IO.Path.GetFileName(f);
                var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
                if (ext is ".esp" or ".esm" or ".esl" && !others.Any(o => File.Exists(System.IO.Path.Combine(o, name)))) set.Add(name);
            }
        }
        return set;
    }

    /// <summary>plugins.txt: a line that names no .esp / .esm / .esl is skipped (said in Problems).</summary>
    public IReadOnlyList<PluginEntry> Plugins()
    {
        var list = new List<PluginEntry>();
        foreach (var (l, line) in Lines("plugins.txt"))
        {
            var name = l.TrimStart('*').Trim();
            if (!IsPluginName(name))
            {
                lock (problems) problems.Add($"plugins.txt line {line} '{l}' is not a plugin name - skipped");
                continue;
            }
            list.Add(new PluginEntry(name, l.StartsWith('*')));
        }
        return list;
    }

    public IReadOnlyList<string> LoadOrder() => Lines("loadorder.txt").Select(l => l.Text).Where(IsPluginName).ToList();

    private static bool IsPluginName(string name) =>
        name.Length > 4 && System.IO.Path.GetExtension(name).ToLowerInvariant() is ".esp" or ".esm" or ".esl";
}
