using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Extract;

namespace Concord.Tests;

/// <summary>The command line and the MCP server: option parsing, every MCP tool reaching a real command, argument checks.</summary>
public static class CliTests
{
    [Test]
    public static void Switches_never_take_the_next_argument()
    {
        string[] a = ["--full", "Bug Fixes SSE", "--workspace", @"C:\ws", "--force"];
        var o = Concord.Cli.Program.ParseOptions(a);
        Assert.Equal("true", o["full"], "a switch");
        Assert.Equal(@"C:\ws", o["workspace"], "an option with a value");
        Assert.Equal("true", o["force"], "a switch at the end");
        Assert.Equal("Bug Fixes SSE", string.Join("|", Concord.Cli.Program.Positional(a)), "the mod after a switch stays positional");
        string[] b = ["draft", "--batch", "30000", "Mod A", "--dry-run", "Mod B"];
        Assert.Equal("30000", Concord.Cli.Program.ParseOptions(b)["batch"], "a value option");
        Assert.Equal("draft|Mod A|Mod B", string.Join("|", Concord.Cli.Program.Positional(b)), "positionals around options");
        Assert.Equal("true", Concord.Cli.Program.ParseOptions(["--filter", "--all"])["filter"], "an option followed by another takes no value");
    }

    /// <summary>Each tool with every argument filled turns into a command line of a command that exists, and the
    /// arguments pass the tool's own schema.</summary>
    [Test]
    public static void Every_mcp_tool_runs_a_known_command()
    {
        Assert.True(McpServer.Tools.Length >= 40, "the tool list");
        foreach (var t in McpServer.Tools)
        {
            var args = new JsonObject();
            foreach (var (name, p) in t.Schema["properties"]!.AsObject())
                args[name] = p!["type"]!.GetValue<string>() switch
                {
                    "boolean" => true,
                    "integer" => 3,
                    // plugin refuses a first word that is no action of its own
                    "array" when t.Name == "concord_plugin" => new JsonArray("changes"),
                    // fixit refuses a word it does not know, so that nobody is asked about one thing and another is done
                    "array" when t.Name == "concord_fixit" => new JsonArray("--max", "3"),
                    "array" => new JsonArray("Mod A", "Mod B"),
                    _ when p["enum"] is JsonArray values => values.Any(x => x!.GetValue<string>() == "status") ? "status" : values[0]!.GetValue<string>(),
                    _ => "x",
                };
            Assert.Null(McpServer.Invalid(t.Schema, args), $"{t.Name}: filled arguments pass its schema");
            var cmd = t.Args(args);
            Assert.True(cmd.Length > 0 && Concord.Cli.Program.Commands.ContainsKey(cmd[0]), $"{t.Name} runs '{(cmd.Length > 0 ? cmd[0] : "")}', a known command");
            Assert.True(t.Description.Length is > 20 and < 1500, $"{t.Name}: a description of a sensible length");
        }
        Assert.Equal(McpServer.Tools.Length, McpServer.Tools.Select(t => t.Name).Distinct().Count(), "tool names are unique");
    }

    [Test]
    public static void Mcp_arguments_are_checked()
    {
        var rank = McpServer.Tools.First(t => t.Name == "concord_rank").Schema;
        Assert.True(McpServer.Invalid(rank, new JsonObject())?.StartsWith("missing argument 'action'") == true, "a required argument");
        Assert.True(McpServer.Invalid(rank, new JsonObject { ["action"] = 5 })?.Contains("must be a string") == true, "a number for a string");
        Assert.True(McpServer.Invalid(rank, new JsonObject { ["action"] = "show", ["jobs"] = "hud" })?.Contains("list of strings") == true, "a string for a list");
        Assert.True(McpServer.Invalid(rank, new JsonObject { ["action"] = "show", ["job"] = "hud" })?.StartsWith("unknown argument 'job'") == true, "a misspelt argument");
        Assert.Null(McpServer.Invalid(rank, new JsonObject { ["action"] = "show", ["jobs"] = new JsonArray("hud") }), "valid arguments");
    }

    [Test]
    public static void Ui_strings_are_words()
    {
        foreach (var s in new[] { "Enable AI-generated narration", "Max Distance", "Show HUD widgets", "Narration Subtitles Only" })
            Assert.True(SksePluginExtractor.IsUiString(s), $"'{s}' is a UI string");
        foreach (var s in new[] { "F fM", "Soul GemH", "Lcz Lcr", "E desk", "B fff", "Azox ", "Journal H9", "std::runtime_error" })
            Assert.False(SksePluginExtractor.IsUiString(s), $"'{s}' is machine code read as text");
    }

    /// <summary>The DLL native scan: whole strings only, ASCII and UTF-16, any case, three characters and up.</summary>
    [Test]
    public static void Dll_scan_finds_whole_names()
    {
        var bytes = new List<byte>();
        void Ascii(string s) { bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(s)); bytes.Add(0); }
        Ascii("GetActorValue");
        Ascii("MyScript.Helper");          // inside a longer string: not a registration
        Ascii("JDB");
        if (bytes.Count % 2 == 1) bytes.Add(0);   // wide strings sit on even offsets, as in a real DLL
        bytes.AddRange(System.Text.Encoding.Unicode.GetBytes("WideName")); bytes.AddRange([0, 0]);
        Ascii("ab");
        var wanted = new HashSet<string>(["getactorvalue", "MyScript", "Helper", "JDB", "WideName", "ab", "Missing"], StringComparer.OrdinalIgnoreCase);
        var found = Concord.Core.Deps.SkseDlls.Named(bytes.ToArray(), wanted);
        Assert.Equal("getactorvalue|JDB|WideName", string.Join("|", found.Order(StringComparer.OrdinalIgnoreCase)), "the names held as whole strings");
    }
}
