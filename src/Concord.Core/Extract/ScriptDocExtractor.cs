using System.Text;
using System.Text.RegularExpressions;

namespace Concord.Core.Extract;

/// <summary>The documentation an author wrote into a shipped Papyrus source: free-standing comment blocks (often the
/// API guide - events, factions, how to call it), the comment attached to each function, and every mod event the file
/// names (in comments or code). Frameworks whose functions are native (implemented in a DLL) document their events only
/// here: the compiled script never sends them.</summary>
public sealed record ScriptDoc(string Script, string File, List<string> Blocks, List<FunctionDoc> Functions, List<string> Events);

public sealed record FunctionDoc(string Name, string Signature, string Doc);

public static partial class ScriptDocExtractor
{
    private const int MaxBlock = 6_000, MaxFunctionDoc = 1_500, MaxPerMod = 60_000, MinUseful = 60;

    [GeneratedRegex(@"^\s*Scriptname\s+(\w+)", RegexOptions.IgnoreCase)] private static partial Regex ScriptNameRx();
    [GeneratedRegex(@"^\s*(?:[\w\[\]]+\s+)?(Function|Event)\s+(\w+)\s*\(", RegexOptions.IgnoreCase)] private static partial Regex FunctionRx();
    [GeneratedRegex(@"\b(?:RegisterForModEvent|SendModEvent|UnregisterForModEvent)\s*\(\s*""([^""]+)""", RegexOptions.IgnoreCase)] private static partial Regex EventCallRx();
    [GeneratedRegex(@"\beventName\b\s*[:=]\s*""([^""]+)""", RegexOptions.IgnoreCase)] private static partial Regex EventNameRx();
    // "- LeashFramework_OnLeash: sent when ..." - an identifier with an underscore opening a list item in a comment
    [GeneratedRegex(@"^\s*[-*]\s*`?([A-Za-z][A-Za-z0-9]*_[A-Za-z0-9_]+)`?\s*[:(-]", RegexOptions.Multiline)] private static partial Regex EventListRx();

    public static List<ScriptDoc> Extract(IEnumerable<OwnFile> files)
    {
        var docs = new List<ScriptDoc>();
        var total = 0;
        foreach (var f in files.Where(f => f.Rel.EndsWith(".psc") && f.Rel.Contains("source")).OrderBy(f => f.Rel, StringComparer.Ordinal))
        {
            if (f.Size > 2_000_000 || total > MaxPerMod) continue;
            string text;
            try { text = ExtractContext.ReadText(f.Full); } catch (IOException) { continue; }
            var doc = Parse(text, f.Rel);
            if (doc == null) continue;
            docs.Add(doc);
            total += doc.Blocks.Sum(b => b.Length) + doc.Functions.Sum(x => x.Doc.Length);
        }
        return docs;
    }

    /// <summary>Null when the file documents nothing worth showing (no comment block of a useful size, no function doc,
    /// no named event).</summary>
    public static ScriptDoc? Parse(string text, string file)
    {
        var lines = text.Replace("\r", "").Split('\n');
        string? script = null;
        var blocks = new List<string>();
        var functions = new List<FunctionDoc>();
        var events = new SortedSet<string>(StringComparer.Ordinal);
        var pending = new StringBuilder();   // the comment just read (attaches to the next function)
        var pendingGap = false;              // a blank line came after it: it is free-standing, not a function's doc
        var inBlock = false;
        var block = new StringBuilder();
        string? lastFunction = null, lastSignature = null;
        var braceDoc = (StringBuilder?)null; // "{ ... }" doc right after a signature

        void FlushPending(bool toBlocks)
        {
            var s = pending.ToString().Trim();
            pending.Clear();
            pendingGap = false;
            if (toBlocks && s.Length >= MinUseful) blocks.Add(Cap(s, MaxBlock));
        }
        // a new comment after a gap starts a new piece of documentation
        void StartComment() { if (pendingGap) FlushPending(true); }

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (inBlock)
            {
                var end = line.IndexOf("/;", StringComparison.Ordinal);
                if (end >= 0) { block.AppendLine(line[..end]); inBlock = false; pending.Append(block); block.Clear(); continue; }
                block.AppendLine(line);
                continue;
            }
            if (braceDoc != null)
            {
                var close = line.IndexOf('}');
                if (close >= 0)
                {
                    braceDoc.AppendLine(line[..close].Trim());
                    AddFunctionDoc(braceDoc.ToString());
                    braceDoc = null;
                }
                else braceDoc.AppendLine(line.Trim());
                continue;
            }
            var t = line.Trim();
            if (script == null && ScriptNameRx().Match(t) is { Success: true } sn) { script = sn.Groups[1].Value; continue; }
            if (t.StartsWith(";/", StringComparison.Ordinal))
            {
                // a block comment right after another one is separate documentation
                if (pending.Length > 0) FlushPending(true);
                var rest = t[2..];
                var end = rest.IndexOf("/;", StringComparison.Ordinal);
                if (end >= 0) { pending.AppendLine(rest[..end]); continue; }
                inBlock = true;
                block.AppendLine(rest);
                continue;
            }
            if (t.StartsWith(';')) { StartComment(); pending.AppendLine(t.TrimStart(';').Trim()); continue; }
            if (t.StartsWith('{') && lastFunction != null && functions.All(x => x.Name != lastFunction))
            {
                var close = t.IndexOf('}');
                if (close >= 0) AddFunctionDoc(t[1..close]);
                else braceDoc = new StringBuilder(t[1..]).AppendLine();
                continue;
            }
            if (FunctionRx().Match(t) is { Success: true } fm)
            {
                lastFunction = fm.Groups[2].Value;
                lastSignature = StripComment(t);
                if (pendingGap) FlushPending(true);
                var s = pending.ToString().Trim();
                pending.Clear();
                if (s.Length > 0) functions.Add(new FunctionDoc(lastFunction, lastSignature, Cap(s, MaxFunctionDoc)));
                continue;
            }
            if (t.Length == 0) { if (pending.Length > 0) pendingGap = true; continue; }
            // code that is not a function start: a comment above it was a free-standing block
            FlushPending(true);
        }
        FlushPending(true);

        foreach (Match m in EventCallRx().Matches(text)) events.Add(m.Groups[1].Value);
        foreach (Match m in EventNameRx().Matches(text)) events.Add(m.Groups[1].Value);
        foreach (var b in blocks.Concat(functions.Select(x => x.Doc)))
            foreach (Match m in EventListRx().Matches(b))
                if (LooksLikeEvent(m.Groups[1].Value)) events.Add(m.Groups[1].Value);

        if (blocks.Count == 0 && functions.Count == 0 && events.Count == 0) return null;
        return new ScriptDoc(script ?? Path.GetFileNameWithoutExtension(file), file, blocks, functions, events.ToList());

        void AddFunctionDoc(string doc)
        {
            doc = doc.Trim();
            if (doc.Length > 0 && lastFunction != null) functions.Add(new FunctionDoc(lastFunction, lastSignature ?? lastFunction, Cap(doc, MaxFunctionDoc)));
        }
    }

    /// <summary>A mod event name as authors write them: "Prefix_OnSomething", "dhlp-Suspend" style names come from
    /// RegisterForModEvent / SendModEvent calls instead.</summary>
    private static bool LooksLikeEvent(string s) =>
        s.Length is > 4 and < 80 && Regex.IsMatch(s, @"_(On|Event|Start|Stop|End|Begin)[A-Z_]|_On[A-Z]") ;

    private static string StripComment(string line)
    {
        var inStr = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"' && (i == 0 || line[i - 1] != '\\')) inStr = !inStr;
            if (!inStr && line[i] == ';') return line[..i].TrimEnd();
        }
        return line;
    }

    private static string Cap(string s, int n) => s.Length <= n ? s : s[..n] + " …";
}
