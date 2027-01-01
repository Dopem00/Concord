using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace Concord.Core.Map;

/// <summary>One difference between the shipped rules and the effective ones. Kind: changed | added | off (the user's,
/// from &lt;workspace&gt;\rules) | extra (Claude's per-modlist addition, from answers\*-extra.yaml) | error (an overlay entry
/// that cannot apply).</summary>
public sealed record RuleChange(string File, string Id, string Kind, List<string> Fields, string? Why);

/// <summary>M9 - user-editable rules. The shipped rule files (rules\ next to concord.exe) are never edited; a workspace
/// keeps the user's own changes in &lt;workspace&gt;\rules\ with the same file names and formats:
///   jobs.yaml / ranking.yaml / questions.yaml - a list under the same key (jobs / criteria / questions); an entry with an
///     id that exists changes only the fields it gives; `off: true` switches the entry off; a new id adds it; `why`
///     records the reason (shown with the change, not part of the rule);
///   bridge-guards.yaml - `defaults:` (replaces the default list when given) and `guards:` (by name: fields to change,
///     off: true, or a new guard);
///   general.yaml - `rules:` entries {id: B11, text, off, why} change or switch off a general rule; a new id (a section
///     letter that exists + a number no rule has) adds one to that section.
/// Order: shipped, then Claude's per-modlist additions (answers\jobs-extra.yaml, answers\questions-extra.yaml - whole
/// entries by id), then the user's changes. Every stage reads the effective set.</summary>
public static class RuleOverlay
{
    public static readonly string[] Files = ["general", "jobs", "ranking", "questions", "bridge-guards"];

    public static string UserDir(Work.Workspace ws) => Path.Combine(ws.Root, "rules");

    private static readonly Dictionary<string, string> ListKey = new() { ["jobs"] = "jobs", ["ranking"] = "criteria", ["questions"] = "questions" };
    private static readonly HashSet<string> Meta = ["id", "off", "why"];

    /// <summary>The effective text of a YAML rule file (jobs | ranking | questions | bridge-guards) and its changes.</summary>
    public static (string Text, List<RuleChange> Changes) Yaml(string file, Work.Workspace? ws)
    {
        var shippedText = File.ReadAllText(Path.Combine(Rules.Dir(), file + ".yaml"));
        var changes = new List<RuleChange>();
        if (ws == null) return (shippedText, changes);
        var root = Load(shippedText, file);
        if (file == "bridge-guards") MergeGuards(root, ws, changes);
        else
        {
            var key = ListKey[file];
            var list = Seq(root, key);
            // Claude's per-modlist additions replace whole entries by id
            var extra = file switch { "jobs" => Path.Combine(ws.AnswersDir, "jobs-extra.yaml"), "questions" => Path.Combine(ws.AnswersDir, "questions-extra.yaml"), _ => null };
            if (extra != null && File.Exists(extra))
                foreach (var e in Seq(Load(File.ReadAllText(extra), extra), key).Children.OfType<YamlMappingNode>())
                {
                    var id = Str(e, "id");
                    if (id == null) continue;
                    var at = Index(list, id);
                    if (at >= 0) list.Children[at] = e; else list.Children.Add(e);
                    changes.Add(new RuleChange(file, id, "extra", [], "added for this modlist (" + Path.GetFileName(extra) + ")"));
                }
            var user = Path.Combine(UserDir(ws), file + ".yaml");
            if (File.Exists(user))
                foreach (var u in Seq(Load(File.ReadAllText(user), user), key).Children.OfType<YamlMappingNode>())
                    Apply(list, u, file, changes);
        }
        var sw = new StringWriter();
        new YamlStream(new YamlDocument(root)).Save(sw, assignAnchors: false);
        return (sw.ToString().TrimEnd('.', '\r', '\n', ' ') + "\n", changes);
    }

    /// <summary>The ids a YAML rule file has before the user's own changes: shipped plus Claude's per-modlist additions.</summary>
    public static HashSet<string> IdsBeforeUser(string file, Work.Workspace ws)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (file == "bridge-guards")
        {
            var root = Load(File.ReadAllText(Path.Combine(Rules.Dir(), "bridge-guards.yaml")), "bridge-guards");
            if (root.Children.TryGetValue(new YamlScalarNode("guards"), out var g) && g is YamlMappingNode gm)
                foreach (var k in gm.Children.Keys.OfType<YamlScalarNode>()) ids.Add(k.Value!);
            return ids;
        }
        var key = ListKey[file];
        void Add(string text, string name)
        {
            foreach (var e in Seq(Load(text, name), key).Children.OfType<YamlMappingNode>())
                if (Str(e, "id") is { } id) ids.Add(id);
        }
        Add(File.ReadAllText(Path.Combine(Rules.Dir(), file + ".yaml")), file);
        var extra = file switch { "jobs" => Path.Combine(ws.AnswersDir, "jobs-extra.yaml"), "questions" => Path.Combine(ws.AnswersDir, "questions-extra.yaml"), _ => null };
        if (extra != null && File.Exists(extra)) Add(File.ReadAllText(extra), extra);
        return ids;
    }

    /// <summary>One user entry onto the list: change the fields it gives, switch it off, or add it.</summary>
    private static void Apply(YamlSequenceNode list, YamlMappingNode u, string file, List<RuleChange> changes)
    {
        var id = Str(u, "id");
        var why = Str(u, "why");
        if (id == null) { changes.Add(new RuleChange(file, "?", "error", [], "an entry without an id")); return; }
        var at = Index(list, id);
        var off = Str(u, "off") is { } o && o.Equals("true", StringComparison.OrdinalIgnoreCase);
        if (off)
        {
            if (at < 0) { changes.Add(new RuleChange(file, id, "error", [], "off: no entry has this id")); return; }
            list.Children.RemoveAt(at);
            changes.Add(new RuleChange(file, id, "off", [], why));
            return;
        }
        var fields = u.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value!).Where(k => !Meta.Contains(k)).ToList();
        if (at < 0)
        {
            var copy = new YamlMappingNode();
            foreach (var (k, v) in u.Children)
                if (k is YamlScalarNode ks && ks.Value is not ("off" or "why")) copy.Add(k, v);
            list.Children.Add(copy);
            changes.Add(new RuleChange(file, id, "added", fields, why));
            return;
        }
        var target = (YamlMappingNode)list.Children[at];
        foreach (var f in fields) target.Children[new YamlScalarNode(f)] = u.Children[new YamlScalarNode(f)];
        changes.Add(new RuleChange(file, id, "changed", fields, why));
    }

    private static void MergeGuards(YamlMappingNode root, Work.Workspace ws, List<RuleChange> changes)
    {
        var user = Path.Combine(UserDir(ws), "bridge-guards.yaml");
        if (!File.Exists(user)) return;
        var u = Load(File.ReadAllText(user), user);
        var guards = root.Children.TryGetValue(new YamlScalarNode("guards"), out var g) && g is YamlMappingNode gm ? gm : new YamlMappingNode();
        var defaults = root.Children.TryGetValue(new YamlScalarNode("defaults"), out var d) && d is YamlSequenceNode ds ? ds : new YamlSequenceNode();
        if (u.Children.TryGetValue(new YamlScalarNode("defaults"), out var ud) && ud is YamlSequenceNode uds)
        {
            root.Children[new YamlScalarNode("defaults")] = uds;
            defaults = uds;
            changes.Add(new RuleChange("bridge-guards", "defaults", "changed", ["defaults"], Str(u, "why")));
        }
        if (u.Children.TryGetValue(new YamlScalarNode("guards"), out var ug) && ug is YamlMappingNode ugm)
            foreach (var (k, v) in ugm.Children)
            {
                if (k is not YamlScalarNode ks || ks.Value == null || v is not YamlMappingNode vm) continue;
                var name = ks.Value;
                var why = Str(vm, "why");
                var exists = guards.Children.ContainsKey(k);
                if (Str(vm, "off") is { } o && o.Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    if (!exists) { changes.Add(new RuleChange("bridge-guards", name, "error", [], "off: no guard has this name")); continue; }
                    guards.Children.Remove(k);
                    foreach (var item in defaults.Children.OfType<YamlScalarNode>().Where(x => x.Value == name).ToList()) defaults.Children.Remove(item);
                    changes.Add(new RuleChange("bridge-guards", name, "off", [], why));
                    continue;
                }
                var fields = vm.Children.Keys.OfType<YamlScalarNode>().Select(x => x.Value!).Where(x => x is not ("off" or "why")).ToList();
                if (!exists)
                {
                    guards.Children[k] = vm;
                    vm.Children.Remove(new YamlScalarNode("why"));
                    changes.Add(new RuleChange("bridge-guards", name, "added", fields, why));
                    continue;
                }
                var target = (YamlMappingNode)guards.Children[k];
                foreach (var f in fields) target.Children[new YamlScalarNode(f)] = vm.Children[new YamlScalarNode(f)];
                changes.Add(new RuleChange("bridge-guards", name, "changed", fields, why));
            }
        foreach (var name in defaults.Children.OfType<YamlScalarNode>().Select(x => x.Value).Where(x => x != null && !guards.Children.ContainsKey(new YamlScalarNode(x))))
            changes.Add(new RuleChange("bridge-guards", name!, "error", [], "in defaults but no such guard"));
    }

    // ---------------------------------------------------------------- general rules (markdown)

    public sealed record GeneralRule(string Id, string Section, int Number, string Text);

    private static readonly Regex Section = new(@"^## ([A-Z])\. (.*)$");
    private static readonly Regex Item = new(@"^(\d+)\. (.*)$");

    /// <summary>The shipped general rules, by id (section letter + number: "B11").</summary>
    public static List<GeneralRule> ShippedGeneral()
    {
        var list = new List<GeneralRule>();
        string? sec = null;
        foreach (var line in File.ReadAllLines(Path.Combine(Rules.Dir(), "general.md")))
        {
            if (Section.Match(line) is { Success: true } s) { sec = s.Groups[1].Value; continue; }
            if (sec != null && Item.Match(line) is { Success: true } m)
                list.Add(new GeneralRule(sec + m.Groups[1].Value, sec, int.Parse(m.Groups[1].Value), m.Groups[2].Value));
            else if (sec != null && list.Count > 0 && line.StartsWith("    ") && list[^1].Section == sec)
                list[^1] = list[^1] with { Text = list[^1].Text + "\n" + line };
        }
        return list;
    }

    /// <summary>The effective general rules as markdown (the shipped document, the user's changes in place and marked).</summary>
    public static (string Text, List<RuleChange> Changes) General(Work.Workspace? ws)
    {
        var lines = File.ReadAllLines(Path.Combine(Rules.Dir(), "general.md")).ToList();
        var changes = new List<RuleChange>();
        var user = ws == null ? null : Path.Combine(UserDir(ws), "general.yaml");
        if (user == null || !File.Exists(user)) return (string.Join("\n", lines) + "\n", changes);
        var shipped = ShippedGeneral();
        var byId = shipped.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        var numbers = shipped.Select(r => r.Number).ToHashSet();
        var sections = shipped.Select(r => r.Section).ToHashSet();
        var edits = new Dictionary<string, (string? Text, bool Off, string? Why)>(StringComparer.OrdinalIgnoreCase);
        var added = new List<(string Section, int Number, string Text, string? Why, string Id)>();
        foreach (var u in Seq(Load(File.ReadAllText(user), user), "rules").Children.OfType<YamlMappingNode>())
        {
            var id = Str(u, "id") ?? "";
            var why = Str(u, "why");
            var off = Str(u, "off") is { } o && o.Equals("true", StringComparison.OrdinalIgnoreCase);
            var text = Str(u, "text");
            var m = Regex.Match(id, @"^([A-Z])(\d+)$");
            if (!m.Success) { changes.Add(new RuleChange("general", id, "error", [], "id is a section letter and a number (B11)")); continue; }
            if (byId.ContainsKey(id))
            {
                if (!off && string.IsNullOrWhiteSpace(text)) { changes.Add(new RuleChange("general", id, "error", [], "a change needs text (or off: true)")); continue; }
                edits[id] = (text, off, why);
                changes.Add(new RuleChange("general", id, off ? "off" : "changed", off ? [] : ["text"], why));
            }
            else if (off) changes.Add(new RuleChange("general", id, "error", [], "off: no rule has this id"));
            else if (!sections.Contains(m.Groups[1].Value)) changes.Add(new RuleChange("general", id, "error", [], $"there is no section {m.Groups[1].Value}"));
            else if (numbers.Contains(int.Parse(m.Groups[2].Value))) changes.Add(new RuleChange("general", id, "error", [], $"number {m.Groups[2].Value} is taken by rule {shipped.First(r => r.Number == int.Parse(m.Groups[2].Value)).Id} - rule numbers are global"));
            else if (string.IsNullOrWhiteSpace(text)) changes.Add(new RuleChange("general", id, "error", [], "a new rule needs text"));
            else { added.Add((m.Groups[1].Value, int.Parse(m.Groups[2].Value), text!, why, id)); changes.Add(new RuleChange("general", id, "added", ["text"], why)); }
        }
        var outp = new List<string> { "<!-- Effective general rules: the shipped rules with this workspace's changes (" + user + "). -->" };
        string? sec = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (Section.Match(line) is { Success: true } s)
            {
                if (sec != null) outp.AddRange(Added(sec));
                sec = s.Groups[1].Value;
                outp.Add(line);
                continue;
            }
            if (sec != null && Item.Match(line) is { Success: true } m && edits.TryGetValue(sec + m.Groups[1].Value, out var e))
            {
                // skip the shipped rule's continuation lines
                while (i + 1 < lines.Count && lines[i + 1].StartsWith("    ")) i++;
                outp.Add(e.Off
                    ? $"{m.Groups[1].Value}. ~~{FirstWords(m.Groups[2].Value)}~~ *(switched off in this workspace{(e.Why != null ? ": " + e.Why : "")})*"
                    : $"{m.Groups[1].Value}. {Indent(e.Text!)} *(changed in this workspace{(e.Why != null ? ": " + e.Why : "")})*");
                continue;
            }
            outp.Add(line);
        }
        if (sec != null) outp.AddRange(Added(sec));
        return (string.Join("\n", outp) + "\n", changes);

        IEnumerable<string> Added(string section) =>
            added.Where(a => a.Section == section).OrderBy(a => a.Number)
                .Select(a => $"{a.Number}. {Indent(a.Text)} *(added in this workspace{(a.Why != null ? ": " + a.Why : "")})*");
    }

    private static string Indent(string text) => string.Join("\n    ", text.Trim().Split('\n').Select(l => l.Trim()));

    private static string FirstWords(string s) => s.Length > 90 ? s[..90] + "..." : s;

    // ---------------------------------------------------------------- all changes

    /// <summary>Every difference in every rule file, for 'concord rules status'.</summary>
    public static List<RuleChange> AllChanges(Work.Workspace ws)
    {
        var all = new List<RuleChange>();
        foreach (var f in Files)
        {
            try { all.AddRange(f == "general" ? General(ws).Changes : Yaml(f, ws).Changes); }
            catch (Exception e) when (e is YamlDotNet.Core.YamlException or InvalidDataException)
            { all.Add(new RuleChange(f, "?", "error", [], e.Message)); }
        }
        return all;
    }

    /// <summary>Writes the effective rule set to &lt;workspace&gt;\state\rules\ (general.md and the YAML files) and a summary
    /// CHANGES.md; returns the folder.</summary>
    public static string WriteEffective(Work.Workspace ws)
    {
        var dir = Path.Combine(ws.StateDir, "rules");
        Directory.CreateDirectory(dir);
        var changes = new List<RuleChange>();
        var (g, gc) = General(ws);
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "general.md"), g);
        changes.AddRange(gc);
        foreach (var f in Files.Where(f => f != "general"))
        {
            var (t, c) = Yaml(f, ws);
            var header = c.Count == 0 ? "" : "# Effective file: the shipped rules with this workspace's changes:\n" +
                string.Concat(c.Select(x => $"#   {x.Kind,-8} {x.Id}{(x.Fields.Count > 0 ? " (" + string.Join(", ", x.Fields) + ")" : "")}{(x.Why != null ? " - " + x.Why : "")}\n"));
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, f + ".yaml"), header + t);
            changes.AddRange(c);
        }
        var sb = new StringBuilder($"# Effective rules - {DateTime.Now:yyyy-MM-dd HH:mm}\n\nShipped rules: {Rules.Dir()}. This workspace's changes: {UserDir(ws)}.\n\n");
        if (changes.Count == 0) sb.AppendLine("No changes: the shipped rules apply as they are.");
        foreach (var grp in changes.GroupBy(c => c.File))
        {
            sb.AppendLine($"## {grp.Key}");
            foreach (var c in grp) sb.AppendLine($"- **{c.Kind}** {c.Id}{(c.Fields.Count > 0 ? " (" + string.Join(", ", c.Fields) + ")" : "")}{(c.Why != null ? " - " + c.Why : "")}");
            sb.AppendLine();
        }
        Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "CHANGES.md"), sb.ToString());
        return dir;
    }

    // ---------------------------------------------------------------- YAML helpers

    private static YamlMappingNode Load(string text, string name)
    {
        var ys = new YamlStream();
        try { ys.Load(new StringReader(text)); }
        catch (YamlDotNet.Core.YamlException e) { throw new InvalidDataException($"{name}: {e.Message}"); }
        return ys.Documents.Count > 0 && ys.Documents[0].RootNode is YamlMappingNode m ? m : new YamlMappingNode();
    }

    private static YamlSequenceNode Seq(YamlMappingNode root, string key)
    {
        if (root.Children.TryGetValue(new YamlScalarNode(key), out var n) && n is YamlSequenceNode s) return s;
        var seq = new YamlSequenceNode();
        root.Children[new YamlScalarNode(key)] = seq;
        return seq;
    }

    private static int Index(YamlSequenceNode list, string id)
    {
        for (var i = 0; i < list.Children.Count; i++)
            if (list.Children[i] is YamlMappingNode m && string.Equals(Str(m, "id"), id, StringComparison.Ordinal)) return i;
        return -1;
    }

    private static string? Str(YamlMappingNode m, string key) =>
        m.Children.TryGetValue(new YamlScalarNode(key), out var v) && v is YamlScalarNode s ? s.Value : null;
}
