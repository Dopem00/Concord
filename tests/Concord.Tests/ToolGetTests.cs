using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Setup;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>toolget_1224 (24 Dec, 0.2.2): "Install it for me" (concord tools get TOOL). A small web server on this PC stands
/// in for GitHub and serves a made-up archive; nothing here asks the internet.</summary>
public static class ToolGetTests
{
    /// <summary>One answer of the made-up server per path; keeps what was asked.</summary>
    internal sealed class Server : IDisposable
    {
        private readonly TcpListener _l = new(IPAddress.Loopback, 0);
        public readonly Dictionary<string, Action<NetworkStream>> Paths = [];
        public readonly List<string> Asked = [];
        public string Root { get; }

        public Server()
        {
            _l.Start();
            Root = $"http://127.0.0.1:{((IPEndPoint)_l.LocalEndpoint).Port}";
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient c;
                    try { c = await _l.AcceptTcpClientAsync(); }
                    catch (Exception e) when (e is SocketException or ObjectDisposedException) { return; }
                    _ = Task.Run(() => Serve(c));
                }
            });
        }

        private void Serve(TcpClient client)
        {
            try
            {
                using var c = client;
                var s = c.GetStream();
                var r = new StreamReader(s, Encoding.ASCII);
                var path = (r.ReadLine() ?? "").Split(' ').ElementAtOrDefault(1) ?? "";
                while (r.ReadLine() is { Length: > 0 }) { }
                lock (Asked) Asked.Add(path);
                if (Paths.TryGetValue(path, out var answer)) answer(s);
                else Head(s, "404 Not Found", "Content-Length: 0");
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }

        public static void Head(NetworkStream s, string status, params string[] lines) =>
            s.Write(Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nConnection: close\r\n" + string.Concat(lines.Select(l => l + "\r\n")) + "\r\n"));

        public void File(string path, byte[] body, long? says = null) => Paths[path] = s =>
        {
            Head(s, "200 OK", $"Content-Length: {says ?? body.Length}");
            s.Write(body);
        };

        public void Dispose() => _l.Stop();
    }

    private static byte[] Archive(string program)
    {
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
        {
            using (var w = new StreamWriter(z.CreateEntry(program).Open())) w.Write("made up");
            using (var b = z.CreateEntry("filler.bin", CompressionLevel.NoCompression).Open()) b.Write(new byte[300_000]);
        }
        return m.ToArray();
    }

    /// <summary>The same path, when it is one of the made-up ones: nothing else is changed or deleted by a test.</summary>
    internal static string InTemp(string path)
    {
        Assert.True(Path.GetFullPath(path).StartsWith(Path.Combine(Path.GetFullPath(Path.GetTempPath()), "concord-toolget-"), StringComparison.OrdinalIgnoreCase),
            "a test may only change its own temp folder, not " + path);
        return path;
    }

    internal static void With(Action<string, Server, byte[]> body)
    {
        var root = Directory.CreateTempSubdirectory("concord-toolget-").FullName;
        var vars = new Dictionary<string, string?>
        {
            ["CONCORD_HOUSECARL"] = null, ["CONCORD_OFFLINE"] = null, ["CODEX_HOME"] = Path.Combine(root, "codex"), ["USERPROFILE"] = Path.Combine(root, "home"),
            ["CLAUDE_CONFIG_DIR"] = null, ["LOCALAPPDATA"] = Path.Combine(root, "local"), ["CONCORD_CANCEL_FILE"] = null,
        };
        var before = vars.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        var recycle = ToolInstall.Recycle;
        using var server = new Server();
        var zip = Archive("houseCARL/housecarl/server/housecarl-mcp.exe");
        try
        {
            foreach (var (k, v) in vars) Environment.SetEnvironmentVariable(k, v);
            ToolFinder.ConcordDirOverride = Path.Combine(root, "Concord");
            Directory.CreateDirectory(ToolFinder.ToolsDir);
            ToolInstall.Recycle = p => TestSupport.Fence.Recycle(root, p);
            ToolInstall.NoBin = _ => null;
            ToolInstall.ProbeOverride = (_, exe) => File.Exists(exe) ? (true, "it answered (test)") : (false, "it did not answer (test)");
            ToolGet.AllowOverride = u => u.Host == "127.0.0.1";
            Pin(server, zip);
            server.File("/hc.zip", zip);
            body(root, server, zip);
        }
        finally
        {
            ToolGet.ListOverride = null;
            ToolGet.AllowOverride = null;
            ToolGet.Idle = TimeSpan.FromSeconds(30);
            ToolFinder.ConcordDirOverride = null;
            ToolInstall.ProbeOverride = null;
            ToolInstall.Recycle = recycle;
            ToolInstall.NoBin = RecycleBin.WhyNone;
            foreach (var (k, v) in before) Environment.SetEnvironmentVariable(k, v);
            Cancel.Reset();
            try { Directory.Delete(InTemp(root), true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void Pin(Server s, byte[] zip, string path = "/hc.zip") =>
        ToolGet.ListOverride = [new("housecarl", "9.9.9", s.Root + path, zip.Length, Convert.ToHexStringLower(SHA256.HashData(zip)))];

    internal static (int Code, string Text, string Err) Cli(params string[] args)
    {
        var (sw, se) = (new StringWriter(), new StringWriter());
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(se);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString(), se.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    private static JsonNode J(string text) => JsonNode.Parse(text)!;
    private static string Program => Path.Combine(ToolFinder.ToolsDir, "houseCARL", "houseCARL", "housecarl", "server", "housecarl-mcp.exe");
    private static void Empty(string what) =>
        Assert.Equal("", string.Join("|", Directory.GetFileSystemEntries(ToolFinder.ToolsDir, "*", SearchOption.AllDirectories)), what);

    [Test]
    public static void The_list_is_fixed_and_names_houseCARLs_own_release()
    {
        var e = ToolGet.Find("housecarl")!;
        Assert.Equal("https://github.com/Avick3110/houseCARL/releases/download/v2.2.3/houseCARL-2.2.3.zip", e.Url, "address");
        Assert.Equal(18475968L, e.Size, "size");
        Assert.Equal("9ccf4c68843c0c025ff930911247438ea849eef5e33e34bda9dc2b7f2c0ad9a6", e.Sha256, "sha256");
        foreach (var x in ToolGet.List)
        {
            Assert.True(x.Url.StartsWith("https://github.com/") && x.Url.Contains("/releases/download/") && x.Sha256.Length == 64 && x.Size > 0, x.Url);
            ToolFinder.Get(x.Tool);
        }
        Assert.True(ToolGet.Find("wham") is null, "no entry, no download");
    }

    [Test]
    public static void Only_https_and_only_githubs_own_hosts()
    {
        Assert.True(ToolGet.Allowed(new("https://github.com/a/b"), first: true), "github.com first");
        foreach (var h in new[] { "release-assets.githubusercontent.com", "objects.githubusercontent.com" })
        {
            Assert.True(ToolGet.Allowed(new($"https://{h}/x?y=z"), first: false), h);
            Assert.False(ToolGet.Allowed(new($"https://{h}/x"), first: true), h + " is no first address");
            Assert.False(ToolGet.Allowed(new($"http://{h}/x"), first: false), "http " + h);
            Assert.False(ToolGet.Allowed(new($"https://{h}:8443/x"), first: false), "another port " + h);
        }
        foreach (var u in new[] { "https://github.com.example.org/", "https://raw.githubusercontent.com/a", "https://example.org/", "https://127.0.0.1/" })
            Assert.False(ToolGet.Allowed(new(u), first: false), u);
    }

    [Test]
    public static void Dry_run_says_what_comes_and_asks_nobody()
    {
        With((_, s, zip) =>
        {
            var (code, text, _) = Cli("tools", "get", "housecarl", "--dry-run", "--json");
            Assert.Equal(0, code, text);
            var j = J(text);
            Assert.Equal("check", (string?)j["state"], "state");
            Assert.Equal("9.9.9", (string?)j["get"]!["version"], "version");
            Assert.Equal((long)zip.Length, (long)j["get"]!["size"]!, "size");
            Assert.Equal(s.Root + "/hc.zip", (string?)j["get"]!["from"], "from");
            Assert.Equal(Path.Combine(ToolFinder.ToolsDir, "houseCARL"), (string?)j["get"]!["to"], "to");
            Assert.Equal(0, s.Asked.Count, "asked nobody");
            Empty("nothing written");
        });
    }

    [Test]
    public static void Gets_checks_installs_and_leaves_no_download()
    {
        With((_, s, zip) =>
        {
            // GitHub answers with a redirect to its file host
            Pin(s, zip, "/release");
            s.Paths["/release"] = n => Server.Head(n, "302 Found", $"Location: {s.Root}/hc.zip", "Content-Length: 0");
            var (code, text, err) = Cli("tools", "get", "housecarl", "--json", "--progress", "jsonl");
            Assert.Equal(0, code, text + err);
            Assert.Equal("done", (string?)J(text)["state"], text);
            Assert.True(File.Exists(Program), "the program is there");
            Assert.False(Directory.Exists(Path.Combine(ToolFinder.ToolsDir, ".incoming")), "no download left");
            Assert.Contains("Downloading houseCARL", err, "progress line");
            Assert.Contains($"\"done\":{zip.Length},\"total\":{zip.Length}", err, "progress to the end");
            Assert.Equal("/release|/hc.zip", string.Join("|", s.Asked), "two requests");
            Assert.True(File.Exists(Program + ":Zone.Identifier"), "marked as downloaded from the internet");
        });
    }

    [Test]
    public static void A_wrong_cut_or_moved_download_leaves_nothing()
    {
        With((_, s, zip) =>
        {
            var other = (byte[])zip.Clone();
            other[^400] ^= 1;
            var cases = new (string What, Action Serve, string Says)[]
            {
                ("changed", () => s.File("/hc.zip", other), "not the file"),
                ("cut", () => s.File("/hc.zip", zip[..100_000], zip.Length), "broke"),
                ("another size said", () => s.File("/hc.zip", zip[..^5]), "not the file"),
                ("longer than it may be", () => s.Paths["/hc.zip"] = n => { Server.Head(n, "200 OK"); n.Write(zip); n.Write(new byte[50_000]); }, "not the file"),
                ("shorter, no size said", () => s.Paths["/hc.zip"] = n => { Server.Head(n, "200 OK"); n.Write(zip[..1000]); }, "broke"),
                ("gone", () => s.Paths.Remove("/hc.zip"), "404"),
                ("sent elsewhere", () => s.Paths["/hc.zip"] = n => Server.Head(n, "302 Found", "Location: http://example.invalid/x.zip", "Content-Length: 0"), "example.invalid"),
                ("in circles", () => s.Paths["/hc.zip"] = n => Server.Head(n, "302 Found", "Location: /hc.zip", "Content-Length: 0"), "too often"),
            };
            foreach (var (what, serve, says) in cases)
            {
                serve();
                var (code, text, _) = Cli("tools", "get", "housecarl", "--json");
                Assert.Equal(16, code, what + ": " + text);
                Assert.Equal("failed", (string?)J(text)["state"], what);
                Assert.Contains(says, (string)J(text)["message"]!, what);
                Assert.True(((string)J(text)["message"]!).EndsWith("or try again later.", StringComparison.Ordinal), what + ": ends as a sentence");
                Empty(what);
            }
        });
    }

    [Test]
    public static void No_connection_is_said_in_plain_words()
    {
        With((_, s, zip) =>
        {
            ToolGet.ListOverride = [new("housecarl", "9.9.9", "http://127.0.0.1:1/hc.zip", zip.Length, Convert.ToHexStringLower(SHA256.HashData(zip)))];
            var (code, text, _) = Cli("tools", "get", "housecarl", "--json");
            Assert.Equal(16, code, text);
            Assert.True(((string)J(text)["message"]!).StartsWith("No connection to GitHub. Is the internet on? Nothing was installed.", StringComparison.Ordinal), text);
            Empty("no connection");
        });
    }

    [Test]
    public static void A_silent_server_ends_with_an_answer()
    {
        With((_, s, zip) =>
        {
            ToolGet.Idle = TimeSpan.FromMilliseconds(600);
            s.Paths["/hc.zip"] = n => { Server.Head(n, "200 OK", $"Content-Length: {zip.Length}"); n.Write(zip[..1000]); Thread.Sleep(4000); };
            var (code, text, _) = Cli("tools", "get", "housecarl", "--json");
            Assert.Equal(16, code, text);
            Assert.Contains("no more data", (string)J(text)["message"]!, "says why");
            Empty("silent");
        });
    }

    [Test]
    public static void Stop_ends_the_download_and_leaves_nothing()
    {
        With((root, s, zip) =>
        {
            var cancel = Path.Combine(root, "cancel");
            Environment.SetEnvironmentVariable("CONCORD_CANCEL_FILE", cancel);
            s.Paths["/hc.zip"] = n =>
            {
                Server.Head(n, "200 OK", $"Content-Length: {zip.Length}");
                n.Write(zip[..100_000]);
                File.WriteAllText(cancel, "stop");
                Thread.Sleep(6000);
            };
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var (code, _, err) = Cli("tools", "get", "housecarl", "--json");
            Assert.Equal(4, code, "stopped: " + err);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"at once ({clock.Elapsed})");
            Empty("stopped");
        });
    }

    [Test]
    public static void Offline_and_Never_ask_nobody()
    {
        With((_, s, _) =>
        {
            void Refused(string what, params string[] more)
            {
                var (code, text, _) = Cli(["tools", "get", "housecarl", "--json", .. more]);
                Assert.Equal(17, code, what + ": " + text);
                Assert.Equal("offline", (string?)J(text)["state"], what);
                Assert.Contains("zip", (string)J(text)["message"]!, "names the zip way");
                Assert.Equal(0, s.Asked.Count, what);
                Empty(what);
            }
            Refused("--offline", "--offline");
            // Internet = Never in the window sets this for every command it starts
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
            Refused("CONCORD_OFFLINE");
        });
    }

    [Test]
    public static void An_update_asks_first_and_a_bad_start_brings_the_old_copy_back()
    {
        With((_, s, _) =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Program)!);
            File.WriteAllText(Program, "old");
            var (code, text, _) = Cli("tools", "get", "housecarl", "--json");
            Assert.Equal(14, code, text);
            Assert.Equal(0, s.Asked.Count, "asks nobody before the yes");
            ToolInstall.ProbeOverride = (_, _) => (false, "it did not answer (test)");
            (code, text, _) = Cli("tools", "get", "housecarl", "--update", "--json");
            Assert.Equal(13, code, text);
            Assert.Equal("old", File.ReadAllText(Program), "the old copy is back");
            ToolInstall.ProbeOverride = (_, _) => (true, "it answered (test)");
            (code, text, _) = Cli("tools", "get", "housecarl", "--update", "--json");
            Assert.Equal(0, code, text);
            Assert.Equal("made up", File.ReadAllText(Program), "the new copy");
            Assert.False(Directory.Exists(Path.Combine(ToolFinder.ToolsDir, ".incoming")), "no download left");
        });
    }

    [Test]
    public static void A_tool_without_an_entry_and_an_address_are_refused()
    {
        With((_, s, _) =>
        {
            var (code, text, _) = Cli("tools", "get", "resaver", "--json");
            Assert.Equal(16, code, text);
            Assert.Contains(ToolFinder.Get("resaver").Page, (string)J(text)["message"]!, "names its page");
            (code, text, _) = Cli("tools", "get", s.Root + "/hc.zip", "--json");
            Assert.True(code != 0 && s.Asked.Count == 0, "an address is no tool: " + text);
            Empty("nothing written");
        });
    }

    [Test]
    public static void A_left_over_download_is_cleaned_and_a_running_one_is_not()
    {
        With((_, _, _) =>
        {
            var incoming = Path.Combine(ToolFinder.ToolsDir, ".incoming");
            var left = Directory.CreateDirectory(Path.Combine(incoming, "get-housecarl-1")).FullName;
            var runs = Directory.CreateDirectory(Path.Combine(incoming, "get-housecarl-2")).FullName;
            File.WriteAllText(Path.Combine(left, "a.zip"), "half");
            File.WriteAllText(Path.Combine(runs, "a.zip"), "half");
            using (new FileStream(runs + ".lock", FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                ToolInstall.RecoverAll();
                Assert.False(Directory.Exists(left), "the left one is gone");
                Assert.True(File.Exists(Path.Combine(runs, "a.zip")), "the running one stays");
            }
            ToolInstall.RecoverAll();
            Assert.False(Directory.Exists(runs), "nothing left");
        });
    }

    [Test]
    public static void The_setup_row_offers_it_only_while_the_tool_is_missing()
    {
        With((_, s, _) =>
        {
            Assert.Equal(s.Root + "/hc.zip", ToolGet.OfferFor("housecarl", "missing")?.From, "missing");
            foreach (var st in new[] { "ok", "warn", "off" }) Assert.True(ToolGet.OfferFor("housecarl", st) is null, st);
            Assert.True(ToolGet.OfferFor("resaver", "missing") is null, "no entry");
        });
    }
}
