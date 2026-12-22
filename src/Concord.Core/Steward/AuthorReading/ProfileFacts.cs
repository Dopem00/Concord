// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/SkySteward.Mo2/ProfileFacts.cs and the filename precedence map of src/SkySteward.Mo2/ProfilePlugins.cs at commit
// c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
// Changes from the original: re-based on Concord's own MO2 readers (Mo2.Instance for the folders, Mo2.Profile for
// modlist.txt / plugins.txt / loadorder.txt, Mo2.ModMeta for meta.ini; masters by SkySteward's own SkyWright header reader) instead of
// SkySteward's houseCARL-derived Mo2Instance / Mo2LoadOrder / Mo2ModMeta (not ported, Concord's rule); the game folder
// defaults to the instance's gamePath; the profile reader's own problems (a hand-edited line, a file not in UTF-8)
// are warnings and mark the facts incomplete. Same document, schema 1.

using System.Security.Cryptography;
using Concord.Core.Formats;
using Concord.Core.Mo2;

namespace Concord.Core.Steward.AuthorReading;

/// <summary>Profile facts, schema 1: the enabled mod folders of one MO2 profile with their Nexus ids, versions and
/// installed-file ids, the active plugins with file hashes, and the hashes and listings a later reader uses to tell
/// whether those inputs changed. Facts for a claim checker, never a reading: an unreadable profile is a refusal and an
/// unreadable part is a warning that marks the export incomplete, never an empty installed set.</summary>
public static class ProfileFacts
{
    public sealed record Mod(int? nexusId, string folder, string? version, IReadOnlyList<int> installedFileIds,
        IReadOnlyList<string> activePlugins, bool metadataKnown, string path);
    public sealed record Plugin(string name, string? path, string? sha256, IReadOnlyList<string>? masters);
    public sealed record Input(string path, string? sha256);
    public sealed record DirectoryInput(string path, IReadOnlyList<string> files);
    public sealed record DirectoryFilter(IReadOnlyList<string> names, IReadOnlyList<string> extensions);
    static readonly DirectoryFilter Filter = new(["meta.ini"], [".esp", ".esm", ".esl"]);
    public sealed record Facts(int schemaVersion, string instance, string profile, bool complete,
        IReadOnlyList<Mod> mods, IReadOnlyList<Plugin> activePlugins, IReadOnlyList<Input> inputs,
        IReadOnlyList<DirectoryInput> directories, DirectoryFilter directoryFilter, IReadOnlyList<string> warnings);

    /// <summary>game: the game folder (holding Data); null = the instance's gamePath from ModOrganizer.ini.</summary>
    public static Facts Read(string instance, string profile, string? game = null)
    {
        instance = Path.GetFullPath(instance);
        var inputs = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        void Remember(string path) { path = Path.GetFullPath(path); inputs.TryAdd(path, Hash(path)); }
        Remember(Path.Combine(instance, "ModOrganizer.ini"));
        Instance inst;
        try { inst = new Instance(instance); }
        catch (FileNotFoundException e) { throw new InvalidDataException(e.Message); }
        game ??= inst.GamePath;
        if (string.IsNullOrWhiteSpace(game))
            throw new InvalidDataException("the instance's ModOrganizer.ini names no gamePath; pass --game DIR");
        game = Path.GetFullPath(game);
        string profileDir = Path.GetFullPath(Path.Combine(inst.ProfilesDir, profile));
        if (!profileDir.StartsWith(Path.GetFullPath(inst.ProfilesDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("the named profile leaves the instance's profiles folder");
        foreach (string name in new[] { "modlist.txt", "plugins.txt", "loadorder.txt" })
        {
            string file = Path.Combine(profileDir, name);
            if (!File.Exists(file)) throw new InvalidDataException($"the profile has no {name}");
            Remember(file);
        }
        var prof = new Profile(inst, profile);
        // modlist.txt top = highest priority; separators and unmanaged entries (DLC, the game's own) hold no folder
        var list = prof.ModList().Where(m => !m.Separator && !m.Unmanaged).ToList();
        var enabled = list.Where(m => m.Enabled).Select(m => m.Name).ToList();
        var disabled = list.Where(m => !m.Enabled).Select(m => m.Name).ToList();
        var inactive = prof.Plugins().Where(p => !p.Active).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ordered = prof.LoadOrder();
        var warnings = new List<string>(prof.Problems);
        string dataDir = Path.Combine(game, "Data");
        var directories = enabled.Select(folder => Path.Combine(inst.ModsDir, folder))
            .Concat(new[] { dataDir, inst.OverwriteDir })
            .Select(path => new DirectoryInput(Path.GetFullPath(path), Names(path))).ToArray();
        var filenameMap = FilenameMap(enabled, disabled, inst.ModsDir, dataDir, inst.OverwriteDir);
        // in loadorder.txt and not unticked in plugins.txt: ticked, or a master the game loads on its own
        var loaded = ordered.Where(n => !inactive.Contains(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var plugins = new List<Plugin>();
        foreach (string name in ordered.Where(loaded.Contains))
        {
            filenameMap.TryGetValue(name, out var path);
            if (path is null) warnings.Add($"active plugin {name} has no readable file in this profile");
            else Remember(path);
            plugins.Add(new Plugin(name, path, path is null ? null : inputs[Path.GetFullPath(path)],
                path is null ? null : TryReadMasters(path)));
        }
        var mods = new List<Mod>();
        foreach (string folder in enabled)
        {
            string root = Path.Combine(inst.ModsDir, folder), metaFile = Path.Combine(root, "meta.ini");
            Remember(metaFile);
            ModMeta? meta = null;
            try { if (File.Exists(metaFile)) meta = ModMeta.Read(root); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (meta is null) warnings.Add($"metadata for enabled mod {folder} is unavailable");
            var active = directories.First(d => d.path.Equals(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase))
                .files.Where(loaded.Contains).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
            int? nexusId = int.TryParse(meta?.ModId, out var id) && id > 0 ? id : null;
            var fileIds = (meta?.FileIds ?? []).Select(f => int.TryParse(f, out var n) ? n : 0).Where(n => n > 0).ToArray();
            mods.Add(new Mod(nexusId, folder, meta?.Version, fileIds, active, meta is not null, Path.GetFullPath(root)));
        }
        // A changed source cannot be labelled a resolved profile snapshot.
        foreach (var (path, hash) in inputs)
            if (Hash(path) != hash) throw new IOException($"profile input {Path.GetFileName(path)} changed while it was being read");
        foreach (var directory in directories)
            if (!Names(directory.path).SequenceEqual(directory.files, StringComparer.Ordinal))
                throw new IOException("the profile's plugin files changed while they were being listed");
        return new Facts(1, instance, profile, warnings.Count == 0, mods, plugins,
            inputs.Select(kv => new Input(kv.Key, kv.Value)).ToArray(), directories, Filter, warnings);
    }

    /// <summary>Plugin filename to the file that name means: overwrite first, then enabled mod folders in modlist priority
    /// (top = highest, first seen wins), then game Data, and only then, below everything the game can actually see, the
    /// disabled mod folders (the one copy of a plugin no enabled folder and not Data provides). From SkySteward's
    /// ProfilePlugins.BuildFilenameMap (SkyWright).</summary>
    internal static Dictionary<string, string> FilenameMap(IEnumerable<string> enabledHighFirst, IEnumerable<string> disabled,
        string modsDir, string dataDir, string overwriteDir)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Layer(string dir)
        {
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return; }   // an unreadable folder contributes nothing
            foreach (var f in files)
                if (EspHeader.IsPlugin(f)) map.TryAdd(Path.GetFileName(f), f);                 // first seen wins == highest precedence
        }
        Layer(overwriteDir);
        foreach (var mod in enabledHighFirst) Layer(Path.Combine(modsDir, mod));
        Layer(dataDir);                             // the game's own copy beats any switched-off folder's
        foreach (var mod in disabled) Layer(Path.Combine(modsDir, mod));
        return map;
    }

    /// <summary>The plugin's declared masters, read straight off the TES4 header (MAST subrecords); SkySteward's
    /// ProfilePlugins.TryReadMasters (SkyWright), unchanged. Header-only, so hundreds of plugins cost milliseconds. Returns
    /// null when the file is not a readable plugin: an empty, truncated or damaged header (a subrecord running past the
    /// header, an empty master name) makes no claim, and the caller must not invent one. Concord's EspHeader is lenient
    /// there by design (it reads what it can), so it is not used for this.</summary>
    internal static IReadOnlyList<string>? TryReadMasters(string path)
    {
        try
        {
            using var f = File.OpenRead(path);
            Span<byte> hdr = stackalloc byte[24];
            if (f.Read(hdr) != 24 || hdr[0] != (byte)'T' || hdr[1] != (byte)'E' || hdr[2] != (byte)'S' || hdr[3] != (byte)'4')
                return null;
            int size = BitConverter.ToInt32(hdr.Slice(4, 4));
            if (size <= 0 || size > 1 << 24) return null;
            var body = new byte[size];
            if (f.Read(body, 0, size) != size) return null;

            var masters = new List<string>();
            int i = 0;
            while (i + 6 <= body.Length)
            {
                ushort len = BitConverter.ToUInt16(body, i + 4);
                if (i + 6 + len > body.Length) return null;
                if (body[i] == (byte)'M' && body[i + 1] == (byte)'A' && body[i + 2] == (byte)'S' && body[i + 3] == (byte)'T')
                {
                    int end = i + 6 + len;
                    int stop = end;
                    while (stop > i + 6 && body[stop - 1] == 0) stop--;          // trailing NUL
                    // Latin1, not GetEncoding(1252): code-page encodings need a provider registered
                    // on .NET Core, and the two differ only in 0x80-0x9F, absent from plugin names.
                    if (stop == i + 6) return null;
                    masters.Add(System.Text.Encoding.Latin1.GetString(body, i + 6, stop - (i + 6)));
                }
                i += 6 + len;
            }
            return i == body.Length ? masters : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static string? Hash(string path) => File.Exists(path)
        ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant() : null;

    static string[] Names(string path) => !Directory.Exists(path) ? [] : Directory.EnumerateFiles(path)
        .Where(p => Filter.names.Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
            || Filter.extensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
        .Select(p => Path.GetFileName(p)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
}
