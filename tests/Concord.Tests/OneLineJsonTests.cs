using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>A JSON answer on one line for the window (OneLineJson): the same answer, nothing else changed, and every command
/// has it without knowing of it.</summary>
public static class OneLineJsonTests
{
    [Test]
    public static void The_same_answer_on_one_line()
    {
        var x = new
        {
            Name = "two\nlines, {brackets}, \"quotes\" and   spaces", Path = @"C:\Mods\ü 日本", Empty = new int[0], None = new { },
            Rows = Enumerable.Range(0, 2000).Select(i => new { Id = i, Text = "  indented\r\n    text " + i, Inner = new { Ok = i % 2 == 0, L = new[] { 1, 2, 3 } } }).ToList(),
        };
        var text = JsonSerializer.Serialize(x, Json.Options);
        Assert.True(text.Count(c => c == '\n') > 10_000, "the indented answer has many lines");
        var one = OneLineJson.Join(text)!;
        Assert.True(!one.Contains('\n') && !one.Contains('\r'), "one line");
        Assert.Equal(Json.Serialize(x), JsonSerializer.Serialize(JsonDocument.Parse(one).RootElement, new JsonSerializerOptions { Encoder = Json.Options.Encoder }), "the same values");
        Assert.Equal("[1,2]", OneLineJson.Join("[\n  1,\n  2\n]"), "a list too");
        Assert.Equal("{\"a\": 1}\r\n", OneLineJson.Join("{\r\n  \"a\": 1\r\n}\r\n"), "the line break after the answer stays");
    }

    [Test]
    public static void Every_other_text_stays_as_it_is()
    {
        foreach (var s in new[] { null, "", "{", "[]", "{ }", "[  12.0s] records: 3 of 5\n   more", "{\"a\":1}\n{\"b\":2}\n", "# Report\n\n- [ ] a\n  - b\n", "  {\n  \"a\": 1\n}" })
            Assert.Equal(s, OneLineJson.Join(s), "kept: " + s);
    }

    [Test]
    public static void The_writer_joins_an_answer_and_nothing_else()
    {
        var to = new StringWriter { NewLine = "\n" };
        var w = new OneLineJson(to);
        w.WriteLine("a report\n  with two lines");
        w.WriteLine("{\n  \"a\": 1\n}");
        w.Write("[\n  2\n]" + "\n");
        w.WriteLine();
        w.WriteLine("{0} of {1}", 3, 5);
        w.Write('x');
        w.Flush();
        Assert.Equal("a report\n  with two lines\n{\"a\": 1}\n[2]\n\n3 of 5\nx", to.ToString(), "what comes out");
    }

    /// <summary>The program itself, asked as the window asks and as a console does.</summary>
    [Test]
    public static void The_program_answers_the_window_on_one_line()
    {
        static string Ask(string? json)
        {
            var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "concord.exe"), "symptom list --json")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8,
            };
            psi.Environment["CONCORD_UTF8"] = "1";
            psi.Environment[OneLineJson.Variable] = json;
            using var p = Process.Start(psi)!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return text.TrimEnd();
        }
        var window = Ask("line");
        var console = Ask(null);
        Assert.True(console.Count(c => c == '\n') > 5, "a console still gets it with line breaks: " + console);
        Assert.Equal(0, window.Count(c => c == '\n'), "line breaks in the window's answer");
        Assert.Equal(OneLineJson.Join(console), window, "the same answer");
    }
}
