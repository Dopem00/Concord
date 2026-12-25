using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Setup;

/// <summary>Is a newer version of a helper program out (0.2.4)? Asks GitHub's list of releases, at most once a day per
/// program and only where the Internet switch lets it. The answer is kept in %LOCALAPPDATA%\Concord\tools-newer.json, so a
/// page can say it again without asking. Programs without a GitHub release of their own are never looked up.</summary>
public static class ToolNewer
{
    /// <param name="Asset">the name of its release file, {0} = the version</param>
    public sealed record Source(string Tool, string Repo, string Asset);

    public static readonly Source[] Sources =
    [
        new("housecarl", "Avick3110/houseCARL", "houseCARL-{0}.zip"),
        new("wham", "cecell/wham-nexus-api-tool", "nexus-api-tool-{0}.zip"),
    ];

    /// <summary>The newest release. Url, Size and Sha256 are empty when it has no file Concord can check.</summary>
    public sealed record Release(string Version, string Page, string Url, long Size, string Sha256)
    {
        public bool Checkable => Url.Length > 0;
    }

    /// <summary>What a program's row says about versions (`update` in the --json answers).</summary>
    public sealed class Row
    {
        public string? Version { get; set; }
        /// <summary>Concord installed this copy and nobody changed it since: only then may Concord change it.</summary>
        public bool ByConcord { get; set; }
        public Newer? Newer { get; set; }
        /// <summary>The version `tools back` would bring back, null when none is kept ("" when its number is not known).</summary>
        public string? Before { get; set; }
        public bool BeforeIsNewer { get; set; }
        /// <summary>When GitHub last answered; a look without an answer does not count.</summary>
        public DateTime? Looked { get; set; }
        /// <summary>When Concord last asked GitHub, only when it got no answer it can use.</summary>
        public DateTime? Tried { get; set; }
        /// <summary>The one line for the person, null when there is nothing to say.</summary>
        public string? Line { get; set; }
        /// <summary>The new version is of a line Concord itself was not tested with.</summary>
        public string? Note { get; set; }
    }

    /// <param name="Can">Concord can put it in with one press</param>
    /// <param name="Why">why not</param>
    public sealed record Newer(string Version, long Size, string From, string Page, bool Can, string? Why);

    /// <summary>looked | today (asked less than a day ago) | offline | busy | failed | none (nothing to look for)</summary>
    public sealed record Look(string State, string Message);

    /// <summary>Tests put a small server on this PC in place of api.github.com and github.com (http://127.0.0.1:port).</summary>
    public static string? ServerOverride { get; set; }
    public static Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    public static readonly TimeSpan Every = TimeSpan.FromHours(24);
    /// <summary>GitHub was not reached at all: try again after this.</summary>
    public static readonly TimeSpan Again = TimeSpan.FromHours(1);

    private const int MaxAnswer = 4 << 20;
    private const long MaxSize = 500L << 20;

    public static string StoreFile => Path.Combine(UserFolders.LocalAppData(), "Concord", "tools-newer.json");

    public static Source? SourceOf(string tool) => Sources.FirstOrDefault(s => s.Tool.Equals(tool, StringComparison.OrdinalIgnoreCase));

    // ---------------- versions ----------------

    /// <summary>"v2.10" -> 2.10.0.0; null when it is no plain number (2.3-beta, nightly).</summary>
    public static Version? Number(string? text)
    {
        if (text == null || Regex.Match(text.Trim(), @"^v?([0-9]{1,8})\.([0-9]{1,8})(?:\.([0-9]{1,8}))?(?:\.([0-9]{1,8}))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) is not { Success: true } m) return null;
        int N(int g) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture) : 0;
        return new Version(N(1), N(2), N(3), N(4));
    }

    /// <summary>The version in a program's own answer: "it answered (houseCARL 2.2.3)".</summary>
    public static string? InAnswer(string line) =>
        Regex.Match(line, @"^it answered \(.*?\bv?(\d+(?:\.\d+){1,3})(?![\w.-])") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>The version in the name of a release file, only when the name is exactly the one of its source.</summary>
    public static string? InName(string tool, string file) =>
        SourceOf(tool) is { } s && Regex.Match(Path.GetFileName(file), "^" + Regex.Escape(s.Asset).Replace(@"\{0}", @"(\d+(?:\.\d+){1,3})") + "$", RegexOptions.IgnoreCase) is { Success: true } m
            ? m.Groups[1].Value : null;

    // ---------------- the row ----------------

    /// <summary>What to say about this program; null when Concord has no place to look for it, or it is not here. Asks nobody.</summary>
    public static Row? RowFor(ToolFinder.Tool tool, string? path)
    {
        if (path == null || SourceOf(tool.Name) is not { } source) return null;
        var entry = Ours(tool, path, quick: true);
        var row = new Row { ByConcord = entry != null, Version = entry?.Now.Version is { Length: > 0 } v ? v : Installed(tool, path) };
        if (entry?.Before is { } before && File.Exists(Path.Combine(ToolFinder.ToolsDir, before.Folder, before.Was.Program)))
            (row.Before, row.BeforeIsNewer) = (before.Was.Version, Number(before.Was.Version) > Number(row.Version));
        var kept = Load()[tool.Name] as JsonObject;
        row.Looked = When(kept, "looked");
        row.Tried = Answered(kept) ? null : When(kept);
        if (Stored(source, kept) is not { } release) return row;
        var (have, latest) = (Number(row.Version), Number(release.Version)!);
        if (have != null && latest <= have || entry?.Skip != null && row.Before != null && latest <= Number(entry.Skip)) return row;
        var why = have == null ? "Concord could not find out which version you have, so it does not change it"
            : entry == null ? InTools(tool, path)
                ? "Concord has no note that it installed this copy, so it does not change it. Drop the new zip on this window once; after that Concord can update it for you"
                : "You put this copy there yourself, so Concord does not change it"
            : !release.Checkable ? "This release has no file that Concord can check, so it does not install it"
            : NotTheKnown(tool, release) ? $"The file GitHub offers is not the one Concord knows as {tool.Label} {release.Version}, so Concord does not install it"
            : HasLink(ToolInstall.FolderFor(tool)) ? $"tools\\{tool.Label} {ToolUpdate.ALink}"
            : null;
        row.Newer = new Newer(release.Version, release.Size, release.Url, release.Page, why == null, why);
        row.Line = have == null ? $"The newest {tool.Label} is {release.Version}." : $"{tool.Label} {release.Version} is out. You have {row.Version}.";
        if (tool.Name == "housecarl" && Number(Preflight.TestedHouseCarl) is { } tested && (latest.Major, latest.Minor) != (tested.Major, tested.Minor))
            row.Note = $"Concord itself was tested with houseCARL {Preflight.TestedHouseCarl}. If something looks wrong after the update, go back to your version";
        return row;
    }

    /// <summary>The version Concord was tested with, but another file than the one in Concord's own list.</summary>
    internal static bool NotTheKnown(ToolFinder.Tool tool, Release release) =>
        ToolGet.Find(tool.Name) is { } known && known.Version == release.Version && !known.Sha256.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase);

    private static bool HasLink(string dir)
    {
        try { return ToolUpdate.Linked(dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }   // the update looks again and says it
    }

    /// <summary>The entry of a copy Concord may change: the one in use, in Concord's own folder, as Concord unpacked it.</summary>
    internal static ToolRecord.Entry? Ours(ToolFinder.Tool tool, string? path, bool quick)
    {
        if (path == null || ToolRecord.For(tool) is not { Pending: null } entry) return null;
        var dir = ToolInstall.FolderFor(tool);
        return Path.GetFullPath(path).Equals(Path.GetFullPath(Path.Combine(dir, entry.Now.Program)), StringComparison.OrdinalIgnoreCase)
            && ToolRecord.Unchanged(entry.Now, dir, quick) ? entry : null;
    }

    private static bool InTools(ToolFinder.Tool tool, string path) =>
        Path.GetFullPath(path).StartsWith(Path.GetFullPath(ToolInstall.FolderFor(tool)).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    private static string? Installed(ToolFinder.Tool tool, string path)
    {
        if (ToolStarted.Tested.Contains(tool.Name)) return ToolStarted.Check(tool, path) is { Ok: true } s ? InAnswer(s.Line) : null;
        try
        {
            // 1.0.0 is what a program says that never set its version
            var v = Number(System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion);
            return v == null || v <= new Version(1, 0, 0, 0) ? null : v.Revision > 0 ? v.ToString() : v.ToString(3);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ---------------- the look ----------------

    private const string Looking = "Another Concord is looking for newer versions just now";

    /// <summary>Asks GitHub about the programs that are here (name, program file) and were not asked about today.</summary>
    public static Look Ask(IEnumerable<(string Tool, string? Path)> here, bool offline)
    {
        var mine = here.Where(h => h.Path != null && SourceOf(h.Tool) != null).Select(h => SourceOf(h.Tool)!).ToList();
        if (mine.Count == 0) return new("none", "There is no helper program here that Concord can look up. For the others, look at their own pages");
        var due = Due(mine);
        if (due.Count == 0)
        {
            // no answer noted: it failed, or another Concord still waits for it
            var none = Load() is var store && mine.Any(s => !Answered(store[s.Tool] as JsonObject));
            using var asking = none ? TakeLock() : null;
            return none && asking == null ? new("busy", Looking) : new("today", Already(mine));
        }
        if (offline) return new("offline", "Concord may not use the internet now, so it did not look for newer versions");
        using var held = TakeLock();
        if (held == null) return new("busy", Looking);
        due = Due(mine);   // the other one may just have asked
        if (due.Count == 0) return new("today", Already(mine));
        string? failed = null;
        foreach (var source in due)
        {
            Cancel.Check();
            var store = Load();
            var had = store[source.Tool] as JsonObject ?? [];
            store[source.Tool] = had;
            // written before asking: a Concord that stops here does not ask again today
            (had["tried"], had["reached"]) = (Now().ToString("O"), true);
            if (!Keep(store)) return new("failed", $"Concord could not write {StoreFile}, so it did not look for newer versions");
            try
            {
                var newest = Newest(source, Read(source));
                foreach (var gone in new[] { "version", "page", "url", "size", "sha256" }) had.Remove(gone);
                if (newest != null)
                    (had["version"], had["page"], had["url"], had["size"], had["sha256"]) = (newest.Version, newest.Page, newest.Url, newest.Size, newest.Sha256);
                had["looked"] = (string?)had["tried"];
            }
            catch (ToolGet.GetException e)
            {
                had["reached"] = e.Status != 0;
                failed = e.Status is 403 or 429 ? "GitHub does not want to answer now. That happens after many questions from one internet connection" : e.Message.TrimEnd('.');
            }
            // JsonNode reads names late: the same name twice is only found here
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { failed = "GitHub's answer could not be read"; }
            Keep(store);
        }
        return failed != null ? new("failed", $"Concord could not look for newer versions: {failed}. Nothing was changed") : new("looked", "Concord looked for newer versions just now");
    }

    public static bool IsDue(string tool) => SourceOf(tool) is { } s && Due([s]).Count > 0;

    private static List<Source> Due(List<Source> all)
    {
        var store = Load();
        return all.Where(s =>
        {
            var had = store[s.Tool] as JsonObject;
            if (When(had) is not { } tried) return true;
            var ago = Now() - tried;
            // a look in the future: the clock was changed
            return ago < TimeSpan.Zero || ago >= Wait(had!);
        }).ToList();
    }

    private static TimeSpan Wait(JsonObject had) => had["reached"] is JsonValue r && r.TryGetValue<bool>(out var reached) && !reached ? Again : Every;

    /// <summary>Why Concord does not ask now: it did, or it tried and got no answer it can use.</summary>
    private static string Already(List<Source> all)
    {
        var store = Load();
        var had = all.Select(s => store[s.Tool] as JsonObject ?? []).OrderBy(Answered).ThenBy(h => When(h) + Wait(h)).First();
        if (When(had) is not { } at) return "Concord cannot read its note about the last look just now. Try again in a minute";
        return Answered(had) ? $"Concord looked {Day(at)}. It looks once a day at most"
            : $"Concord tried {Day(at)} and got no usable answer from GitHub. It can try again {Day(at + Wait(had))}";
    }

    private static string Day(DateTime utc)
    {
        var (at, today) = (utc.ToLocalTime(), Now().ToLocalTime().Date);
        return $"{(at.Date == today ? "today" : at.Date > today ? "tomorrow" : "yesterday")} at {at:HH\\:mm}";
    }

    private static bool Answered(JsonObject? had) => When(had) is { } tried && When(had, "looked") == tried;

    /// <summary>Did GitHub answer the last time Concord asked about this program?</summary>
    internal static bool Answered(string tool) => Answered(Load()[tool] as JsonObject);

    private static DateTime? When(JsonObject? had, string key = "tried") =>
        had?[key] is JsonValue v && v.TryGetValue<string>(out var s) && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at.ToUniversalTime() : null;

    /// <summary>The kept answer, checked again: the file could have been changed.</summary>
    internal static Release? Stored(Source source) => Stored(source, Load()[source.Tool] as JsonObject);

    private static Release? Stored(Source source, JsonObject? had)
    {
        string S(string key) => had?[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
        if (Number(S("version")) == null || !S("page").StartsWith(PageStart(source), StringComparison.Ordinal)) return null;
        var size = had?["size"] is JsonValue n && n.TryGetValue<long>(out var l) ? l : 0;
        return Usable(source, S("url"), size, S("sha256")) ? new(S("version"), S("page"), S("url"), size, S("sha256")) : new(S("version"), S("page"), "", 0, "");
    }

    private static string Site => ServerOverride ?? "https://github.com";
    private static string PageStart(Source s) => $"{Site}/{s.Repo}/releases/tag/";

    private static bool Usable(Source s, string url, long size, string sha) =>
        url.StartsWith($"{Site}/{s.Repo}/releases/download/", StringComparison.Ordinal) && !url.Contains("..") && !url.Contains('?') && size is > 0 and <= MaxSize && Regex.IsMatch(sha, "^[0-9a-f]{64}$");

    /// <summary>The highest finished release with a plain number, whatever order GitHub sends them in.</summary>
    internal static Release? Newest(Source source, JsonArray releases)
    {
        Release? best = null;
        foreach (var r in releases.OfType<JsonObject>())
        {
            static string S(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
            static bool B(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
            var tag = S(r, "tag_name");
            if (B(r, "draft") || B(r, "prerelease") || Number(tag) is not { } number || best != null && number <= Number(best.Version)) continue;
            var version = tag.Trim().TrimStart('v', 'V');
            var (url, size, sha) = ("", 0L, "");
            var fit = (r["assets"] as JsonArray ?? []).OfType<JsonObject>().Where(a => S(a, "name").Equals(string.Format(source.Asset, version), StringComparison.OrdinalIgnoreCase)).ToList();
            if (fit.Count == 1 && S(fit[0], "state") is "uploaded" or "" && S(fit[0], "digest") is var digest && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = fit[0]["size"] is JsonValue n && n.TryGetValue<long>(out var l) ? l : 0;
                if (Usable(source, S(fit[0], "browser_download_url"), bytes, digest[7..].ToLowerInvariant()))
                    (url, size, sha) = (S(fit[0], "browser_download_url"), bytes, digest[7..].ToLowerInvariant());
            }
            best = new(version, PageStart(source) + Uri.EscapeDataString(tag.Trim()), url, size, sha);
        }
        return best;
    }

    private static JsonArray Read(Source source)
    {
        var api = ServerOverride ?? "https://api.github.com";
        using var http = ToolGet.Client();
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        using var response = ToolGet.Ask(http, new Uri($"{api}/repos/{source.Repo}/releases?per_page=20"),
            (u, _) => ServerOverride != null ? u.GetLeftPart(UriPartial.Authority) == ServerOverride
                                             : u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0 && u.Host == "api.github.com");
        using var from = ToolGet.Net(() => response.Content.ReadAsStreamAsync());
        using var all = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (ToolGet.Net(() => from.ReadAsync(buffer, 0, buffer.Length)) is var n and > 0)
        {
            all.Write(buffer, 0, n);
            if (all.Length > MaxAnswer) throw new ToolGet.GetException("GitHub's answer was too long.") { Status = 200 };
        }
        try { return JsonNode.Parse(all.ToArray()) as JsonArray ?? throw new JsonException(); }
        catch (Exception e) when (e is JsonException or ArgumentException) { throw new ToolGet.GetException("GitHub's answer could not be read.") { Status = 200 }; }
    }

    // ---------------- the store ----------------

    private static JsonObject Load()
    {
        try { return File.Exists(StoreFile) ? JsonNode.Parse(File.ReadAllText(StoreFile)) as JsonObject ?? [] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return []; }
    }

    private static bool Keep(JsonObject store)
    {
        try { AtomicFile.WriteAllText(StoreFile, store.ToJsonString(new JsonSerializerOptions { WriteIndented = true })); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static FileStream? TakeLock()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StoreFile)!);
            return new FileStream(StoreFile + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
