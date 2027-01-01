using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Util;

namespace Concord.Core.Update;

/// <summary>One hand edit inside a mod's files that an update or reinstall of that mod silently undoes: the file, what was
/// changed, why, how to do it again, and the file's sha256 after the edit and as the mod ships it.</summary>
public sealed class RedoEdit
{
    public string Id { get; set; } = "";
    /// <summary>The MO2 mod folder the file is in.</summary>
    public string Mod { get; set; } = "";
    /// <summary>The file, relative to the mod folder (a full path for a file outside it); empty for an imported note
    /// that names no file.</summary>
    public string File { get; set; } = "";
    /// <summary>What was changed: key / value, record, bytes.</summary>
    public string Change { get; set; } = "";
    public string? Why { get; set; }
    /// <summary>How to do it again after an update.</summary>
    public string? How { get; set; }
    /// <summary>The file's sha256 after the edit (lowercase hex).</summary>
    public string? Sha256 { get; set; }
    /// <summary>The stock file's sha256: the file as the mod ships it.</summary>
    public string? StockSha256 { get; set; }
    public string Added { get; set; } = "";
    /// <summary>add | import: FILE (an imported row's sha256 is the file as found at the import, not proven edited).</summary>
    public string Source { get; set; } = "add";
    /// <summary>The values the edit set, exactly (redo add --set, or a change text of one KEY = VALUE once redo apply wrote
    /// it): what 'redo apply' writes again. Null: the change is free text.</summary>
    public List<RedoSet>? Sets { get; set; }
    /// <summary>A plugin edit redone by 'redo apply': the patch plugin holding the values (full path) and its sha256.</summary>
    public string? Patch { get; set; }
    public string? PatchSha256 { get; set; }
    /// <summary>The day 'redo apply' last wrote it again.</summary>
    public string? Redone { get; set; }
}

public sealed class RedoFile
{
    public string Format { get; set; } = "concord-redo/1";
    public List<RedoEdit> Edits { get; set; } = [];
}

/// <summary>An edit's state now. applied: the file still has the edit's sha256 | lost: it equals the stock file again (an
/// update or reinstall undid it) | gone: the file or its mod folder is not there | changed: it is neither (updated and
/// edited again, or edited differently) | unhashed: no sha256 recorded (an imported note), check it by hand.</summary>
public sealed record RedoState(RedoEdit Edit, string State, string? Now, string Path);

/// <summary>`concord redo`: the hand edits made inside other authors' mods, kept per workspace (decisions\redo.json), and
/// whether each one is still in place. `update status` and `updates plan` read the store on their own. The old markdown
/// form (REDO_AFTER_UPDATE.md, "## &lt;MO2 folder&gt;" sections) comes in through Import.</summary>
public static class RedoRecords
{
    public static readonly string[] States = ["applied", "lost", "gone", "changed", "unhashed"];

    public static string FileFor(string decisionsDir) => System.IO.Path.Combine(decisionsDir, "redo.json");

    public static RedoFile Load(string file) => Json.Read<RedoFile>(file) ?? new RedoFile();

    public static void Save(string file, RedoFile data)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        Json.Write(file, data);
    }

    public static string? Sha256(string path)
    {
        if (!System.IO.File.Exists(path) || SkyrimNet.SnFiles.ClosedFile(path)) return null;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>The edit's file on disk: relative to the mod folder, or the full path as given.</summary>
    public static string PathOf(RedoEdit e, string modsDir) =>
        System.IO.Path.IsPathRooted(e.File) ? e.File : System.IO.Path.Combine(modsDir, e.Mod, e.File.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public static string NextId(RedoFile data)
    {
        var max = data.Edits.Select(e => Regex.Match(e.Id, @"^r(\d+)$")).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
        return $"r{max + 1}";
    }

    public static RedoState Check(RedoEdit e, string modsDir)
    {
        var path = PathOf(e, modsDir);
        if (e.File.Length == 0) return new RedoState(e, "unhashed", null, path);
        var now = Sha256(path);
        if (now == null) return new RedoState(e, "gone", null, path);
        if (e.Sha256 == null) return new RedoState(e, "unhashed", now, path);
        // a plugin edit redone by a patch plugin: applied while that patch is there as written
        if (now == e.Sha256 && e.Patch != null) return new RedoState(e, RedoRecords.Sha256(e.Patch) is { } p && p == e.PatchSha256 ? "applied" : "lost", now, path);
        if (now == e.Sha256) return new RedoState(e, "applied", now, path);
        if (e.StockSha256 != null && now == e.StockSha256) return new RedoState(e, "lost", now, path);
        return new RedoState(e, "changed", now, path);
    }

    /// <summary>Every edit, or those of the named mods / ids, with its state.</summary>
    public static List<RedoState> CheckAll(RedoFile data, string modsDir, IReadOnlyCollection<string>? only = null) =>
        data.Edits.Where(e => only == null || only.Count == 0 || only.Any(o => o.Equals(e.Mod, StringComparison.OrdinalIgnoreCase) || o.Equals(e.Id, StringComparison.OrdinalIgnoreCase)))
            .Select(e => Check(e, modsDir)).ToList();

    /// <summary>A state needing work: the edit has to be done again or looked at.</summary>
    public static bool Owed(RedoState s) => s.State is "lost" or "gone" or "changed";

    public static string What(RedoState s) => s.State switch
    {
        "applied" => "still applied",
        "lost" => s.Edit.Patch != null && s.Now == s.Edit.Sha256 ? "LOST - its redo patch plugin is gone or changed: redo it ('concord redo apply')"
            : "LOST - the file equals the stock file again: redo it ('concord redo apply' writes it when its change is KEY = VALUE)",
        "gone" => "GONE - the file is not there (renamed, moved or the mod removed)",
        "changed" => s.Edit.StockSha256 == null
            ? "CHANGED - not the edited file any more (no stock sha256 recorded, so an update and a new edit look alike): look at it"
            : "CHANGED - neither the edited nor the stock file (a new version, or edited differently): look at it, redo on the new file",
        _ => s.Edit.File.Length == 0 ? "no file recorded (an imported note): check by hand" : "no sha256 recorded: check by hand",
    };

    public static string Summary(List<RedoState> states) =>
        states.Count == 0 ? "redo: no hand edits recorded ('concord redo add' records one, 'redo import FILE' reads REDO_AFTER_UPDATE.md)"
            : $"redo: {states.Count} hand edit(s) - " + string.Join(", ", States.Select(s => (s, n: states.Count(x => x.State == s))).Where(x => x.n > 0).Select(x => $"{x.n} {x.s}"));

    public static string Line(RedoState s) => $"{s.Edit.Id} [{s.State}] {s.Edit.Mod}: {(s.Edit.File.Length > 0 ? s.Edit.File : "(no file)")} - {Cut(Secrets.Hide(s.Edit.Change), 90)}";

    public static string Show(RedoState s)
    {
        var e = s.Edit;
        var sb = new StringBuilder($"{e.Id}  {e.Mod}\n");
        sb.AppendLine($"  file:    {(e.File.Length > 0 ? e.File : "(none recorded)")}");
        sb.AppendLine($"  change:  {Secrets.Hide(e.Change)}");
        if (e.Why != null) sb.AppendLine($"  why:     {Secrets.Hide(e.Why)}");
        if (e.Sets is { Count: > 0 }) sb.AppendLine($"  sets:    {string.Join("; ", e.Sets.Select(x => (x.Kind == "key" ? "" : x.Kind.ToUpperInvariant() + " ") + x.Key + " = " + (Secrets.Is(x.Key, x.Value) ? Secrets.Mask : x.Value)))}");
        if (e.Patch != null) sb.AppendLine($"  patch:   {e.Patch} (redone {e.Redone})");
        else if (e.Redone != null) sb.AppendLine($"  redone:  {e.Redone} (concord redo apply)");
        if (e.How != null) sb.AppendLine($"  redo:    {Secrets.Hide(e.How)}");
        sb.AppendLine($"  sha256:  edited {e.Sha256 ?? "-"}, stock {e.StockSha256 ?? "-"}, now {s.Now ?? "-"}");
        sb.AppendLine($"  state:   {What(s)}");
        sb.AppendLine($"  added:   {e.Added} ({e.Source})");
        return sb.ToString();
    }

    /// <param name="level">The heading level of the page's title (2 inside the update report).</param>
    public static string Render(List<RedoState> states, string storeFile, int level = 1)
    {
        var sb = new StringBuilder(new string('#', level) + " Hand edits to redo after an update\n\n").AppendLine(Summary(states)).AppendLine();
        sb.AppendLine($"Store: {storeFile}").AppendLine();
        foreach (var g in states.OrderBy(s => Owed(s) ? 0 : s.State == "unhashed" ? 1 : 2).ThenBy(s => s.Edit.Mod, StringComparer.OrdinalIgnoreCase).GroupBy(s => s.Edit.Mod))
        {
            sb.AppendLine($"{new string('#', level + 1)} {g.Key}").AppendLine();
            foreach (var s in g) sb.AppendLine("```").Append(Show(s)).AppendLine("```");
        }
        return sb.ToString();
    }

    /// <summary>The store as redo sections for the update plan (UpdatePlan.RedoFor reads them by MO2 folder name), merged
    /// into the sections a REDO_AFTER_UPDATE.md gave.</summary>
    public static void MergeInto(Dictionary<string, List<(string Title, string Text)>> sections, List<RedoState> states)
    {
        foreach (var s in states)
        {
            var e = s.Edit;
            if (!sections.TryGetValue(e.Mod, out var l)) sections[e.Mod] = l = [];
            l.Add(($"record {e.Id}: {(e.File.Length > 0 ? e.File : "(no file)")} [{s.State}]",
                $"{e.Change}{(e.Why != null ? $" Why: {e.Why}" : "")}{(e.How != null ? $" Redo: {e.How}" : "")}"));
        }
    }

    // a path in backticks or bare, with a file extension: `SKSE/Plugins/Foo.ini`, Data\Foo.json
    private static readonly Regex PathLike = new(@"`([^`\r\n]+\.[A-Za-z0-9]{1,5})`|(?<![\w/\\.])((?:[\w .()+-]+[/\\])+[\w .()+-]+\.[A-Za-z0-9]{1,5})(?![\w/\\])");

    /// <summary>REDO_AFTER_UPDATE.md -> edits: one per "## &lt;MO2 folder&gt;" section whose folder exists in modsDir (other
    /// sections - standing rules, topics, mods not installed - are returned as skipped). When exactly one path the section
    /// names is a file in that mod folder, it becomes the edit's file, hashed as found now (Source says so). A section
    /// already imported (same mod and text) is not added twice.</summary>
    public static (List<RedoEdit> Added, List<string> Skipped) Import(RedoFile data, string markdown, string modsDir)
    {
        var added = new List<RedoEdit>();
        var skipped = new List<string>();
        var sections = UpdatePlan.RedoSections(markdown);
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        foreach (var (key, list) in sections)
        {
            var folder = Directory.Exists(System.IO.Path.Combine(modsDir, key)) ? key : null;
            if (folder == null) { skipped.Add(key); continue; }
            foreach (var (title, text) in list)
            {
                var change = Cut(Regex.Replace(Secrets.Hide(text), @"\s+", " ").Trim(), 300);
                if (change.Length == 0) change = title;
                if (data.Edits.Any(e => e.Mod.Equals(folder, StringComparison.OrdinalIgnoreCase) && (e.Change == change || Secrets.Hide(e.Change) == change))) continue;
                var files = PathLike.Matches(text).Select(m => (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim())
                    .Select(p => p.Replace('\\', '/').TrimStart('/'))
                    .Select(p => p.StartsWith("Data/", StringComparison.OrdinalIgnoreCase) ? p[5..] : p)
                    .Where(p => !System.IO.Path.IsPathRooted(p) && System.IO.File.Exists(System.IO.Path.Combine(modsDir, folder, p)))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var e = new RedoEdit
                {
                    Id = NextId(data), Mod = folder, Change = change, How = Cut(text.Trim(), 2000), Added = today,
                    Source = $"import: {System.IO.Path.GetFileName(markdown)} ({title})",
                };
                if (files.Count == 1)
                {
                    e.File = files[0];
                    e.Sha256 = Sha256(PathOf(e, modsDir));
                    e.Source += "; sha256 = the file as found at the import";
                }
                data.Edits.Add(e);
                added.Add(e);
            }
        }
        return (added, skipped);
    }

    private static string Cut(string s, int max) => s.Length > max ? s[..max] + "..." : s;
}
