using YamlDotNet.RepresentationModel;

namespace Concord.Core.Map;

/// <summary>Small, safe edits of the user's rule files (&lt;workspace&gt;\rules\): switch one rule off or back on. Anything
/// else is written by hand (or by Claude with the user) in the same format - see the concord-rules skill.
/// The file is rewritten by the YAML library, so comments in it are not kept; a header says so.</summary>
public static class RuleEdits
{
    private const string Header =
        "# This workspace's changes to Concord's shipped rules (M9). Same format as the shipped file; an entry with an existing\n" +
        "# id changes the fields it gives, off: true switches it off, a new id adds one; why is the reason. Edited by\n" +
        "# 'concord rules off|on' (which rewrites this file - comments are not kept) or by hand. 'concord rules check' validates.\n";

    private static readonly Dictionary<string, string> Key = new()
    {
        ["jobs"] = "jobs", ["ranking"] = "criteria", ["questions"] = "questions", ["general"] = "rules",
    };

    public static string SetOff(Work.Workspace ws, string file, string id, bool off, string? why)
    {
        // the rule must exist before it can be switched off
        if (off)
        {
            var known = file == "general"
                ? RuleOverlay.ShippedGeneral().Any(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                : RuleOverlay.IdsBeforeUser(file, ws).Contains(id);
            if (!known) throw new InvalidOperationException($"{file} has no rule '{id}' ('concord rules show {file}' lists them)");
        }
        Directory.CreateDirectory(RuleOverlay.UserDir(ws));
        var path = Path.Combine(RuleOverlay.UserDir(ws), file + ".yaml");
        var ys = new YamlStream();
        if (File.Exists(path)) ys.Load(new StringReader(File.ReadAllText(path)));
        var root = ys.Documents.Count > 0 && ys.Documents[0].RootNode is YamlMappingNode m ? m : new YamlMappingNode();
        string result;
        if (file == "bridge-guards")
        {
            var guards = Child<YamlMappingNode>(root, "guards");
            var g = guards.Children.TryGetValue(new YamlScalarNode(id), out var n) && n is YamlMappingNode gm ? gm : null;
            if (off)
            {
                if (g == null) guards.Children[new YamlScalarNode(id)] = g = new YamlMappingNode();
                g.Children[new YamlScalarNode("off")] = new YamlScalarNode("true");
                if (why != null) g.Children[new YamlScalarNode("why")] = new YamlScalarNode(why);
                result = $"bridge guard {id} switched off";
            }
            else if (g == null) return $"bridge guard {id} was not switched off here";
            else
            {
                g.Children.Remove(new YamlScalarNode("off"));
                if (g.Children.Keys.OfType<YamlScalarNode>().All(k => k.Value == "why")) guards.Children.Remove(new YamlScalarNode(id));
                result = $"bridge guard {id} back on";
            }
        }
        else
        {
            var list = Child<YamlSequenceNode>(root, Key[file]);
            var entry = list.Children.OfType<YamlMappingNode>().FirstOrDefault(e =>
                e.Children.TryGetValue(new YamlScalarNode("id"), out var v) && v is YamlScalarNode s && string.Equals(s.Value, id, StringComparison.OrdinalIgnoreCase));
            if (off)
            {
                if (entry == null) list.Add(entry = new YamlMappingNode { { "id", id } });
                entry.Children[new YamlScalarNode("off")] = new YamlScalarNode("true");
                if (why != null) entry.Children[new YamlScalarNode("why")] = new YamlScalarNode(why);
                result = $"{file} {id} switched off";
            }
            else if (entry == null) return $"{file} {id} was not switched off here";
            else
            {
                entry.Children.Remove(new YamlScalarNode("off"));
                if (entry.Children.Keys.OfType<YamlScalarNode>().All(k => k.Value is "id" or "why")) list.Children.Remove(entry);
                result = $"{file} {id} back on";
            }
        }
        var sw = new StringWriter();
        new YamlStream(new YamlDocument(root)).Save(sw, assignAnchors: false);
        Concord.Core.Util.AtomicFile.WriteAllText(path, Header + sw.ToString().TrimEnd('.', '\r', '\n', ' ') + "\n");
        return $"{result} -> {path}";
    }

    private static T Child<T>(YamlMappingNode root, string key) where T : YamlNode, new()
    {
        if (root.Children.TryGetValue(new YamlScalarNode(key), out var n) && n is T t) return t;
        var c = new T();
        root.Children[new YamlScalarNode(key)] = c;
        return c;
    }
}
