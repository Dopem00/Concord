// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/pagetext/Program.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
// Changes from the original: a library call (Prepare / FactsOnly) behind concord author prepare | facts instead of its
// own exe; the catalogue is Concord's per-user Nexus catalogue (named by the caller, never written); --out may sit in
// the Concord workspace inside the instance folder, but never inside the catalogue, the game folder or the instance's
// mods / profiles / overwrite / downloads folders; profile facts are read before anything is written (a refused profile
// leaves no folder) and --game is optional; messages name Concord's options. Same pages.json, schema 1.

using System.Globalization;
using System.Text;
using System.Text.Json;
using Concord.Core.Mo2;

namespace Concord.Core.Steward.AuthorReading;

/// <summary>Whole saved page text and numbered passages, without interpretation or network access. A catalogue is read
/// only when the caller names it; a profile is optional and supplies facts, never a reading.</summary>
public static class PageText
{
    /// <summary>What to prepare. Pages: id -> saved archive file (the target may be given bare as BarePage).
    /// Instance + Profile (+ Game, else the instance's gamePath) add profile-facts.json.</summary>
    public sealed class Request
    {
        public int? Target { get; set; }
        public List<int> Neighbours { get; } = [];
        public Dictionary<int, string> Pages { get; } = [];
        public List<string> BarePages { get; } = [];
        public string? Catalog { get; set; }
        public string? Instance { get; set; }
        public string? Profile { get; set; }
        public string? Game { get; set; }
        public bool FactsOnly { get; set; }
        public string Output { get; set; } = Path.GetFullPath("pagetext-out");
    }

    /// <summary>Exit 0 = every requested page prepared; 2 = refused (Error says why; pages.json is still written when
    /// the refusal is an unavailable page, so the gap is on record).</summary>
    public sealed record Result(int Exit, string Message);

    /// <summary>A page id from a number or its page URL.</summary>
    public static int Id(string value)
    {
        string number = value.TrimEnd('/').Split('/').Last();
        if (int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0) return id;
        throw new ArgumentException("a page id must be a positive Nexus mod id or its page URL");
    }

    /// <summary>--page [ID=]FILE: an id-qualified file for any requested page, a bare one for the target only.</summary>
    public static void AddPage(Request r, string value)
    {
        int equals = value.IndexOf('=');
        if (equals > 0 && int.TryParse(value[..equals], out int pageId))
        {
            if (pageId <= 0 || !r.Pages.TryAdd(pageId, value[(equals + 1)..])) throw new ArgumentException("each --page must name one positive page id once");
        }
        else r.BarePages.Add(value);
    }

    public static Result Prepare(Request r)
    {
        try
        {
            return Run(r);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
        {
            return new Result(2, $"REFUSED: page text could not be prepared ({OneLine(ex.Message)}); check the named saved pages and explicit profile folders, then retry.");
        }
    }

    static Result Run(Request r)
    {
        int? target = r.Target;
        bool factsOnly = r.FactsOnly;
        var pages = new Dictionary<int, string>(r.Pages);
        var neighbours = r.Neighbours;
        string? catalog = r.Catalog is null ? null : Path.GetFullPath(r.Catalog);
        string? instance = r.Instance is null ? null : Path.GetFullPath(r.Instance);
        string? profile = r.Profile, game = r.Game is null ? null : Path.GetFullPath(r.Game);
        string output = Path.GetFullPath(r.Output);
        if (factsOnly && (target.HasValue || neighbours.Count + pages.Count + r.BarePages.Count != 0 || catalog != null))
            throw new ArgumentException("facts take the profile folders and --out alone");
        if (!factsOnly && target is null) throw new ArgumentException("--mod must name the page to prepare");
        if (r.BarePages.Count > 1 || (r.BarePages.Count == 1 && !pages.TryAdd(target!.Value, r.BarePages[0])))
            throw new ArgumentException("a bare --page names only the target page; use ID=FILE for neighbours");
        if ((instance is null) != (profile is null) || (game is not null && instance is null))
            throw new ArgumentException("profile facts need --instance and --profile together (--game optional)");
        if (factsOnly && instance is null) throw new ArgumentException("facts need --instance and --profile");
        var requested = factsOnly ? [] : new[] { target!.Value }.Concat(neighbours).Distinct().ToArray();
        if (pages.Keys.Any(id => !requested.Contains(id))) throw new ArgumentException("a supplied page is neither --mod nor a named --with neighbour");
        foreach (string root in ReadOnlyRoots(catalog, instance, game))
            if (output.Equals(root, StringComparison.OrdinalIgnoreCase)
                || output.StartsWith(root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("--out must be outside the read-only catalogue, game folder and the instance's mods, profiles, overwrite and downloads");
        if (instance is not null && output.Equals(instance.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("--out must not be the instance folder itself");
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new ArgumentException("--out is not empty; choose a new evidence folder");
        if (File.Exists(output)) throw new ArgumentException("--out is a file; choose a new evidence folder");
        // facts first: a refused profile writes nothing at all
        ProfileFacts.Facts? facts = instance is null ? null : ProfileFacts.Read(instance, profile!, game);
        Directory.CreateDirectory(output);
        var json = new JsonSerializerOptions { WriteIndented = true };
        var pageDocs = new List<object>();
        int available = 0;
        foreach (int id in requested)
        {
            try
            {
                RawPageArchive raw = pages.TryGetValue(id, out string? path) ? RawPageArchive.Read(id, path)
                    : catalog is not null ? RawPageArchive.FromCatalog(id, catalog)
                    : throw new InvalidDataException($"no saved page was supplied for {id}");
                var mod = raw.Data.GetProperty("mod");
                string text = PageWords.Clean(mod.GetProperty("description").GetString()!);
                string textName = $"description-{id}.txt";
                File.WriteAllText(Path.Combine(output, textName), text, new UTF8Encoding(false));
                pageDocs.Add(new { pageId = id, status = "available", name = mod.GetProperty("name").GetString(),
                    url = $"https://www.nexusmods.com/skyrimspecialedition/mods/{id}", readDate = raw.ReadDate, readAt = raw.ReadAt,
                    source = new { kind = pages.ContainsKey(id) ? "saved-archive" : "named-catalogue", path = raw.SourcePath,
                        catalog = pages.ContainsKey(id) ? null : catalog, sha256 = raw.Sha256 },
                    text, textFile = textName, textSha256 = PageWords.Hash(text), spanUnit = "unicode-code-points",
                    passages = PageWords.Passages(text),
                    requirements = mod.GetProperty("modRequirements").GetProperty("nexusRequirements").GetProperty("nodes").Clone() });
                available++;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {
                pageDocs.Add(new { pageId = id, status = "unavailable", reason = OneLine(ex.Message) });
            }
        }
        string? factsName = null;
        if (facts is not null)
        {
            factsName = "profile-facts.json";
            File.WriteAllText(Path.Combine(output, factsName), JsonSerializer.Serialize(facts, json), new UTF8Encoding(false));
            if (factsOnly) return new Result(0, $"Prepared profile facts in {output}.");
        }
        File.WriteAllText(Path.Combine(output, "pages.json"), JsonSerializer.Serialize(new {
            schemaVersion = 1, producer = "pagetext", targetPageId = target, pages = pageDocs,
            profileFacts = factsName, readingStatus = "not-read", note = "Page text is prepared; no model reading has been supplied."
        }, json), new UTF8Encoding(false));
        if (available != requested.Length)
            return new Result(2, "REFUSED: one or more saved pages are unavailable (see pages.json); supply the named full archives (or hold them with concord catalog add ID) and retry.");
        return new Result(0, $"Prepared {available} whole page(s) in {output}; a model reading is still required.");
    }

    /// <summary>Folders the evidence must stay out of: the catalogue, the game, and the instance's own folders. The instance
    /// root itself is not one: Concord's workspace lives there (Concord\PROFILE).</summary>
    static IEnumerable<string> ReadOnlyRoots(string? catalog, string? instance, string? game)
    {
        if (catalog is not null) yield return catalog;
        if (game is not null) yield return game;
        if (instance is null) yield break;
        Instance? inst = null;
        try { inst = new Instance(instance); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (inst is null)
        {
            foreach (var d in new[] { "mods", "profiles", "overwrite", "downloads" }) yield return Path.Combine(instance, d);
            yield break;
        }
        if (game is null && !string.IsNullOrWhiteSpace(inst.GamePath)) yield return Path.GetFullPath(inst.GamePath);
        foreach (var d in new[] { inst.ModsDir, inst.ProfilesDir, inst.OverwriteDir, inst.DownloadsDir }) yield return d;
    }

    static string OneLine(string text) => text.Replace('\r', ' ').Replace('\n', ' ');
}
