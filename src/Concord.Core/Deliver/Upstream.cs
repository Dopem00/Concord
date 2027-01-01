using System.Security.Cryptography;
using System.Text;
using Concord.Core.Update;
using Concord.Core.Util;

namespace Concord.Core.Deliver;

/// <summary>A finding in another author's mod, tracked from "found" to "sent" and "answered".</summary>
public sealed class UpstreamRow
{
    public string Id { get; set; } = "";
    public string Mod { get; set; } = "";
    public string? NexusId { get; set; }
    public string? Url { get; set; }
    public string? Author { get; set; }
    public string Finding { get; set; } = "";
    /// <summary>The author's version the finding was made on, and when.</summary>
    public string? FoundIn { get; set; }
    public string? FoundOn { get; set; }
    /// <summary>The last check against the author's current version: the version read, when, and the answer
    /// (yes = still there | no = fixed upstream | unknown).</summary>
    public string? CheckedVersion { get; set; }
    public string? CheckedOn { get; set; }
    public string StillPresent { get; set; } = "unknown";
    /// <summary>The page's permission text (short), when it was read and from where (page, Wayback, licence file).</summary>
    public string? Permission { get; set; }
    public string? PermissionRead { get; set; }
    public string? PermissionSource { get; set; }
    /// <summary>Upstream.Decisions: RELEASE | ASK-FIRST (release only after the author's yes) | HOLD-RELEASE | REPORT |
    /// NO ACTION | QUESTION (the lane's decision; the user's call stays theirs).</summary>
    public string Decision { get; set; } = "REPORT";
    public string? Package { get; set; }
    public string? PackageSha256 { get; set; }
    public string? Draft { get; set; }
    /// <summary>draft | ready | sent | answered | closed | do-not-send.</summary>
    public string Sent { get; set; } = "draft";
    public string? SentOn { get; set; }
    public string? Answer { get; set; }
    public List<string> Notes { get; set; } = [];
}

public sealed class UpstreamFile
{
    public string Format { get; set; } = "concord-upstream/1";
    public List<UpstreamRow> Rows { get; set; } = [];
}

/// <summary>A row's state worked out by code: what is owed next.</summary>
public sealed record UpstreamFlag(string Id, string Flag, string What);

/// <summary>`concord upstream`: the tracker for findings in other mods (decisions\upstream.json in the workspace). Code
/// works out what each row owes: the author's page moved past the version the finding was checked on (re-check), the
/// permission was never read or is older than the page, the package on disk no longer has its recorded sha256, a draft
/// file is missing, a ready row not sent. `check` asks Nexus (keyless) for each row's current page version.</summary>
public static class Upstream
{
    public static readonly string[] SentStates = ["draft", "ready", "sent", "answered", "closed", "do-not-send"];
    /// <summary>The decisions a row may hold (decision= refuses any other text).</summary>
    public static readonly string[] Decisions = ["RELEASE", "ASK-FIRST", "HOLD-RELEASE", "REPORT", "NO ACTION", "QUESTION"];
    public static readonly string[] Fields =
        ["mod", "nexus", "url", "author", "finding", "found-in", "found-on", "checked-version", "checked-on", "present", "permission",
         "permission-read", "permission-source", "decision", "package", "package-sha256", "draft", "sent", "sent-on", "answer", "note"];

    public static string FileFor(string decisionsDir) => Path.Combine(decisionsDir, "upstream.json");

    public static UpstreamFile Load(string file) => Json.Read<UpstreamFile>(file) ?? new UpstreamFile();

    /// <summary>Rows from another tracker file (a seed): new ids added, known ids updated field by field where the seed has a
    /// value and the row has none (the tracker's own answers win). Returns (added, filled).</summary>
    public static (int Added, int Filled) Import(UpstreamFile into, UpstreamFile from)
    {
        int added = 0, filled = 0;
        foreach (var r in from.Rows)
        {
            var have = into.Rows.FirstOrDefault(x => x.Id.Equals(r.Id, StringComparison.OrdinalIgnoreCase));
            if (have == null) { into.Rows.Add(r); added++; continue; }
            foreach (var p in typeof(UpstreamRow).GetProperties().Where(p => p.PropertyType == typeof(string) && p.CanWrite))
            {
                var mine = (string?)p.GetValue(have);
                var theirs = (string?)p.GetValue(r);
                if (string.IsNullOrEmpty(mine) && !string.IsNullOrEmpty(theirs)) { p.SetValue(have, theirs); filled++; }
            }
            foreach (var n in r.Notes.Where(n => !have.Notes.Contains(n))) { have.Notes.Add(n); filled++; }
        }
        return (added, filled);
    }

    /// <summary>One field set from the command line (KEY=VALUE). An unknown key or state is an error message.</summary>
    public static string? Set(UpstreamRow row, string key, string value)
    {
        switch (key.ToLowerInvariant())
        {
            case "mod": row.Mod = value; break;
            case "nexus": row.NexusId = value; break;
            case "url": row.Url = value; break;
            case "author": row.Author = value; break;
            case "finding": row.Finding = value; break;
            case "found-in": row.FoundIn = value; break;
            case "found-on": row.FoundOn = value; break;
            case "checked-version": row.CheckedVersion = value; break;
            case "checked-on": row.CheckedOn = value; break;
            case "present":
                if (value is not ("yes" or "no" or "unknown")) return "present= yes | no | unknown";
                row.StillPresent = value; break;
            case "permission": row.Permission = value; break;
            case "permission-read": row.PermissionRead = value; break;
            case "permission-source": row.PermissionSource = value; break;
            case "decision":
                var d = Decisions.FirstOrDefault(x => x.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
                if (d == null) return "decision= " + string.Join(" | ", Decisions);
                row.Decision = d; break;
            case "package": row.Package = value; break;
            case "package-sha256": row.PackageSha256 = value.ToLowerInvariant(); break;
            case "draft": row.Draft = value; break;
            case "sent":
                if (!SentStates.Contains(value)) return "sent= " + string.Join(" | ", SentStates);
                row.Sent = value;
                if (value == "sent" && row.SentOn == null) row.SentOn = DateTime.Now.ToString("yyyy-MM-dd");
                break;
            case "sent-on": row.SentOn = value; break;
            case "answer": row.Answer = value; break;
            case "note": row.Notes.Add($"{DateTime.Now:yyyy-MM-dd}: {value}"); break;
            default: return $"unknown field '{key}' (fields: {string.Join(", ", Fields)})";
        }
        return null;
    }

    public static string? Sha256(string path)
    {
        if (!File.Exists(path)) return null;
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    /// <summary>What each row owes, from code.</summary>
    public static List<UpstreamFlag> Flags(UpstreamFile f, IReadOnlyDictionary<string, LivePage>? pages = null)
    {
        var flags = new List<UpstreamFlag>();
        foreach (var r in f.Rows)
        {
            var closed = r.Sent is "closed" or "do-not-send" || r.Decision.Equals("NO ACTION", StringComparison.OrdinalIgnoreCase);
            if (pages != null && r.NexusId != null && pages.TryGetValue(r.NexusId, out var page))
            {
                if (page.Missing) flags.Add(new UpstreamFlag(r.Id, "page-gone", "the Nexus page is gone (hidden, removed or not SSE)"));
                else
                {
                    var known = r.CheckedVersion ?? r.FoundIn;
                    if (page.Version != null && known != null && !Concord.Core.Deps.NexusFacts.SameVersion(page.Version, known) && !closed)
                        flags.Add(new UpstreamFlag(r.Id, "re-check", $"the author released {page.Version} (updated {page.UpdatedAt?[..Math.Min(10, page.UpdatedAt.Length)]}) after the {known} the finding was checked on: is it still there?"));
                    if (page.UpdatedAt != null && r.PermissionRead != null && string.CompareOrdinal(page.UpdatedAt[..Math.Min(10, page.UpdatedAt.Length)], r.PermissionRead) > 0 && !closed)
                        flags.Add(new UpstreamFlag(r.Id, "permission-old", $"the page changed ({page.UpdatedAt[..10]}) after the permission read ({r.PermissionRead})"));
                }
            }
            if (closed) continue;
            if (r.StillPresent == "no") flags.Add(new UpstreamFlag(r.Id, "fixed-upstream", "fixed in the author's version: retire our fix, close the row"));
            // a planned release (not a held one: HOLD-RELEASE waits anyway)
            if (r.Permission == null && r.Decision is "RELEASE" or "ASK-FIRST")
                flags.Add(new UpstreamFlag(r.Id, "permission-unread", "a release is planned but the permission was never read"));
            if (r.Decision == "ASK-FIRST" && r.Answer == null)
                flags.Add(new UpstreamFlag(r.Id, "author-yes-owed", "ask first: upload only after the author's yes (store it with answer=)"));
            if (r.Package != null)
            {
                var sha = Sha256(r.Package);
                if (sha == null) flags.Add(new UpstreamFlag(r.Id, "package-missing", $"package not found: {r.Package}"));
                else if (r.PackageSha256 != null && sha != r.PackageSha256) flags.Add(new UpstreamFlag(r.Id, "package-changed", $"package sha256 {sha[..12]} is not the recorded {r.PackageSha256[..Math.Min(12, r.PackageSha256.Length)]}"));
            }
            if (r.Draft != null && !File.Exists(r.Draft)) flags.Add(new UpstreamFlag(r.Id, "draft-missing", $"draft not found: {r.Draft}"));
            if (r.Sent == "ready") flags.Add(new UpstreamFlag(r.Id, "to-send", "ready, not sent"));
            if (r.Sent == "sent" && r.SentOn != null && DateTime.TryParse(r.SentOn, out var on) && Util.Ages.WholeDays(on) >= 14 && r.Answer == null)
                flags.Add(new UpstreamFlag(r.Id, "no-answer", $"sent {r.SentOn}, no answer after two weeks"));
        }
        return flags;
    }

    public static string Summary(UpstreamFile f, List<UpstreamFlag> flags)
    {
        var by = f.Rows.GroupBy(r => r.Sent).ToDictionary(g => g.Key, g => g.Count());
        var states = string.Join(", ", SentStates.Where(by.ContainsKey).Select(s => $"{by[s]} {s}"));
        return $"upstream: {f.Rows.Count} finding(s)" + (states.Length > 0 ? " - " + states : "") +
               (flags.Count == 0 ? "; nothing owed" : $"; {flags.Count} thing(s) owed ({string.Join(", ", flags.GroupBy(x => x.Flag).Select(g => $"{g.Count()} {g.Key}"))})");
    }

    public static string Render(UpstreamFile f, List<UpstreamFlag> flags, string? checkedNote)
    {
        static string Md(string? s) => (s ?? "").Replace("|", "\\|").Replace("\n", " ");
        var sb = new StringBuilder("# Upstream findings\n\n").AppendLine(Summary(f, flags)).AppendLine();
        if (checkedNote != null) sb.AppendLine(checkedNote).AppendLine();
        if (flags.Count > 0)
        {
            sb.AppendLine("## Owed").AppendLine();
            foreach (var x in flags.OrderBy(x => x.Flag).ThenBy(x => x.Id)) sb.AppendLine($"- **{x.Id}** {x.Flag}: {x.What}");
            sb.AppendLine();
        }
        sb.AppendLine("## Rows").AppendLine();
        sb.AppendLine("| id | mod | finding | found in | still there | permission (read) | decision | package | sent |").AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var r in f.Rows.OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase))
            sb.AppendLine($"| {Md(r.Id)} | {Md(r.Mod)}{(r.NexusId != null ? $" ({r.NexusId})" : "")} | {Md(r.Finding.Length > 160 ? r.Finding[..160] + "..." : r.Finding)} | " +
                          $"{Md(r.FoundIn)} | {Md(r.StillPresent)}{(r.CheckedVersion != null ? $" ({r.CheckedVersion}, {r.CheckedOn})" : "")} | " +
                          $"{Md(r.Permission)}{(r.PermissionRead != null ? $" ({r.PermissionRead})" : "")} | {Md(r.Decision)} | " +
                          $"{(r.Package != null ? Md(Path.GetFileName(r.Package)) + (r.PackageSha256 != null ? " " + r.PackageSha256[..Math.Min(8, r.PackageSha256.Length)] : "") : "")} | {Md(r.Sent)}{(r.SentOn != null ? " " + r.SentOn : "")} |");
        return sb.ToString();
    }

    public static string Show(UpstreamRow r)
    {
        var sb = new StringBuilder();
        foreach (var p in typeof(UpstreamRow).GetProperties())
        {
            var v = p.GetValue(r);
            if (v is List<string> l) { foreach (var n in l) sb.AppendLine($"  note: {n}"); continue; }
            if (v != null && v.ToString() != "") sb.AppendLine($"  {p.Name}: {v}");
        }
        return sb.ToString();
    }
}
