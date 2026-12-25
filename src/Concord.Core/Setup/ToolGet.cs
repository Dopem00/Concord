using System.Net;
using System.Security.Cryptography;
using Concord.Core.Util;

namespace Concord.Core.Setup;

/// <summary>"Install it for me" (0.2.2): concord tools get TOOL. Downloads a tool's own release from the fixed list below,
/// compares its size and SHA-256 with the list, then hands it to ToolInstall (its checks, its start test, its way back).
/// No address ever comes from a page, a file or an argument. A cut, wrong or stopped download leaves nothing behind.</summary>
public static class ToolGet
{
    /// <summary>One download: the version Concord was tested with, the author's own release file, its size and SHA-256.</summary>
    public sealed record Entry(string Tool, string Version, string Url, long Size, string Sha256);

    /// <summary>What the person sees before the download (also `get` in the --json answers).</summary>
    public sealed record Offer(string Version, long Size, string From, string To);

    private static readonly Entry[] Fixed =
    [
        new("housecarl", "2.2.3", "https://github.com/Avick3110/houseCARL/releases/download/v2.2.3/houseCARL-2.2.3.zip", 18_475_968,
            "9ccf4c68843c0c025ff930911247438ea849eef5e33e34bda9dc2b7f2c0ad9a6"),
    ];

    /// <summary>Tests put a small server on this PC in place of GitHub.</summary>
    public static Entry[]? ListOverride { get; set; }
    public static Func<Uri, bool>? AllowOverride { get; set; }

    /// <summary>A server that sends nothing for this long: the download ends with an answer.</summary>
    public static TimeSpan Idle { get; set; } = TimeSpan.FromSeconds(30);

    private const int MaxHops = 5;

    public static IReadOnlyList<Entry> List => ListOverride ?? Fixed;

    public static Entry? Find(string name) => List.FirstOrDefault(e => e.Tool.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>https on its own port only; first github.com, then only the hosts GitHub keeps its release files on.</summary>
    public static bool Allowed(Uri u, bool first) =>
        u.IsAbsoluteUri && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0 &&
        (first ? u.Host == "github.com" : u.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com");

    /// <summary>The offer of a setup row: only while the tool is missing and the list has it.</summary>
    public static Offer? OfferFor(string name, string status) => status == "missing" && Find(name) is { } e ? OfferOf(e) : null;

    private static Offer OfferOf(Entry e) => new(e.Version, e.Size, e.Url, ToolInstall.FolderFor(ToolFinder.Get(e.Tool)));

    /// <summary>A reason the download ended, in words for the person.</summary>
    internal sealed class GetException(string message) : Exception(message)
    {
        /// <summary>The server's answer, 0 when none came.</summary>
        public int Status { get; init; }
    }

    /// <summary>dryRun: what would come, from where, to where; asks nobody, writes nothing.</summary>
    public static ToolInstall.Result Get(string name, bool dryRun, bool allowUpdate, bool offline = false, string? instance = null, RunLog? log = null)
    {
        var tool = ToolFinder.Get(name);
        var dest = ToolInstall.FolderFor(tool);
        var r = new ToolInstall.Result
        {
            DryRun = dryRun, Name = tool.Name, Label = tool.Label, Expected = tool.Program, Page = tool.Page, Destination = dest,
            InstalledExists = Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any(),
        };
        ToolInstall.Result Answer(string state, string message)
        {
            (r.State, r.Message) = (state, message);
            return r;
        }
        var byHand = $"Get the zip from {(tool.Page.Length > 0 ? tool.Page : "its own page")} and give it to Concord";
        if (Find(tool.Name) is not { } entry) return Answer("failed", $"Concord has no download for {tool.Label}. {byHand}");
        var offer = r.Get = OfferOf(entry);
        r.Archive.Path = entry.Url;
        r.Archive.Bytes = entry.Size;
        if (dryRun)
            return Answer("check", $"{tool.Label} {entry.Version} ({RunLog.Count(entry.Size)} bytes) from {entry.Url} into {dest}. Nothing was downloaded yet" +
                                   (r.InstalledExists ? $"; {tool.Label} is there already, so it needs --update" : ""));
        if (r.InstalledExists && !allowUpdate)
            return Answer("needs-update", $"{tool.Label} is in tools\\{tool.Label} already; nothing was downloaded. Run this again with --update to replace it");
        if (offline) return Answer("offline", $"Concord may not use the internet now, so nothing was downloaded. {byHand}");

        var madeTools = !Directory.Exists(ToolFinder.ToolsDir);
        var incoming = ToolInstall.WorkFolder;
        var temp = Path.Combine(incoming, $"get-{tool.Name}-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}");
        FileStream? held = null;
        try
        {
            // held open while this runs: Recover leaves a running download alone and removes a left-over one
            ToolInstall.NoLinkedWork();
            Directory.CreateDirectory(incoming);
            held = new FileStream(temp + ".lock", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            Directory.CreateDirectory(temp);
            var zip = Path.Combine(temp, $"{tool.Label}-{entry.Version}.zip");
            Download(entry, tool.Label, zip, log ?? new RunLog { Quiet = true });
            // the mark a browser writes; ToolInstall copies it onto each unpacked file
            ToolInstall.WriteZone(zip, $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={entry.Url}\r\n");
            r = ToolInstall.Install(zip, tool.Name, allowUpdate, instance: instance);
            r.Get = offer;
            r.Archive.Path = entry.Url;
            return r;
        }
        catch (GetException e) { return Answer("failed", $"{e.Message} Nothing was installed. {byHand}, or try again later."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Answer("failed", $"Concord could not keep the download in its tools folder ({FirstLine(e)}). {byHand}, or try again later.");
        }
        finally
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            held?.Dispose();
            DropEmpty(incoming);
            if (madeTools) DropEmpty(ToolFinder.ToolsDir);
        }
    }

    private static string FirstLine(Exception e) => e.Message.Split('\n')[0].TrimEnd('\r', '.');

    private static void DropEmpty(string dir)
    {
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal static HttpClient Client()
    {
        var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Concord-tools/1.0");
        return http;
    }

    internal static void Download(Entry entry, string label, string file, RunLog log, string by = "Concord knows")
    {
        using var http = Client();
        using var meter = log.Part($"Downloading {label}", entry.Size, "bytes");
        var wrong = $"This is not the file {by} as {label} {entry.Version}, so it was thrown away.";
        using var response = Ask(http, new Uri(entry.Url), AllowOverride is { } own ? (u, _) => own(u) : Allowed);
        if (response.Content.Headers.ContentLength is { } says && says != entry.Size) throw new GetException(wrong);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long done = 0;
        using (var to = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        using (var from = Net(() => response.Content.ReadAsStreamAsync()))
        {
            var buffer = new byte[128 * 1024];
            while (Net(() => from.ReadAsync(buffer, 0, buffer.Length)) is var n and > 0)
            {
                done += n;
                if (done > entry.Size) throw new GetException(wrong);
                to.Write(buffer, 0, n);
                hash.AppendData(buffer, 0, n);
                meter.Set(done);
            }
        }
        if (done < entry.Size) throw new GetException("The connection broke before the whole file was here.");
        if (!Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase)) throw new GetException(wrong);
    }

    /// <summary>Follows GitHub's redirects by hand, so every address is checked before it is asked.</summary>
    internal static HttpResponseMessage Ask(HttpClient http, Uri at, Func<Uri, bool, bool> allowed)
    {
        for (var hop = 0; hop <= MaxHops; hop++)
        {
            if (!allowed(at, hop == 0))
                throw new GetException($"The download was sent to {at.Host}, which is not where GitHub keeps its files, so Concord did not go there.");
            var to = at;
            var response = Net(() => http.GetAsync(to, HttpCompletionOption.ResponseHeadersRead));
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not { } next)
                    throw new GetException($"{at.Host} did not give the file (answer {(int)response.StatusCode}).") { Status = (int)response.StatusCode };
                at = next.IsAbsoluteUri ? next : new Uri(at, next);
            }
        }
        throw new GetException("The download was sent on too often.");
    }

    /// <summary>Waits for the network in short steps: Stop works at once, a silent server ends after Idle.</summary>
    internal static T Net<T>(Func<Task<T>> start)
    {
        Cancel.Check();
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var task = start();
            while (Task.WaitAny([task], 200) < 0)
            {
                Cancel.Check();
                if (clock.Elapsed > Idle) throw new GetException($"There was no more data for {Math.Max(1, (int)Idle.TotalSeconds)} seconds.");
            }
            return task.GetAwaiter().GetResult();
        }
        catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError)
        {
            throw new GetException("No connection to GitHub. Is the internet on?");
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new GetException("The connection broke before the whole file was here.");
        }
    }
}
