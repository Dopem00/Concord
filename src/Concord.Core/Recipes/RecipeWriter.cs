using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Core.Recipes;

/// <summary>One distributor as installed: its DLL (the Data path), the mod whose copy wins, the version read from the
/// DLL's own file-version resource (never SPID's SKSE manifest, which carries the major digit only), and the grammar
/// version Concord carries.</summary>
public sealed record RecipeTool(string Tool, string Name, string Dll, string Corpus, string? Mod, string? Version, string Verdict);

/// <summary>One Concord-owned recipe file in the plan: add | replace | same | remove | blocked (Why), the text before and
/// after (null: none), and the diff in lines.</summary>
public sealed class RecipeFile
{
    public string Rel { get; set; } = "";
    public string Tool { get; set; } = "";
    public string Action { get; set; } = "";
    public string? Why { get; set; }
    public string? Old { get; set; }
    public string? New { get; set; }
    public string? OldHash { get; set; }
    public string? NewHash { get; set; }
    public List<string> Diff { get; set; } = [];
    public List<string> Ids { get; set; } = [];
}

/// <summary>A recipe preview: what the spec file asks for, line by line (or refused, with the reason), the files that
/// result in Concord's own mod folder and the diff of each against what is there. Key: what apply checks it writes
/// exactly this.</summary>
public sealed class RecipePlan
{
    public string Taken { get; set; } = "";
    public string Spec { get; set; } = "";
    public string SpecHash { get; set; } = "";
    public string Mod { get; set; } = "";
    public string ModDir { get; set; } = "";
    public bool ModEnabled { get; set; }
    public bool AllowOverwrite { get; set; }
    public List<RecipeTool> Tools { get; set; } = [];
    public List<RecipeLine> Lines { get; set; } = [];
    public List<RecipeFile> Files { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    public string Key { get; set; } = "";
    public int Refused => Lines.Count(l => l.Refused != null);
    public int ToWrite => Files.Count(f => f.Action is "add" or "replace" or "remove");
}

/// <summary>One file an apply changed: its hash as written (null when removed), the backup of what was there (null: it
/// was new), what it did.</summary>
public sealed record RecipeWritten(string Rel, string Action, string? Hash, string? Backup, string? OldHash);

/// <summary>One apply, kept for undo. SpecText: the recipe file as it was, so "My Concord patches" can plan it again later (null
/// before 0.2.5).</summary>
public sealed record RecipeJournal(string Id, string When, string Mod, string ModDir, bool CreatedDir, bool CreatedMeta, List<RecipeWritten> Files,
    string? LedgerId = null, string? Outcome = null, string? SpecText = null, bool AllowOverwrite = false);

/// <summary>The recipe writer (DESIGN §51 writing half, item 2): a spec file of recipes -> SPID / KID / SkyPatcher lines in
/// one Concord-owned file per mod and tool, inside Concord's own MO2 mod folder (default "Concord - Recipes"). Plan is the
/// dry run (each line built and checked against the bundled grammar and the installed DLL's version, the files' diff);
/// apply writes exactly the plan (MO2 and the game closed), backs up what it replaces, reads every file back and checks
/// it, and logs it in the ledger; undo takes an apply back.</summary>
public static class RecipeWriter
{
    public const string DefaultModFolder = "Concord - Recipes";
    public const string Marker = "Made by Concord recipe";

    /// <summary>The three distributors: tool, name, DLL path in Data, the grammar version bundled (the authoring skills').</summary>
    public static readonly (string Tool, string Name, string Dll, string Corpus)[] Distributors =
    [
        ("spid", "SPID", "SKSE/Plugins/po3_SpellPerkItemDistributor.dll", "7.3.0"),
        ("kid", "KID", "SKSE/Plugins/po3_KeywordItemDistributor.dll", "4.1.0"),
        ("skypatcher", "SkyPatcher", "SKSE/Plugins/SkyPatcher.dll", SkyPatcherVocab.Corpus),
    ];

    public const string TweaksDll = "SKSE/Plugins/po3_Tweaks.dll";
    public const string SkyPatcherIni = "SKSE/Plugins/SkyPatcher.ini";

    /// <summary>A DLL's file version from its Win32 version resource ("7.3.0"), or null (tests put their own here).</summary>
    public static Func<string, string?> FileVersion = path =>
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path);
            return v.FileMajorPart == 0 && v.FileMinorPart == 0 && v.FileBuildPart == 0 ? null
                : $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    };

    public static string Dir(Work.Workspace ws) => Path.Combine(ws.StateDir, "recipes");
    public static string PlanFile(Work.Workspace ws) => Path.Combine(Dir(ws), "plan.json");
    public static string JournalDir(Work.Workspace ws) => Path.Combine(Dir(ws), "journal");

    // ---- what is installed ----

    /// <summary>Each distributor's DLL as the virtual Data folder has it now, with its file version and a verdict.</summary>
    public static List<RecipeTool> ReadTools(VirtualData v)
    {
        var list = new List<RecipeTool>();
        foreach (var (tool, name, dll, corpus) in Distributors)
        {
            var w = v.Winner(dll);
            if (w == null) { list.Add(new(tool, name, dll, corpus, null, null, $"not installed: no {Path.GetFileName(dll)} in the profile")); continue; }
            var version = w.Loose ? FileVersion(w.FullPath) : null;
            var verdict = version == null ? $"{Path.GetFileName(dll)} has no readable file version" : Compare(version, corpus) switch
            {
                < 0 when Major(version) < Major(corpus) => $"{name} {version} is older than the {Major(corpus)}.x grammar Concord carries",
                < 0 => "ok (features newer than it are refused)",
                0 => "ok",
                _ => $"ok; newer than the {corpus} grammar Concord carries: only what {corpus} documents is written",
            };
            list.Add(new(tool, name, dll, corpus, w.Layer, version, verdict));
        }
        return list;
    }

    public static int Major(string v) => int.Parse(v.Split('.')[0], CultureInfo.InvariantCulture);

    public static int Compare(string a, string b)
    {
        int[] P(string s) => s.Split('.').Select(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .Concat([0, 0, 0]).Take(3).ToArray();
        var (x, y) = (P(a), P(b));
        for (var i = 0; i < 3; i++)
            if (x[i] != y[i]) return x[i].CompareTo(y[i]);
        return 0;
    }

    /// <summary>The context recipes are checked against: active plugins, Tweaks, the winning SkyPatcher.ini's keys.</summary>
    public static RecipeContext ContextOf(VirtualData v, IEnumerable<string> activePlugins)
    {
        Dictionary<string, string>? ini = null;
        if (v.Winner(SkyPatcherIni) is { Loose: true } w && File.Exists(w.FullPath))
        {
            ini = new(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in File.ReadAllLines(SkyrimNet.SnFiles.Openable(w.FullPath)))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] is ';' or '#' or '[') continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var val = line[(eq + 1)..];
                var semi = val.IndexOf(';');
                ini[line[..eq].Trim()] = (semi >= 0 ? val[..semi] : val).Trim();
            }
        }
        return new RecipeContext(new HashSet<string>(activePlugins, StringComparer.OrdinalIgnoreCase), v.Winner(TweaksDll) != null, ini);
    }

    // ---- the plan ----

    /// <summary>Reads a spec file: {"mod": "...", "recipes": [{...}, ...]}.</summary>
    public static (string Mod, List<JsonObject> Recipes) ReadSpec(string file)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(File.ReadAllText(file)); }
        catch (System.Text.Json.JsonException e) { throw new InvalidOperationException($"{Path.GetFileName(file)} is not JSON: {e.Message}"); }
        if (root is not JsonObject o) throw new InvalidOperationException("a recipe file is {\"mod\": \"the mod they are for\", \"recipes\": [...]}");
        var mod = o["mod"] is JsonValue mv && mv.GetValueKind() == System.Text.Json.JsonValueKind.String ? mv.GetValue<string>().Trim() : "";
        if (mod.Length == 0) throw new InvalidOperationException("the recipe file has no \"mod\": the mod the recipes are for (it names the files)");
        if (o["recipes"] is not JsonArray arr || arr.Count == 0) throw new InvalidOperationException("the recipe file has no \"recipes\" list");
        var list = new List<JsonObject>();
        foreach (var r in arr)
            list.Add(r as JsonObject ?? throw new InvalidOperationException("every recipe is an object {\"id\": ..., ...}"));
        return (mod, list);
    }

    /// <summary>The plan: every recipe composed and checked (grammar, then the installed version), the files grouped per
    /// tool / record folder, each target looked up in the virtual Data folder (an overwrite-folder or another mod's copy of
    /// the same path blocks it unless allowOverwrite for overwrite), compared with what Concord's folder holds now.
    /// journals: this workspace's applies (a file there is Concord's own only when its hash is one an apply wrote).</summary>
    public static RecipePlan Plan(string specFile, VirtualData v, IReadOnlyList<string> activePlugins, string modDir, bool modEnabled,
        IReadOnlyList<RecipeJournal> journals, bool allowOverwrite, DateTime now)
    {
        var (mod, recipes) = ReadSpec(specFile);
        var safe = RecipeGrammar.SafeMod(mod);
        var ctx = ContextOf(v, activePlugins);
        var tools = ReadTools(v);
        var plan = new RecipePlan
        {
            Taken = now.ToString("s"), Spec = Path.GetFullPath(specFile), SpecHash = HashOf(File.ReadAllBytes(specFile)), Mod = mod,
            ModDir = modDir, ModEnabled = modEnabled, AllowOverwrite = allowOverwrite, Tools = tools,
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in recipes)
        {
            var line = RecipeGrammar.Compose(spec, safe, ctx);
            if (line.Refused == null && line.Id.Length > 0 && !seen.Add(line.Id)) line.Refused = $"the id '{line.Id}' is used twice in the file";
            if (line.Refused == null) Gate(line, tools.First(t => t.Tool == line.Tool));
            plan.Lines.Add(line);
        }
        if (!ctx.Tweaks) plan.Notes.Add("powerofthree's Tweaks is not installed: SkyPatcher lines use Plugin|FormID for records the game keeps no EditorIDs of");
        foreach (var t in tools.Where(t => plan.Lines.Any(l => l.Tool == t.Tool)))
            plan.Notes.Add($"{t.Name}: {(t.Version != null ? t.Version + " (the DLL's file version)" : "no version")}{(t.Mod != null ? $" from '{t.Mod}'" : "")} - {t.Verdict}");

        // the files Concord owns for this mod now: written by an apply that is not undone, and still as written
        var ours = journals.Where(j => j.Outcome == null).SelectMany(j => j.Files).Where(f => f.Hash != null).Select(f => f.Hash!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var targets = plan.Lines.Where(l => l.Refused == null).GroupBy(l => l.File!, StringComparer.OrdinalIgnoreCase).ToList();
        var earlier = journals.Where(j => j.Outcome == null && string.Equals(j.Mod, mod, StringComparison.OrdinalIgnoreCase))
            .SelectMany(j => j.Files).Where(f => f.Hash != null).Select(f => f.Rel).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(rel => targets.All(g => !g.Key.Equals(rel, StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var g in targets)
        {
            var tool = g.First().Tool;
            var text = Render(mod, tool, g.ToList(), tools.First(t => t.Tool == tool));
            var f = Target(g.Key, tool, text, g.Select(l => l.Id).ToList(), v, modDir, ours, allowOverwrite);
            // "Far View" and "Far-View" are one file name
            if (f.OldHash != null && journals.LastOrDefault(j => j.Outcome == null && j.Files.Any(x => x.Rel.Equals(g.Key, StringComparison.OrdinalIgnoreCase))) is { } last &&
                !last.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase))
                Block(f, $"{g.Key} holds the recipes of '{last.Mod}', whose name gives the same file name: write '{mod}' differently in the recipe file");
            plan.Files.Add(f);
        }
        // a file whose recipes are all refused now (a DLL gone, a plugin off) is left as it is, not removed
        var refusedFiles = plan.Lines.Where(l => l.Refused != null && l.File != null).Select(l => l.File!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in earlier)
        {
            var f = Target(rel, ToolOfFile(rel), null, [], v, modDir, ours, allowOverwrite);
            if (f.Action == "remove" && refusedFiles.Contains(rel))
                (f.Action, f.Why, f.Diff) = ("same", "every recipe of this file is refused now: the file Concord wrote earlier is left as it is", []);
            plan.Files.Add(f);
        }
        plan.Key = Hashing.Lines(plan.Files.Select(f => $"{f.Rel}|{f.Action}|{f.OldHash}|{f.NewHash}").Prepend(modDir.ToLowerInvariant()).Prepend(plan.SpecHash));
        return plan;
    }

    private static string ToolOfFile(string rel) =>
        rel.EndsWith("_DISTR.ini", StringComparison.Ordinal) ? "spid" : rel.EndsWith("_KID.ini", StringComparison.Ordinal) ? "kid" : "skypatcher";

    /// <summary>The version gate: the tool installed and readable, its major not older than the grammar's, every dated
    /// feature the line uses not newer than the installed DLL.</summary>
    private static void Gate(RecipeLine line, RecipeTool t)
    {
        if (t.Mod == null) { line.Refused = $"{t.Name} is not installed in this profile (no {Path.GetFileName(t.Dll)}): the line would do nothing"; return; }
        if (t.Version == null) { line.Refused = $"{t.Name}'s version cannot be read from {Path.GetFileName(t.Dll)} (its file version): Concord does not write blind"; return; }
        if (Major(t.Version) < Major(t.Corpus))
        {
            line.Refused = $"{t.Name} {t.Version} is installed; the grammar Concord carries is {t.Corpus} and an older major version may read lines differently";
            return;
        }
        foreach (var (feature, min) in line.Needs)
            if (Compare(t.Version, min) < 0)
            {
                line.Refused = $"uses {feature}, which needs {t.Name} {min}; the installed {Path.GetFileName(t.Dll)} is {t.Version} (its file version), which would skip it silently";
                return;
            }
    }

    /// <summary>A file's whole text: a header (Concord's, not to be edited), then per recipe its id and words as a comment
    /// line and the line itself. No time in it, so an unchanged spec gives the same bytes.</summary>
    public static string Render(string mod, string tool, List<RecipeLine> lines, RecipeTool t)
    {
        var sb = new StringBuilder();
        sb.Append("; Concord recipe file for ").Append(mod.Replace('\n', ' ')).Append(": written by 'concord recipe apply', do not edit by hand\n");
        sb.Append("; (change the recipe file and plan / apply again; 'concord recipe undo' takes it back). ")
          .Append(t.Name).Append(" grammar ").Append(t.Corpus).Append('\n');
        foreach (var l in lines)
        {
            sb.Append('\n');
            sb.Append("; ").Append(l.Id).Append(": ").Append(l.Words.Replace('\n', ' ').Replace('\r', ' ')).Append('\n');
            sb.Append(l.Line).Append('\n');
        }
        return sb.ToString();
    }

    private static RecipeFile Target(string rel, string tool, string? text, List<string> ids, VirtualData v, string modDir, ISet<string> ours, bool allowOverwrite)
    {
        if (Extract.Secrets.IsMask(text)) throw new InvalidDataException(Extract.Secrets.MaskWish);
        var f = new RecipeFile { Rel = rel, Tool = tool, New = text, NewHash = text == null ? null : HashOf(Encoding.UTF8.GetBytes(text)), Ids = ids };
        var target = Paths.Under(modDir, rel) ?? throw new InvalidDataException($"a recipe file leaves the mod folder: {rel}");
        if (File.Exists(target))
        {
            f.Old = File.ReadAllText(target);
            f.OldHash = HashOf(File.ReadAllBytes(target));
        }
        f.Diff = Diff(f.Old, f.New).Select(l => Extract.Secrets.Hide(l)).ToList();
        // who wins this path in the game: another mod, the game's Data or MO2's overwrite folder over Concord's folder
        var others = v.Files.TryGetValue(Paths.Norm(rel), out var provs)
            ? provs.Where(p => !p.Layer.Equals(Path.GetFileName(modDir), StringComparison.OrdinalIgnoreCase)).ToList() : [];
        if (others.FirstOrDefault(p => p.Layer == VirtualData.OverwriteLayer) is not null && !allowOverwrite)
            return Block(f, $"MO2's overwrite folder holds {rel}, and overwrite wins over every mod: Concord's file would not load. Move or delete overwrite's copy, or plan with --allow-overwrite");
        if (others.FirstOrDefault(p => p.Layer != VirtualData.OverwriteLayer) is { } other)
            return Block(f, $"{(other.Layer == VirtualData.GameLayer ? "the game's Data folder" : $"the mod '{other.Layer}'")} ships {rel} too: Concord writes only its own file names");
        if (f.OldHash != null && f.OldHash != f.NewHash && !ours.Contains(f.OldHash))
            return Block(f, $"{rel} in Concord's folder is not as an apply wrote it (edited by hand?): Concord does not overwrite it. Undo or remove it first");
        f.Action = text == null ? (f.OldHash == null ? "same" : "remove") : f.OldHash == null ? "add" : f.OldHash == f.NewHash ? "same" : "replace";
        return f;
    }

    private static RecipeFile Block(RecipeFile f, string why)
    {
        f.Action = "blocked";
        f.Why = why;
        return f;
    }

    /// <summary>The lines removed (-) and added (+), in file order (a longest-common-subsequence diff).</summary>
    public static List<string> Diff(string? oldText, string? newText)
    {
        var a = (oldText ?? "").Split('\n').Where(x => x.Length > 0).ToArray();
        var b = (newText ?? "").Split('\n').Where(x => x.Length > 0).ToArray();
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
            for (var j = b.Length - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var d = new List<string>();
        int x = 0, y = 0;
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && a[x] == b[y]) { x++; y++; }
            else if (y < b.Length && (x == a.Length || lcs[x, y + 1] >= lcs[x + 1, y])) d.Add("+ " + b[y++]);
            else d.Add("- " + a[x++]);
        }
        return d;
    }

    public static string HashOf(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // ---- apply / undo ----

    private static void RefuseWhileRunning(ISet<string> running, string what)
    {
        var busy = Mo2Change.Game.Append("ModOrganizer").Where(running.Contains).ToList();
        if (busy.Count > 0)
            throw new InvalidOperationException($"nothing {what}: {string.Join(", ", busy)} is running. Close MO2 and the game first: MO2 does not see " +
                                                "files written beside it, and the game reads these files only at start");
    }

    /// <summary>Writes the plan's add / replace / remove files: MO2 and the game closed; what is replaced or removed is
    /// backed up first (backupDir); each file is written whole (AtomicFile), read back and checked (its hash, and every
    /// line against its grammar's shape); the journal is saved before each file, so undo can take back even a cut-off
    /// apply. A write or a read-back that fails undoes the apply at once. One ledger entry (kind patch).</summary>
    public static RecipeJournal Apply(RecipePlan plan, string journalFile, string backupDir, string ledgerFile, ISet<string> running, string source, DateTime now)
    {
        RefuseWhileRunning(running, "written");
        if (plan.ToWrite == 0) throw new InvalidOperationException("nothing to write: every file is as the plan wants it already, or blocked");
        var id = Path.GetFileNameWithoutExtension(journalFile);
        var spec = SpecOf(plan);
        var createdDir = !Directory.Exists(plan.ModDir);
        Directory.CreateDirectory(plan.ModDir);
        var meta = Path.Combine(plan.ModDir, "meta.ini");
        var createdMeta = !File.Exists(meta);
        var j = new RecipeJournal(id, now.ToString("s"), plan.Mod, plan.ModDir, createdDir, createdMeta, [], SpecText: spec, AllowOverwrite: plan.AllowOverwrite);
        Json.Write(journalFile, j);
        if (createdMeta)
            AtomicFile.WriteAllText(meta, "[General]\nmodid=0\nversion=" + now.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture) + "\ninstalled=true\n" +
                $"comments={Marker}: SPID / KID / SkyPatcher lines from recipe files, one file per mod and tool, each line commented with its recipe id. Undo with 'concord recipe undo'.\n");
        foreach (var f in plan.Files.Where(f => f.Action is "add" or "replace" or "remove"))
        {
            var target = Paths.Under(plan.ModDir, f.Rel)!;
            string? backup = null;
            if (File.Exists(target))
            {
                backup = Paths.Under(backupDir, f.Rel)!;
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                File.Copy(target, backup, true);
            }
            j.Files.Add(new RecipeWritten(f.Rel, f.Action, f.Action == "remove" ? null : f.NewHash, backup, f.OldHash));
            Json.Write(journalFile, j);
            string? bad;
            try
            {
                if (f.Action == "remove") { File.Delete(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                AtomicFile.WriteAllText(target, f.New!);
                bad = ReadBack(plan, f, target) is { } wrong ? $"it reads back wrong ({wrong})" : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { bad = "it cannot be written: " + e.Message.TrimEnd('.'); }
            if (bad != null)
            {
                var (undone, _) = Undo(j, running);
                Json.Write(journalFile, undone.Outcome == null ? undone : undone with { Outcome = $"undone at once: {bad}" });
                throw new InvalidOperationException($"not written: {f.Rel}: {bad}; {(undone.Outcome != null ? "the apply was taken back" : "some files could not be taken back now, run the undo of this apply")}");
            }
        }
        var written = j.Files.Select(w => Path.Combine(plan.ModDir, w.Rel)).ToList();
        var entry = Ledger.Make("patch",
            $"recipe files for {plan.Mod} in Concord's mod folder '{Path.GetFileName(plan.ModDir)}': " +
            string.Join(", ", j.Files.Select(w => $"{w.Action} {w.Rel}")) + $" ({plan.Lines.Count(l => l.Refused == null)} line(s), apply {id})",
            now, written, j.Files.Select(w => w.OldHash).ToList(), "SPID / KID / SkyPatcher lines from a recipe file, each checked against its grammar", source, backupDir);
        Ledger.Append(ledgerFile, [entry]);
        j = j with { LedgerId = entry.Id };
        Json.Write(journalFile, j);
        return j;
    }

    /// <summary>The recipe file the plan was made from; null when it is not that file any more.</summary>
    private static string? SpecOf(RecipePlan plan) =>
        File.Exists(plan.Spec) && HashOf(File.ReadAllBytes(plan.Spec)) == plan.SpecHash ? File.ReadAllText(plan.Spec) : null;

    /// <summary>The file as written: its hash, and its recipe lines equal to the plan's and each of the grammar's shape.</summary>
    private static string? ReadBack(RecipePlan plan, RecipeFile f, string target)
    {
        var bytes = File.ReadAllBytes(target);
        if (HashOf(bytes) != f.NewHash) return "its bytes differ from what was written";
        var lines = Encoding.UTF8.GetString(bytes).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0 && !l.StartsWith(';')).ToList();
        var want = plan.Lines.Where(l => l.Refused == null && string.Equals(l.File, f.Rel, StringComparison.OrdinalIgnoreCase)).Select(l => l.Line!).ToList();
        if (!lines.SequenceEqual(want)) return $"{lines.Count} line(s) read, {want.Count} planned";
        var type = f.Tool == "skypatcher" ? SkyPatcherVocab.Types.FirstOrDefault(t => f.Rel.StartsWith($"SKSE/Plugins/SkyPatcher/{t.Folder}/", StringComparison.OrdinalIgnoreCase)) : null;
        foreach (var l in lines)
            if (RecipeGrammar.CheckLine(f.Tool, l, type) is { } why) return $"'{l}': {why}";
        return null;
    }

    /// <summary>Takes one apply back, last file first: a file still as written is deleted or its backup put back; a removed
    /// file comes back from its backup; a file changed since is left and named. The folder goes when the apply made it and
    /// only its meta.ini is left. A file that was left keeps the apply open (Outcome stays null): the undo can run again,
    /// and what is back already is passed over. Refused while MO2 or the game runs.</summary>
    public static (RecipeJournal Journal, List<string> Lines) Undo(RecipeJournal j, ISet<string> running)
    {
        RefuseWhileRunning(running, "undone");
        var lines = new List<string>();
        foreach (var f in Enumerable.Reverse(j.Files))
            try { Back(j, f, lines); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { lines.Add($"LEFT (in use or read-only: {e.Message.TrimEnd('.')}): {f.Rel}"); }
        if (j.CreatedDir && Directory.Exists(j.ModDir))
        {
            var left = Directory.EnumerateFiles(j.ModDir, "*", SearchOption.AllDirectories).ToList();
            if (left.All(p => j.CreatedMeta && Path.GetFullPath(p).Equals(Path.GetFullPath(Path.Combine(j.ModDir, "meta.ini")), StringComparison.OrdinalIgnoreCase)))
            {
                Directory.Delete(j.ModDir, true);
                lines.Add($"removed the folder Concord made: {Path.GetFileName(j.ModDir)}");
            }
        }
        return (lines.Any(IsLeft) ? j : j with { Outcome = "undone " + DateTime.Now.ToString("s") }, lines);
    }

    public static bool IsLeft(string line) => line.StartsWith("LEFT", StringComparison.Ordinal);

    private static void Back(RecipeJournal j, RecipeWritten f, List<string> lines)
    {
        var target = Paths.Under(j.ModDir, f.Rel);
        if (target == null) return;
        var now = File.Exists(target) ? HashOf(File.ReadAllBytes(target)) : null;
        // an undo before this one put it back, or the apply stopped before it
        if (now == f.OldHash) { lines.Add(now == null ? $"gone already: {f.Rel}" : $"as before already: {f.Rel}"); return; }
        if (f.Action == "remove")
        {
            if (now != null) { lines.Add($"LEFT (a file is there again): {f.Rel}"); return; }
            if (f.Backup != null && File.Exists(f.Backup))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                AtomicFile.Copy(f.Backup, target);
                lines.Add($"put back: {f.Rel}");
            }
            return;
        }
        if (now == null) { lines.Add($"gone already: {f.Rel}"); return; }
        if (now != f.Hash)
        {
            lines.Add($"LEFT (changed since the apply; SPID rewrites a line it cleans at game start): {f.Rel}");
            return;
        }
        if (f.Backup != null && File.Exists(f.Backup))
        {
            AtomicFile.Copy(f.Backup, target);
            lines.Add($"put back the earlier copy: {f.Rel}");
            return;
        }
        File.Delete(target);
        lines.Add($"removed: {f.Rel}");
        for (var d = Path.GetDirectoryName(target); d != null && d.Length > j.ModDir.Length && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d))
            Directory.Delete(d);
    }

    public static List<(string File, RecipeJournal Journal)> Journals(Work.Workspace ws)
    {
        var dir = JournalDir(ws);
        if (!Directory.Exists(dir)) return [];
        var list = new List<(string, RecipeJournal)>();
        foreach (var f in Directory.GetFiles(dir, "*.json").Order(StringComparer.Ordinal))
            try { if (Json.Read<RecipeJournal>(f) is { } j) list.Add((f, j)); }
            catch (Exception e) when (e is IOException or InvalidDataException) { }
        return list;
    }

    // ---- words ----

    public static string RenderPlan(RecipePlan p)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Recipe preview for {p.Mod}: nothing has changed yet");
        sb.AppendLine();
        sb.AppendLine($"Recipe file: {Path.GetFileName(p.Spec)}. Target: Concord's mod folder '{Path.GetFileName(p.ModDir)}'" +
                      (p.ModEnabled ? " (on in MO2)." : " (not on in MO2 yet: turn it on there after the apply)."));
        sb.AppendLine($"{p.Lines.Count - p.Refused} line(s) written, {p.Refused} refused; {p.ToWrite} file(s) to change.");
        sb.AppendLine();
        sb.AppendLine("## Lines");
        foreach (var l in p.Lines)
        {
            if (l.Refused != null) sb.AppendLine($"- REFUSED {l.Id} ({l.Tool}): {l.Refused}");
            else
            {
                sb.AppendLine($"- {l.Id}: {l.Words}");
                sb.AppendLine($"  `{l.Line}` -> {l.File}");
                foreach (var n in l.Notes) sb.AppendLine($"  note: {n}");
            }
        }
        sb.AppendLine();
        sb.AppendLine("## Files");
        foreach (var f in p.Files)
        {
            sb.AppendLine($"- {f.Action.ToUpperInvariant()} {f.Rel}{(f.Why != null ? ": " + f.Why : "")}");
            foreach (var d in f.Diff.Where(d => !d.StartsWith("+ ;") && !d.StartsWith("- ;"))) sb.AppendLine("      " + d);
        }
        if (p.Notes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Notes");
            foreach (var n in p.Notes) sb.AppendLine("- " + n);
        }
        return sb.ToString();
    }
}
