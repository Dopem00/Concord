using System.Text;

namespace Concord.Core.Verify;

/// <summary>One change Concord itself makes to an MO2 profile's lists (ROADMAP 2.3): a mod or plugin turned on or off, or
/// moved next to another one. Lines = what it does in plain words; Files = the new bytes of each list it changes;
/// Warnings = what the user should know before saying yes (a plugin other ticked plugins need, a master moved among
/// regular plugins).</summary>
public sealed class Mo2EditPlan
{
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public string Action { get; set; } = "";
    public string? Anchor { get; set; }
    public List<string> Lines { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    /// <summary>"The game will not start then: A.esp needs B.esp.": the change leaves a ticked plugin without a master. Null: it does not.</summary>
    public string? WontStart { get; set; }
    public List<string> Changes { get; set; } = [];
    /// <summary>Each list the plan writes, by its sha256 when the plan read it: Apply refuses (and rolls back) when the
    /// list is no longer that file, so a plan never writes over an edit made after it.</summary>
    public Dictionary<string, string> Source { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, byte[]> Files { get; set; } = [];
}

/// <summary>A finished MO2 change as 'mo2 changes' lists it: undo works while the lists still hold what the change
/// wrote (After), so an undo never throws away a later edit.</summary>
public sealed record Mo2ChangeRow(string Id, string Started, string Reason, string Holder, string? Outcome, string BackupDir, bool CanUndo, string Why);

/// <summary>Concord's own writes to modlist.txt / plugins.txt / loadorder.txt (mo2 set, mo2 undo), each inside the safe
/// change window (Mo2Change: lock, backup, check, ledger) and only while MO2 and the game are closed: MO2 rewrites the
/// lists when it exits or refreshes, so a write beside a running MO2 is lost or undone. The files are edited line by line
/// as bytes: every line Concord does not touch stays byte for byte as it was (encoding, BOM, line ends).</summary>
public static partial class Mo2Edit
{
    /// <summary>A list file as lines of bytes, each with its own line end; Bom = the file started with a UTF-8 BOM.</summary>
    private sealed class RawList
    {
        public bool Bom;
        public List<byte[]> Lines = [];
        /// <summary>The sha256 of the bytes read (lower-case hex, as Ledger.Sha256).</summary>
        public string? Sha;
        public string NewLine = "\r\n";

        public static RawList Read(string path)
        {
            var r = new RawList();
            if (!File.Exists(path)) return r;
            var b = File.ReadAllBytes(path);
            r.Sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b)).ToLowerInvariant();
            var start = 0;
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) { r.Bom = true; start = 3; }
            var crlf = false;
            var lf = false;
            for (var i = start; i < b.Length; i++)
            {
                if (b[i] != '\n') continue;
                if (i > start && b[i - 1] == '\r') crlf = true; else lf = true;
                r.Lines.Add(b[start..(i + 1)]);
                start = i + 1;
            }
            if (start < b.Length) r.Lines.Add(b[start..]);
            r.NewLine = lf && !crlf ? "\n" : "\r\n";
            return r;
        }

        public static string Text(byte[] line) => Util.ListText.Decode(line).TrimEnd('\r', '\n');

        /// <summary>The line with a line end (a last line without one gets the file's).</summary>
        public byte[] Ended(byte[] line) => line.Length > 0 && line[^1] == '\n' ? line : [.. line, .. Encoding.ASCII.GetBytes(NewLine)];

        public byte[] Bytes()
        {
            var ms = new MemoryStream();
            if (Bom) ms.Write([0xEF, 0xBB, 0xBF]);
            foreach (var l in Lines) ms.Write(l);
            return ms.ToArray();
        }

        public int Find(Func<string, bool> match)
        {
            for (var i = 0; i < Lines.Count; i++)
                if (match(Text(Lines[i]))) return i;
            return -1;
        }

        /// <summary>Moves line i to just before (after=false) or just after (after=true) line anchor.</summary>
        public void Move(int i, int anchor, bool after)
        {
            var line = Ended(Lines[i]);
            // the line that was last may have had no line end: the new last line keeps the file ending as it did
            var wasLast = i == Lines.Count - 1;
            Lines.RemoveAt(i);
            if (wasLast && Lines.Count > 0 && Lines[^1] is var prev && (prev.Length == 0 || prev[^1] != '\n')) Lines[^1] = Ended(prev);
            if (i < anchor) anchor--;
            Insert(anchor, after, line);
        }

        /// <summary>Puts a line just before (after=false) or just after (after=true) line anchor.</summary>
        public void Insert(int anchor, bool after, byte[] line)
        {
            line = Ended(line);
            var at = after ? anchor + 1 : anchor;
            if (at > 0 && at == Lines.Count && Lines[^1] is var last && (last.Length == 0 || last[^1] != '\n')) Lines[^1] = Ended(last);
            Lines.Insert(at, line);
        }

        /// <summary>Puts mark in place of the drop bytes at a place of line i. The rest stays as bytes: a name in the
        /// Windows code page is not UTF-8 and would not come back whole from text.</summary>
        public void SetMark(int i, int at, int drop, string mark) =>
            Lines[i] = [.. Lines[i][..at], .. Encoding.ASCII.GetBytes(mark), .. Lines[i][(at + drop)..]];
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string ModName(string text) => text.Length > 1 && text[0] is '+' or '-' or '*' ? text[1..].Trim() : "";

    private static string? PluginName(string text)
    {
        var t = text.TrimStart('﻿').Trim();
        if (t.Length == 0 || t.StartsWith('#')) return null;
        return t.StartsWith('*') ? t[1..].Trim() : t;
    }

    private static bool IsMaster(string plugin) => Path.GetExtension(plugin).Equals(".esm", StringComparison.OrdinalIgnoreCase);

    /// <summary>What one change would do, with the new bytes of the lists it touches; refused (InvalidOperationException,
    /// in plain words) when the name is not in the list, the change is not one MO2 allows, or nothing would change.
    /// kind: mod | plugin. on: true / false to turn on / off; else a move: after = it loads after (wins over) the anchor,
    /// before = it loads before (loses to) it. mastersOf: a plugin's masters (null = not known), for the warnings;
    /// pluginsOfMod: the plugin files a mod folder holds; elsewhere: where the game still finds one with the mod off
    /// (PlanWithPlugins), null = nowhere; gameMasters: what the game loads by itself (VirtualData.GameMasters), null = the five.</summary>
    public static Mo2EditPlan Plan(string profileDir, string kind, string name, bool? on, string? before, string? after,
        Func<string, IReadOnlyList<string>?>? mastersOf = null, Func<string, IReadOnlyList<string>>? pluginsOfMod = null, Func<string, string?>? elsewhere = null,
        IReadOnlyCollection<string>? gameMasters = null)
    {
        if (kind is not ("mod" or "plugin")) throw new InvalidOperationException($"'{kind}': say mod or plugin");
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException($"name the {kind}");
        var moves = (before != null ? 1 : 0) + (after != null ? 1 : 0);
        if ((on != null ? 1 : 0) + moves != 1)
            throw new InvalidOperationException("one change at a time: turn it on, turn it off, or move it before or after another " + kind);
        var anchor = before ?? after;
        var p = new Mo2EditPlan { Kind = kind, Name = name.Trim(), Action = on == true ? "on" : on == false ? "off" : after != null ? "after" : "before", Anchor = anchor?.Trim() };
        if (anchor != null && Same(anchor, name)) throw new InvalidOperationException($"\"{name}\" cannot move next to itself");
        return kind == "mod" ? PlanMod(profileDir, p, on, after != null, mastersOf, pluginsOfMod, elsewhere) : PlanPlugin(profileDir, p, on, after != null, mastersOf, gameMasters ?? HcCheck.BaseMasters);
    }

    private static InvalidOperationException Already(string mod, bool on) => new($"the mod \"{mod}\" is already {(on ? "on" : "off")}: nothing to change");

    /// <param name="maySit">a mod whose tick box is right already is no refusal: its plugins may still change</param>
    private static Mo2EditPlan PlanMod(string profileDir, Mo2EditPlan p, bool? on, bool after, Func<string, IReadOnlyList<string>?>? mastersOf,
        Func<string, IReadOnlyList<string>>? pluginsOfMod, Func<string, string?>? elsewhere = null, bool maySit = false)
    {
        var file = Path.Combine(profileDir, "modlist.txt");
        if (!File.Exists(file)) throw new InvalidOperationException($"no modlist.txt in {profileDir}: not an MO2 profile folder");
        var list = RawList.Read(file);
        var i = list.Find(t => Same(ModName(t), p.Name));
        if (i < 0) throw new InvalidOperationException($"no mod \"{p.Name}\" in this profile's mod list (the name as MO2's left pane shows it)");
        var text = RawList.Text(list.Lines[i]);
        p.Name = ModName(text);
        var separator = p.Name.EndsWith("_separator", StringComparison.OrdinalIgnoreCase);
        if (on != null)
        {
            if (text[0] == '*') throw new InvalidOperationException($"\"{p.Name}\" is not managed by MO2 (game DLC or Creation Club content): it cannot be turned on or off here");
            if (separator) throw new InvalidOperationException($"\"{p.Name}\" is a separator (a heading in MO2's left pane), not a mod");
            if (text[0] == (on.Value ? '+' : '-'))
            {
                if (!maySit) throw Already(p.Name, on.Value);
                p.Lines.Add($"The mod \"{p.Name}\" is {(on.Value ? "on" : "off")} already.");
                return p;
            }
            list.SetMark(i, 0, 1, on.Value ? "+" : "-");
            p.Lines.Add($"Turn the mod \"{p.Name}\" {(on.Value ? "on" : "off")} (its tick box in MO2's left pane).");
            p.Changes.Add("modlist.txt");
            var plugins = pluginsOfMod?.Invoke(p.Name) ?? [];
            if (!on.Value && plugins.Count > 0)
            {
                var ticked = TickedPlugins(profileDir);
                var stay = plugins.Where(x => ticked.Contains(x) && elsewhere?.Invoke(x) != null).ToList();
                foreach (var x in stay) p.Lines.Add(Stays(x, elsewhere!(x)!));
                var gone = plugins.Where(x => ticked.Contains(x) && !stay.Contains(x)).ToList();
                if (gone.Count > 0)
                {
                    p.Warnings.Add($"Its plugin{(gone.Count > 1 ? "s" : "")} {Names(gone)} {(gone.Count > 1 ? "are" : "is")} ticked: the game will not find {(gone.Count > 1 ? "them" : "it")} while the mod is off, and MO2 unticks {(gone.Count > 1 ? "them" : "it")} when it next starts.");
                    var needs = Dependents(ticked, gone, mastersOf);
                    p.WontStart = WontStart(needs, gone, mastersOf);
                    if (needs.Count > 0) p.Warnings.Insert(0, $"These ticked plugins need {(gone.Count > 1 ? "them" : "it")} as a master, and the game will not start without {(gone.Count > 1 ? "them" : "it")}: {Names(needs)}.");
                }
            }
            if (on.Value && plugins.Count > 0)
                p.Lines.Add($"Its plugin{(plugins.Count > 1 ? "s" : "")} ({Names(plugins)}) {(plugins.Count > 1 ? "are" : "is")} not ticked by this: tick {(plugins.Count > 1 ? "them" : "it")} next (mo2 set --plugin NAME --on).");
        }
        else
        {
            var a = list.Find(t => Same(ModName(t), p.Anchor!));
            if (a < 0) throw new InvalidOperationException($"no mod \"{p.Anchor}\" in this profile's mod list to move next to");
            p.Anchor = ModName(RawList.Text(list.Lines[a]));
            // modlist.txt lists the highest priority first: winning over the anchor = the line above it in the file,
            // which MO2's left pane shows just BELOW the anchor
            if (after ? i == a - 1 : i == a + 1) throw new InvalidOperationException($"\"{p.Name}\" is already right {(after ? "below" : "above")} \"{p.Anchor}\" in MO2's left pane: nothing to change");
            list.Move(i, a, after: !after);
            p.Lines.Add(after
                ? $"Move the mod \"{p.Name}\" to just below \"{p.Anchor}\" in MO2's left pane: where both have the same file, \"{p.Name}\" wins."
                : $"Move the mod \"{p.Name}\" to just above \"{p.Anchor}\" in MO2's left pane: where both have the same file, \"{p.Anchor}\" wins.");
            if (separator) p.Lines.Add("It is a separator: only the heading moves, not the mods under it.");
            p.Changes.Add("modlist.txt");
        }
        p.Files["modlist.txt"] = list.Bytes();
        p.Source["modlist.txt"] = list.Sha!;
        return p;
    }

    private static Mo2EditPlan PlanPlugin(string profileDir, Mo2EditPlan p, bool? on, bool after, Func<string, IReadOnlyList<string>?>? mastersOf, IReadOnlyCollection<string> gameMasters)
    {
        var file = Path.Combine(profileDir, "plugins.txt");
        if (!File.Exists(file)) throw new InvalidOperationException($"no plugins.txt in {profileDir}: not an MO2 profile folder, or MO2 has not written it yet");
        var list = RawList.Read(file);
        var i = list.Find(t => PluginName(t) is { } n && Same(n, p.Name));
        if (i < 0)
            throw new InvalidOperationException(gameMasters.Any(m => Same(m, p.Name))
                ? $"\"{p.Name}\" is a game master: the game always loads it first, so it cannot be turned off or moved"
                : $"no plugin \"{p.Name}\" in this profile's plugins.txt (the file name as MO2's right pane shows it)");
        var text = RawList.Text(list.Lines[i]).TrimStart('﻿').Trim();
        p.Name = PluginName(text)!;
        var ticked = text.StartsWith('*');
        if (on != null)
        {
            if (ticked == on.Value) throw new InvalidOperationException($"the plugin \"{p.Name}\" is already {(on.Value ? "ticked" : "unticked")}: nothing to change");
            var raw = list.Lines[i];
            var lead = 0;
            while (raw[lead] is (byte)' ' or (byte)'\t' or 0xEF) lead += raw[lead] == 0xEF ? 3 : 1; // EF BB BF: a second BOM
            list.SetMark(i, lead, on.Value ? 0 : 1, on.Value ? "*" : "");
            p.Lines.Add($"{(on.Value ? "Tick" : "Untick")} the plugin \"{p.Name}\" (its tick box in MO2's right pane).");
            p.Changes.Add("plugins.txt");
            var tickedNow = TickedPlugins(profileDir);
            if (!on.Value && Dependents(tickedNow, [p.Name], mastersOf) is { Count: > 0 } needs && (p.WontStart = WontStart(needs, [p.Name], mastersOf)) != null)
                p.Warnings.Add($"These ticked plugins need it as a master, and the game will not start without it: {Names(needs)}.");
            if (on.Value && mastersOf?.Invoke(p.Name) is { } masters)
            {
                var all = Plugins(profileDir).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var missing = masters.Where(m => !tickedNow.Contains(m) && !gameMasters.Contains(m, StringComparer.OrdinalIgnoreCase)
                                                 && !IsImplicit(m, all, mastersOf)).ToList();
                if (missing.Count > 0) p.WontStart = $"The game will not start then: \"{p.Name}\" needs {Names(missing)}, and your list does not load {(missing.Count > 1 ? "them" : "it")}.";
                if (missing.Count > 0) p.Warnings.Add($"It needs {Names(missing)} as {(missing.Count > 1 ? "masters" : "a master")}, and {(missing.Count > 1 ? "they are" : "it is")} not ticked: the game will not start until {(missing.Count > 1 ? "they are" : "it is")}.");
            }
        }
        else
        {
            var a = list.Find(t => PluginName(t) is { } n && Same(n, p.Anchor!));
            if (a < 0) throw new InvalidOperationException($"no plugin \"{p.Anchor}\" in this profile's plugins.txt to move next to");
            p.Anchor = PluginName(RawList.Text(list.Lines[a]))!;
            if (after ? i == a + 1 : i == a - 1) throw new InvalidOperationException($"\"{p.Name}\" already loads right {(after ? "after" : "before")} \"{p.Anchor}\": nothing to change");
            list.Move(i, a, after);
            p.Lines.Add(after
                ? $"Move the plugin \"{p.Name}\" to load right after \"{p.Anchor}\": where both change the same record, \"{p.Name}\" wins."
                : $"Move the plugin \"{p.Name}\" to load right before \"{p.Anchor}\": where both change the same record, \"{p.Anchor}\" wins.");
            p.Changes.Add("plugins.txt");
            if (IsMaster(p.Name) != IsMaster(p.Anchor))
                p.Warnings.Add($"{(IsMaster(p.Name) ? $"\"{p.Name}\"" : $"\"{p.Anchor}\"")} is a master file (.esm): the game loads every master before the regular plugins, whatever this list says, so the move may not change what wins.");
            if (mastersOf?.Invoke(p.Name) is { } masters && !after && masters.Any(m => Same(m, p.Anchor)))
                p.Warnings.Add($"\"{p.Name}\" needs \"{p.Anchor}\" as a master: a plugin must load after its masters.");
            if (mastersOf?.Invoke(p.Anchor) is { } am && after && am.Any(m => Same(m, p.Name)))
                p.Warnings.Add($"\"{p.Anchor}\" needs \"{p.Name}\" as a master: a plugin must load after its masters.");
            var order = Path.Combine(profileDir, "loadorder.txt");
            if (File.Exists(order))
            {
                var lo = RawList.Read(order);
                var li = lo.Find(t => PluginName(t) is { } n && Same(n, p.Name));
                var la = lo.Find(t => PluginName(t) is { } n && Same(n, p.Anchor));
                if (la < 0)
                    p.Warnings.Add($"MO2's loadorder.txt does not name \"{p.Anchor}\", so only plugins.txt changes. Start MO2 afterwards and check that \"{p.Name}\" loads where you want it.");
                else if (li < 0)
                {
                    // MO2 has not listed it there yet: a move in plugins.txt alone could be put back by MO2
                    lo.Insert(la, after, Encoding.UTF8.GetBytes(p.Name));
                    p.Files["loadorder.txt"] = lo.Bytes();
                    p.Source["loadorder.txt"] = lo.Sha!;
                    p.Changes.Add("loadorder.txt");
                    p.Lines.Add($"MO2's loadorder.txt did not name \"{p.Name}\" yet: it is added there at the same place.");
                }
                else if (!(after ? li == la + 1 : li == la - 1))
                {
                    lo.Move(li, la, after);
                    p.Files["loadorder.txt"] = lo.Bytes();
                    p.Source["loadorder.txt"] = lo.Sha!;
                    p.Changes.Add("loadorder.txt");
                }
            }
        }
        p.Files["plugins.txt"] = list.Bytes();
        p.Source["plugins.txt"] = list.Sha!;
        return p;
    }

    /// <summary>A plugin MO2 loads without a plugins.txt line (the game's masters, Creation Club content in the game folder). One without
    /// a file here (mastersOf has no answer) is a Creation the user does not have.</summary>
    private static bool IsImplicit(string plugin, ISet<string> listed, Func<string, IReadOnlyList<string>?> mastersOf) =>
        !listed.Contains(plugin) && (plugin.StartsWith("cc", StringComparison.OrdinalIgnoreCase) || plugin.Equals("_ResourcePack.esl", StringComparison.OrdinalIgnoreCase)) && mastersOf(plugin) != null;

    private static List<string> Plugins(string profileDir) => Mo2Change.ReadPlugins(Path.Combine(profileDir, "plugins.txt")).Select(x => x.Name).ToList();

    private static HashSet<string> TickedPlugins(string profileDir) =>
        Mo2Change.ReadPlugins(Path.Combine(profileDir, "plugins.txt")).Where(x => x.On).Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every ticked plugin that cannot load without these: who needs one of them, then who needs that one, until
    /// nobody new comes (as TakeOut counts them for the page).</summary>
    private static List<string> Dependents(ISet<string> ticked, IReadOnlyList<string> gone, Func<string, IReadOnlyList<string>?>? mastersOf)
    {
        var found = new List<string>();
        if (mastersOf == null) return found;
        var g = gone.ToHashSet(StringComparer.OrdinalIgnoreCase);
        while (ticked.Where(t => !g.Contains(t) && mastersOf(t) is { } m && m.Any(g.Contains)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } more)
        {
            found.AddRange(more);
            g.UnionWith(more);
        }
        return found;
    }

    /// <summary>A plugin of a mod that goes off, but that the game still finds somewhere else.</summary>
    private static string Stays(string plugin, string where) => $"\"{plugin}\" stays ticked: {where} has a plugin of that name too, and the game uses that one then.";

    /// <summary>needs: ticked plugins that stay on; gone: what goes off, of which only the ones they need are named.</summary>
    private static string? WontStart(IReadOnlyList<string> needs, IReadOnlyList<string> gone, Func<string, IReadOnlyList<string>?>? mastersOf) => needs.Count == 0 ? null
        : $"The game will not start then: {Names(needs)} {(needs.Count > 1 ? "need" : "needs")} {Names([.. gone.Where(g => needs.Any(n => mastersOf!(n)!.Any(m => Same(m, g))))])}.";

    private static string Names(IReadOnlyList<string> names) =>
        string.Join(", ", names.Take(8).Select(n => $"\"{n}\"")) + (names.Count > 8 ? $" and {names.Count - 8} more" : "");

    /// <summary>The plan in plain words for the preview (what changes, the warnings, how to undo).</summary>
    public static string Render(Mo2EditPlan p, bool applied, string? id)
    {
        var sb = new StringBuilder(applied ? "# Done\n\n" : "# Preview: nothing has changed yet\n\n");
        foreach (var l in p.Lines) sb.AppendLine("- " + l);
        foreach (var w in p.Warnings) sb.AppendLine("- Note: " + w);
        sb.AppendLine($"- Files: {string.Join(", ", p.Changes)} in the profile folder; every other line stays as it is.");
        sb.AppendLine(applied
            ? $"- Undo: concord mo2 undo {id} (puts the lists back as they were, while nothing else has changed them since)."
            : "- Concord keeps a copy of the lists first and writes the ledger. Undo works only until you open MO2 again. MO2 and the game must be closed.");
        return sb.ToString();
    }

    /// <summary>Applies a plan inside a change window: begin (lock + backup; refused while MO2 or the game runs), the new
    /// list files, check, end (a ledger entry, kind mo2). Each list must still be the file the plan was made from (its
    /// sha256 in the plan against Begin's backup): a list changed since the plan is refused and the window rolled back
    /// before anything is written. A check with errors puts the lists back at once (rollback) and refuses. Returns the finished session (its id is what 'mo2 undo' takes).</summary>
    public static Mo2ChangeSession Apply(Mo2EditPlan p, string stateDir, string backupsRoot, string ledgerFile, string profileDir, string lockFile,
        string holder, string reason, ISet<string> running, string source, DateTime now)
    {
        RefuseWhileRunning(running, "changed");
        var s = Mo2Change.Begin(stateDir, backupsRoot, profileDir, lockFile, holder, reason, 0, running, now);
        // the lists must still be what the plan was made from: the backup's bytes, with the plan's edit on top
        var moved = p.Files.Keys.Where(f => p.Source.GetValueOrDefault(f) is not { } sha || s.Sha.GetValueOrDefault(f) != sha).ToList();
        if (moved.Count > 0)
        {
            Mo2Change.Rollback(stateDir, ledgerFile, s, running, source, now);
            throw new InvalidOperationException($"not changed (the lists are as they were): {string.Join(", ", moved)} changed since the preview " +
                                                "(MO2 or another edit), so the planned edit would overwrite that. Make the preview again and look at it first.");
        }
        try
        {
            Mo2Change.Saw(stateDir, s, p.Files);
            foreach (var (f, bytes) in p.Files) Util.AtomicFile.WriteAllBytes(Path.Combine(profileDir, f), bytes);
        }
        catch (Exception e)
        {
            if (Mo2Change.PutBack(stateDir, ledgerFile, s, running, source, now, e) is var said && said != e) throw said;
            throw;
        }
        var d = Mo2Change.Check(s, running, p.Files);
        if (d.Errors.Count > 0)
        {
            Mo2Change.Rollback(stateDir, ledgerFile, s, running, source, now);
            throw new InvalidOperationException("not changed (the lists are back as they were): " + string.Join("; ", d.Errors));
        }
        Finish(stateDir, () => Mo2Change.End(stateDir, ledgerFile, s, running, source, false, now, p.Files));
        return s;
    }

    /// <summary>The end of a change whose lists are written: when its record cannot be written (a full disk), the words say
    /// that the lists are changed, and how to go on.</summary>
    private static void Finish(string stateDir, Action end)
    {
        try { end(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"The lists are changed, but Concord could not write down that it is done ({e.Message.TrimEnd('.')}). " +
                                  (Mo2Change.Open(stateDir) != null ? "Once that is solved: " + Mo2Change.HowToFinish(stateDir) + ". When the second one refuses because many mods are off now, add --accept to it" : "Nothing more is to do"), e);
        }
    }

    private static void RefuseWhileRunning(ISet<string> running, string what)
    {
        var busy = Mo2Change.Game.Append("ModOrganizer").Where(running.Contains).ToList();
        if (busy.Count > 0)
            throw new InvalidOperationException($"nothing {what}: {string.Join(", ", busy)} is running. Close MO2 and the game first: MO2 rewrites " +
                                                "its lists when it exits or refreshes, so a change made beside it would be lost.");
    }

    /// <summary>Finished change windows, newest first, each with whether 'mo2 undo' can take it back now.</summary>
    public static List<Mo2ChangeRow> Changes(string stateDir)
    {
        var dir = Path.Combine(stateDir, "mo2-changes");
        if (!Directory.Exists(dir)) return [];
        var rows = new List<Mo2ChangeRow>();
        foreach (var f in NewestFirst(stateDir, Directory.GetFiles(dir, "*.json")))
        {
            Mo2ChangeSession? s;
            try { s = Util.Json.Read<Mo2ChangeSession>(f); }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { continue; }
            if (s == null) continue;
            var (ok, why) = InstallQueue.UndoneHalf(stateDir, s) != null ? (true, "the lists are back; its new mod folders are still to move out") : Undoable(s, stateDir);
            rows.Add(new Mo2ChangeRow(s.Id, s.Started, s.Reason, s.Holder, s.Outcome, s.BackupDir, ok, why));
        }
        return rows;
    }

    /// <summary>The changes' files, the last made first. Their names are clock times, so after the clock was set back the ledger
    /// (written line after line) gives the order; a change it does not name keeps the place its name has.</summary>
    private static List<string> NewestFirst(string stateDir, string[] files)
    {
        var l = files.OrderByDescending(x => x, StringComparer.Ordinal).ToList();
        var made = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var e in Ledger.Read(Ledger.FileFor(Path.GetDirectoryName(Path.GetFullPath(stateDir))!), raw: true))
            if (e.Kind == "mo2" && e.Backup is { Length: > 0 } b) made[Path.GetFileName(b)] = made.Count;
        int At(string f) => made.GetValueOrDefault(Path.GetFileNameWithoutExtension(f), -1);
        var slots = Enumerable.Range(0, l.Count).Where(i => At(l[i]) >= 0).ToList();
        foreach (var (slot, f) in slots.Zip(slots.Select(i => l[i]).OrderByDescending(At).ToList())) l[slot] = f;
        return l;
    }

    /// <summary>Can this finished change be undone now: it changed something, its backup is whole, and the lists still
    /// hold what it wrote.</summary>
    public static (bool Ok, string Why) Undoable(Mo2ChangeSession s, string? stateDir = null)
    {
        if (stateDir != null && Work.Workspace.Elsewhere(stateDir, s.ProfileDir, otherMo2Only: true) is { } far) return (false, far);
        if (s.Outcome == "rolled back") return (false, "it was rolled back already");
        if (s.Outcome?.StartsWith("undone", StringComparison.Ordinal) == true) return (false, $"it was {s.Outcome} already");
        if (s.Outcome == "ended (no change)") return (false, "it changed nothing");
        if (s.After.Count == 0) return (false, "made before Concord kept what a change wrote; restore its backup folder by hand (MO2 closed)");
        foreach (var f in Mo2Change.Lists)
        {
            var saved = Path.Combine(s.BackupDir, f);
            if (s.Sha.GetValueOrDefault(f) is { } sha && Ledger.Sha256(saved) != sha) return (false, $"its backup {saved} is missing or changed");
            var live = Path.Combine(s.ProfileDir, f);
            var now = File.Exists(live) ? Ledger.Sha256(live) : null;
            if (now != s.After.GetValueOrDefault(f)) return (false, $"{f} has changed since (MO2 writes its lists again each time it opens): undo would throw that away. Change it back in MO2 instead");
        }
        return (true, "the lists still hold what it wrote");
    }

    /// <summary>Test hook: runs between Undo's first check and its change window (a list changed in that gap).</summary>
    internal static Action? BeforeUndoWindow;

    /// <summary>Takes a finished change back: in a change window of its own (so the undo is in the ledger and can be undone
    /// too), the lists from the change's backup. Refused while MO2 or the game runs, or when the lists changed since.</summary>
    public static (Mo2ChangeSession Undo, List<string> Restored) Undo(string stateDir, string backupsRoot, string ledgerFile, string id, string lockFile,
        string holder, ISet<string> running, string source, DateTime now)
    {
        var file = Path.Combine(stateDir, "mo2-changes", id + ".json");
        var s = File.Exists(file) ? Util.Json.Read<Mo2ChangeSession>(file) : null;
        if (s == null) throw new InvalidOperationException($"no finished MO2 change {id} in this workspace ('concord mo2 changes' lists them)");
        RefuseWhileRunning(running, "undone");
        var (ok, why) = Undoable(s, stateDir);
        if (!ok) throw new InvalidOperationException($"change {id} cannot be undone: {why}");
        BeforeUndoWindow?.Invoke();
        var u = Mo2Change.Begin(stateDir, backupsRoot, s.ProfileDir, lockFile, holder, $"undo {id} ({s.Reason})", 0, running, now);
        // the check above ran before the lock: the lists must still be what the change wrote, by Begin's own backup
        var moved = Mo2Change.Lists.Where(f => u.Sha.GetValueOrDefault(f) != s.After.GetValueOrDefault(f)).ToList();
        if (moved.Count > 0)
        {
            Mo2Change.Rollback(stateDir, ledgerFile, u, running, source, now);
            throw new InvalidOperationException($"change {id} cannot be undone: {string.Join(", ", moved)} changed since " +
                                                "(another change or MO2 itself): undo would throw that away. Nothing was changed.");
        }
        var restored = new List<string>();
        try
        {
            // on record first what is about to be written: a rollback after a stop knows its own lists again
            Mo2Change.Saw(stateDir, u, Mo2Change.Lists.Where(f => s.Sha.GetValueOrDefault(f) != null).ToDictionary(f => f, f => File.ReadAllBytes(Path.Combine(s.BackupDir, f))));
            foreach (var f in Mo2Change.Lists)
            {
                if (s.Sha.GetValueOrDefault(f) == null) continue;
                var live = Path.Combine(s.ProfileDir, f);
                if (Ledger.Sha256(live) == s.Sha[f]) continue;
                Util.AtomicFile.Copy(Path.Combine(s.BackupDir, f), live);
                if (Ledger.Sha256(live) != s.Sha[f]) throw new IOException($"{live} did not read back equal to the backup after the undo");
                restored.Add(f);
            }
        }
        catch (Exception e)
        {
            if (Mo2Change.PutBack(stateDir, ledgerFile, u, running, source, now, e) is var said && said != e) throw said;
            throw;
        }
        var d = Mo2Change.Check(u, running);
        // an undo puts back what the user had: a drop or a short list is what they had before, so it ends over them
        Finish(stateDir, () => Mo2Change.End(stateDir, ledgerFile, u, running, source, accept: d.Errors.Count > 0, now));
        s.Outcome = $"undone ({u.Id})";
        Finish(stateDir, () => Util.Json.Write(file, s));
        return (u, restored);
    }
}
