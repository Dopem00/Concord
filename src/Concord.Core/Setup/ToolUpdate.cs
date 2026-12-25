using Concord.Core.Util;

namespace Concord.Core.Setup;

/// <summary>`concord tools update NAME` and `concord tools back NAME` (0.2.4): a helper program Concord installed itself gets
/// its newer version, or the version before. The new copy is unpacked beside the old one and must start there first; only
/// then the folders change places, and it must start again. Until that moment the old folder is untouched; afterwards it
/// stays as tools\&lt;Label&gt;.kept-before-&lt;time&gt;. A switch that was cut off is undone the next time (Settle). Files the
/// person or the program made in the folder (houseCARL.user.json) go along.</summary>
public static class ToolUpdate
{
    /// <summary>check (what would happen) | none (nothing to do) | done | yours (not Concord's copy) | busy | offline |
    /// failed (nothing changed) | rollback (it did not start; the old one is in use).</summary>
    public static readonly Dictionary<string, int> ExitCodes = new()
    {
        ["check"] = 0, ["none"] = 0, ["done"] = 0, ["busy"] = 3, ["yours"] = 11, ["rollback"] = 13, ["failed"] = 16, ["offline"] = 17,
    };

    public sealed class Result
    {
        public string Format { get; set; } = "concord-tools-update/1";
        public string State { get; set; } = "";
        public string Message { get; set; } = "";
        public bool DryRun { get; set; }
        public string Name { get; set; } = "";
        public string Label { get; set; } = "";
        public string? VersionBefore { get; set; }
        public string? VersionAfter { get; set; }
        /// <summary>Bytes to download.</summary>
        public long Size { get; set; }
        public string? From { get; set; }
        public string? Page { get; set; }
        public string? Destination { get; set; }
        public string? ProgramAfter { get; set; }
        /// <summary>What the new copy said at its start.</summary>
        public string? StartLine { get; set; }
        /// <summary>Where the version before is kept.</summary>
        public string? Kept { get; set; }
        public List<string> Notes { get; set; } = [];
        public int ExitCode => ExitCodes.GetValueOrDefault(State, 1);
    }

    /// <summary>Tests: the free bytes of the disk.</summary>
    public static Func<string, long?>? FreeOverride { get; set; }

    private const long Spare = 50L << 20;

    /// <summary>A reason to stop while the old copy is still untouched.</summary>
    private sealed class StopException(string state, string message) : Exception(message)
    {
        public string State { get; } = state;
    }

    // ---------------- update ----------------

    /// <param name="path">the program file Concord uses now (null: none)</param>
    public static Result Update(string name, string? path, bool dryRun, bool offline = false, string? instance = null, RunLog? log = null)
    {
        var tool = ToolFinder.Get(name);
        var r = Start(tool, path, dryRun);
        if (dryRun) return Look() ?? Answer(r, "check", $"{tool.Label} {r.VersionAfter} ({RunLog.Count(r.Size)} bytes) from {r.From}. You have {r.VersionBefore}. Nothing was downloaded yet");
        return Locked(tool, r, () =>
        {
            if (!offline && path != null && ToolNewer.IsDue(tool.Name) && ToolNewer.Ask([(tool.Name, path)], false) is { State: "failed" } look) r.Notes.Add(look.Message);
            if (Look() is { } no) return no;
            if (offline) return Answer(r, "offline", $"Concord may not use the internet now, so nothing was changed. The new version is here: {r.Page}");
            var entry = Mine(tool, path!);
            var release = ToolNewer.Stored(ToolNewer.SourceOf(tool.Name)!) ?? throw new StopException("failed", "Concord could not read what it noted about the newest version, so nothing was downloaded");
            // the version Concord was tested with: its own list has the sum, GitHub's word is not needed
            if (ToolNewer.NotTheKnown(tool, release))
                throw new StopException("failed", $"The file GitHub offers as {tool.Label} {release.Version} is not the one Concord knows, so it was not downloaded");
            var dest = r.Destination!;
            Free(tool, dest);
            // about as big as the old one when it is unpacked
            Room(release.Size + Bytes(dest));

            var stamp = Stamp();
            var temp = Path.Combine(Incoming, $"{tool.Name}-{stamp}");
            var get = Path.Combine(Incoming, $"get-{tool.Name}-{stamp}");
            try
            {
                ToolInstall.NoLinkedWork();
                Directory.CreateDirectory(get);
                var zip = Path.Combine(get, $"{tool.Label}-{release.Version}.zip");
                try { ToolGet.Download(new(tool.Name, release.Version, release.Url, release.Size, release.Sha256), tool.Label, zip, log ?? new RunLog { Quiet = true }, "GitHub lists"); }
                catch (ToolGet.GetException e) { throw new StopException("failed", e.Message); }
                ToolInstall.WriteZone(zip, $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={release.Url}\r\n");
                var inside = ToolInstall.Inspect(zip, tool.Name, false, true);
                if (inside.State is not ("check" or "nonet" or "update")) throw new StopException("failed", inside.Message);
                Room(inside.Archive.UnpackedBytes + Bytes(dest));
                Directory.CreateDirectory(temp);
                ToolInstall.Unpack(inside, temp, flush: true);
                if (inside.State == "unsafe") throw new StopException("failed", inside.Message);
                var next = new ToolRecord.One
                {
                    Version = release.Version, Source = release.Url, At = DateTime.UtcNow,
                    Program = Path.GetRelativePath(dest, inside.ProgramAfter!), Files = ToolRecord.Scan(temp),
                };
                next.Program = next.Program.Replace('\\', '/');
                Carry(entry.Now, dest, next, temp);
                TryIn(tool, next, temp, instance, r);
                // settings changed while it was tried, by the person or by that start
                r.Notes.AddRange(Carry(entry.Now, dest, next, temp));
                return Switch(tool, r, entry, temp, next, skip: null, instance);
            }
            finally { Clear(temp, get); }
        });

        // null: there is a newer version and Concord may put it in
        Result? Look()
        {
            if (path == null) return Answer(r, "none", $"{tool.Label} is not in use here, so there is nothing to update");
            if (ToolNewer.SourceOf(tool.Name) == null) return Answer(r, "none", $"Concord cannot look up new versions of {tool.Label}. Its own page: {tool.Page}");
            var row = ToolNewer.RowFor(tool, path);
            r.VersionBefore = row?.Version;
            if (row is { Newer: null, BeforeIsNewer: true } && ToolRecord.For(tool)?.Skip != null) return Answer(r, "none", $"You went back from {tool.Label} {row.Before}, so Concord does not offer it again. To use it again: concord tools back {tool.Name}");
            if (row?.Newer is not { } newer)
                return Answer(r, "none", !ToolNewer.Answered(tool.Name) ? $"Concord does not know yet if there is a newer {tool.Label}" : $"There is no newer {tool.Label} than yours{(row.Version != null ? $" ({row.Version})" : "")}");
            (r.VersionAfter, r.Size, r.From, r.Page) = (newer.Version, newer.Size, newer.From, newer.Page);
            return newer.Can ? null : Answer(r, "yours", $"{row.Line} {newer.Why}. Its page: {newer.Page}");
        }
    }

    // ---------------- the version before ----------------

    public static Result Back(string name, string? path, bool dryRun, string? instance = null)
    {
        var tool = ToolFinder.Get(name);
        var r = Start(tool, path, dryRun);
        if (dryRun) return Look() ?? Answer(r, "check", $"{tool.Label} goes from {Named(r.VersionBefore)} to {Named(r.VersionAfter)}. Nothing was changed yet");
        return Locked(tool, r, () =>
        {
            if (Look() is { } no) return no;
            var entry = Mine(tool, path!);
            var dest = r.Destination!;
            var before = entry.Before!;
            var kept = Path.Combine(ToolFinder.ToolsDir, before.Folder);
            if (Linked(kept) || !ToolRecord.Unchanged(before.Was, kept, quick: false))
                throw new StopException("failed", $"The kept copy in tools\\{before.Folder} is not as Concord left it, so Concord does not use it.");
            Free(tool, dest);
            Room(Bytes(kept) + Bytes(dest));
            var temp = Path.Combine(Incoming, $"{tool.Name}-{Stamp()}");
            try
            {
                ToolInstall.NoLinkedWork();
                CopyAll(kept, temp);
                Carry(entry.Now, dest, before.Was, temp);
                var today = true;
                string? keep = null;
                try { TryIn(tool, before.Was, temp, instance, r); }
                catch (StopException)
                {
                    // today's settings may be too new for it: the ones it had
                    ToolInstall.Delete(temp);
                    CopyAll(kept, temp);
                    TryIn(tool, before.Was, temp, instance, r);
                    today = false;
                    r.Notes.Add($"It did not start with today's settings, so it has the ones from before the update. Today's are in the kept copy");
                    keep = "the settings that the older version did not start with";
                }
                if (today) r.Notes.AddRange(Carry(entry.Now, dest, before.Was, temp));
                var older = ToolNewer.Number(before.Was.Version) is { } a && ToolNewer.Number(entry.Now.Version) is { } b && a < b;
                return Switch(tool, r, entry, temp, before.Was, skip: older ? entry.Now.Version : null, instance, keep);
            }
            finally { Clear(temp); }
        });

        Result? Look()
        {
            var row = path == null ? null : ToolNewer.RowFor(tool, path);
            r.VersionBefore = row?.Version;
            if (row?.Before == null) return Answer(r, "none", $"Concord keeps no other version of {tool.Label}, so there is nothing to go back to");
            r.VersionAfter = row.Before;
            return null;
        }
    }

    private static string Named(string? version) => version is { Length: > 0 } ? version : "the other version";

    // ---------------- the switch ----------------

    /// <summary>temp has started once. From the first record on, a stop at any point is undone by Settle.</summary>
    private static Result Switch(ToolFinder.Tool tool, Result r, ToolRecord.Entry was, string temp, ToolRecord.One next, string? skip, string? instance, string? keep = null)
    {
        var dest = r.Destination!;
        var stamp = Stamp();
        var pending = new ToolRecord.Switching { Old = $"{tool.Label}.old-{stamp}", Kept = $"{tool.Label}.kept-before-{stamp}" };
        var old = Path.Combine(ToolFinder.ToolsDir, pending.Old);
        var kept = Path.Combine(ToolFinder.ToolsDir, pending.Kept);
        Free(tool, dest);
        // from here to the end Stop waits: a half-made switch is worse than a few seconds more
        Cancel.Check();
        using var noStop = Cancel.Hold();
        pending.New = new() { Version = next.Version, Program = next.Program, Files = ToolRecord.Scan(temp) };
        // the person's own program files stay in the old copy, so that copy is never thrown away later
        var own = Directory.EnumerateFiles(dest, "*", SearchOption.AllDirectories)
            .Where(f => ToolRecord.IsProgram(f) && !was.Now.Files.ContainsKey(Path.GetRelativePath(dest, f).Replace('\\', '/')))
            .Select(f => Path.GetFileName(f)).ToList();
        if (keep != null) own.Insert(0, keep);
        var hold = was.Hold.Where(h => Directory.Exists(Path.Combine(ToolFinder.ToolsDir, h.Key))).ToDictionary(h => h.Key, h => h.Value);
        var drop = was.Drop.Where(d => Directory.Exists(Path.Combine(ToolFinder.ToolsDir, d))).ToList();
        var begun = new ToolRecord.Entry { Now = was.Now, Before = was.Before, Skip = was.Skip, Hold = hold, Drop = drop, Pending = pending };
        try { ToolRecord.Save(tool, begun); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StopException("failed", $"Concord could not write its note about this in {ToolRecord.BookFile} ({First(e)}).");
        }
        var moved = false;
        string? answer = null;
        try
        {
            ToolInstall.FailAt?.Invoke("move-aside");
            Patient(() => Directory.Move(dest, old));
            moved = true;
            ToolInstall.FailAt?.Invoke("move-in");
            // a virus scanner can hold a program that just ran for a moment
            Patient(() => Directory.Move(temp, dest));
            var exe = Path.GetFullPath(Path.Combine(dest, next.Program));
            var (ok, line) = File.Exists(exe) ? ToolInstall.Probe(tool, exe, instance) : (false, Gone);
            if (!ok || !File.Exists(exe)) { answer = ok ? Gone : line; throw new IOException(answer); }
            ToolInstall.FailAt?.Invoke("keep");
            Patient(() => Directory.Move(old, kept));
            ToolRecord.Save(tool, new() { Now = next, Before = new() { Folder = pending.Kept, Was = was.Now }, Skip = skip, Drop = was.Before == null ? drop : [.. drop, was.Before.Folder], Hold = own.Count > 0 ? new(hold) { [pending.Kept] = string.Join(", ", own.Take(3)) + (own.Count > 3 ? " and more" : "") } : hold });
            (r.ProgramAfter, r.StartLine, r.Kept) = (exe, line, kept);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            List<string> done = [];
            var back = Settle(tool, done, begun);
            // the copy that did not work; what a scanner still holds goes the next time (Recover)
            foreach (var f in back ? Directory.GetDirectories(ToolFinder.ToolsDir, tool.Label + ".failed-*") : [])
                try { ToolInstall.Delete(f); }
                catch (Exception d) when (d is IOException or UnauthorizedAccessException) { }
            var now = back ? $"{Named(r.VersionBefore)} is in use as before" : string.Join(". ", done);
            if (!moved) return Answer(r, "busy", $"Another program still uses the files of {tool.Label}: an AI app that has it open, or an antivirus program that is looking through them. Nothing was changed. Wait a minute or close that program, then try again ({First(e)})");
            return answer != null ? Answer(r, "rollback", $"{tool.Label} {Named(r.VersionAfter)} did not start in its place ({answer.TrimEnd('.')}). {now}")
                                  : Answer(r, "failed", $"The change to {tool.Label} {Named(r.VersionAfter)} stopped ({First(e)}). {now}");
        }

        // the new one is in and answered; what follows can only leave a note
        try
        {
            ToolStarted.Passed(tool, r.ProgramAfter, r.StartLine!);
            ToolFinder.Remember(tool.Name, r.ProgramAfter);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { r.Notes.Add($"Concord could not note where the program is ({First(e)}); it finds it again by itself"); }
        if (!next.Program.Equals(was.Now.Program, StringComparison.OrdinalIgnoreCase))
            r.Notes.Add($"The program is in another place now: {r.ProgramAfter}. If you connected an AI app to it, connect it again");
        r.Notes.AddRange(DropOlder(tool, ToolRecord.For(tool)));
        return Answer(r, "done", $"{tool.Label} {Named(r.VersionAfter)} is in use. Concord started it: {r.StartLine}. {Capital(Named(r.VersionBefore))} is kept, so you can go back");
    }

    /// <summary>A switch that did not reach its end is undone: the old folder goes back into its place. Runs first in
    /// ToolInstall.Recover, under the install lock. begun: the switch of this moment; null: one that was cut off earlier, so
    /// the new copy may have been used since. false: it could not be undone now (the words say why).</summary>
    internal static bool Settle(ToolFinder.Tool tool, List<string> done, ToolRecord.Entry? begun = null)
    {
        ToolRecord.Entry? entry;
        try { entry = begun ?? ToolRecord.Read(tool); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!ToolRecord.MovedAside(tool)) return true;
            done.Add($"Concord could not read {ToolRecord.BookFile} ({First(e)}), so it left the folder of {tool.Label} as it is. Close the program that holds that file, or start the PC again, then look at your tools in Concord once more");
            return false;
        }
        if (entry is not { Pending: { } p }) return true;
        var dest = ToolInstall.FolderFor(tool);
        var old = new[] { p.Old, p.Kept }.Select(f => Path.Combine(ToolFinder.ToolsDir, f)).FirstOrDefault(Directory.Exists);
        try
        {
            if (old != null)
            {
                if (begun == null && Directory.Exists(dest))
                {
                    if (p.New != null && Another(tool, p.New, dest))
                    {
                        // unpacked there by the person after the cut: theirs, and Concord's old one stays beside it
                        var aside = SetAside(tool, old);
                        entry.Pending = null;
                        ToolRecord.Save(tool, entry);
                        done.Add($"tools\\{tool.Label} holds a copy that Concord did not put there, so it stays as it is. The copy Concord used before is in {aside}");
                        return true;
                    }
                    if (p.New == null || Touched(p.New, dest))
                    {
                        // noted, then moved, then read: a program that still runs holds the folder, so nothing is copied too early
                        p.Used = $"{tool.Label}.used-{Stamp()}";
                        ToolRecord.Save(tool, entry);
                        Patient(() => Directory.Move(dest, Path.Combine(ToolFinder.ToolsDir, p.Used)));
                    }
                }
                if (Directory.Exists(dest)) Patient(() => Directory.Move(dest, $"{dest}.failed-{Stamp()}"));   // Recover deletes it
                var used = p.Used != "" && Directory.Exists(Path.Combine(ToolFinder.ToolsDir, p.Used));
                ToolInstall.FailAt?.Invoke("bring-back");
                var left = used && p.New != null ? BringBack(p.New, Path.Combine(ToolFinder.ToolsDir, p.Used), old) : [];
                if (left.Count > 0)
                {
                    entry.Hold[p.Used] = string.Join(", ", left.Take(5)) + (left.Count > 5 ? $" and {left.Count - 5} more" : "");
                    ToolRecord.Save(tool, entry);
                }
                ToolInstall.FailAt?.Invoke("old-back");
                Patient(() => Directory.Move(old, dest));
                done.Add($"a change of {tool.Label} did not reach its end: the copy from before is back in tools\\{tool.Label}{(!used ? "" : left.Count == 0 ? ", with what changed since then" : ". Not all that changed since then could come along")}");
            }
            entry.Pending = null;
            ToolRecord.Save(tool, entry);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the folder is back and only the note is old: the next look clears it
            if (old != null && !Directory.Exists(old)) return true;
            done.Add(old == null ? $"Concord could not write {ToolRecord.BookFile} ({First(e)})"
                : $"the copy of {tool.Label} from before is in tools\\{Path.GetFileName(old)} and could not be put back ({First(e)}). Close every program that uses {tool.Label}, then look at your tools in Concord again");
            return false;
        }
    }

    /// <summary>Is the program in dir another one than Concord put there? One that is gone or empty is not.</summary>
    private static bool Another(ToolFinder.Tool tool, ToolRecord.One put, string dir)
    {
        var exe = Path.Combine(dir, put.Program);
        if (!File.Exists(exe)) return ToolFinder.InFolder(dir, tool.Program) != null;
        var another = false;
        try
        {
            Patient(() =>
            {
                using (var s = File.OpenRead(exe)) if (s.ReadByte() <= 0) return;   // empty, or the zeros a power cut leaves
                another = !put.Files.TryGetValue(put.Program, out var piece) || ToolRecord.Sha(exe) != piece.Sha256;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // a scanner blocks it: the folder is only moved aside
        return another;
    }

    /// <summary>Is anything in dir not as Concord put it there? What cannot be read counts too.</summary>
    private static bool Touched(ToolRecord.One put, string dir)
    {
        try { return Changed(put, dir, all: true).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>The files in dir that are not as Concord put them there; Sum "": it cannot be read. all: a folder that cannot
    /// be read is an error and not left out.</summary>
    private static IEnumerable<(string Rel, string Sum, ToolRecord.Piece? Piece, FileInfo File)> Changed(ToolRecord.One put, string dir, bool all = false)
    {
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = !all, AttributesToSkip = 0 }))
        {
            var rel = Path.GetRelativePath(dir, f.FullName).Replace('\\', '/');
            var piece = put.Files.GetValueOrDefault(rel);
            if (piece != null && f.Length == piece.Size && f.LastWriteTimeUtc.Ticks == piece.Ticks) continue;
            var sum = "";
            try { sum = ToolRecord.Sha(f.FullName); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (sum != piece?.Sha256) yield return (rel, sum, piece, f);
        }
    }

    /// <summary>What changed in the new copy since Concord put it there goes into the old one. After a cut it runs once more
    /// from the start: what is there already is left alone. Returns the files that did not come along; dir keeps them.</summary>
    private static List<string> BringBack(ToolRecord.One put, string dir, string old)
    {
        List<string> left = [];
        var patient = true;
        foreach (var (rel, sum, piece, f) in Changed(put, dir))
            try
            {
                if (sum == "") left.Add(rel);
                else if (patient) Patient(() => Bring(rel, sum, piece, f));
                else Bring(rel, sum, piece, f);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                left.Add(rel);
                patient = false;   // a full disk is not free again after each wait
            }
        return left;

        void Bring(string rel, string sum, ToolRecord.Piece? piece, FileInfo f)
        {
            // program files stay in the folder that is kept, and so does what a power cut left empty or what would go through a link
            if (ToolRecord.IsProgram(rel) || piece?.Size > 0 && Empty(f.FullName) || ThroughLink(old, rel))
            {
                left.Add(rel);
                return;
            }
            var target = Path.Combine(old, rel);
            if (File.Exists(target))
            {
                var there = ToolRecord.Sha(target);
                if (there == sum) return;
                if (there != piece?.Sha256) target = Path.Combine(old, Beside(dir, old, rel, sum));
                else CopyOne(target, Path.Combine(old, Beside(dir, old, rel, there, ".before")));   // the new one could be torn
            }
            ToolInstall.FailAt?.Invoke("bring-file");
            CopyOne(f.FullName, target);
        }
    }

    /// <summary>No bytes, or only zeros.</summary>
    private static bool Empty(string file)
    {
        using var s = new BufferedStream(File.OpenRead(file));
        for (int b; (b = s.ReadByte()) >= 0;) if (b != 0) return false;
        return true;
    }

    /// <summary>A free name beside rel in both folders: rel.yours, rel.yours-2 ... One that holds the same is used again.</summary>
    private static string Beside(string from, string to, string rel, string sum, string mark = ".yours")
    {
        for (var n = 1; ; n++)
        {
            var name = rel + mark + (n > 1 ? $"-{n}" : "");
            var taken = new[] { from, to }.Select(d => Path.Combine(d, name)).Where(File.Exists).ToList();
            if (taken.Count == 0 || taken.All(f => ToolRecord.Sha(f) == sum)) return name;
        }
    }

    /// <summary>Only one version before is kept: the others go to the Recycle Bin. One with files of the person's, one Concord
    /// has no note about and one without a Recycle Bin get the name .yours-, which nothing in Concord clears. all: the tool is
    /// removed, so what is left of a cut-off change gets that name too, or it would come back.</summary>
    internal static List<string> DropOlder(ToolFinder.Tool tool, ToolRecord.Entry? entry, bool all = false)
    {
        List<string> notes = [];
        if (entry is not { Pending: null }) return notes;
        foreach (var dir in new[] { "kept-before", "old", "used", "busy-check" }.Take(all ? 4 : 1).SelectMany(m => Directory.GetDirectories(ToolFinder.ToolsDir, $"{tool.Label}.{m}-*")))
        {
            if (entry.Before != null && Path.GetFileName(dir).Equals(entry.Before.Folder, StringComparison.OrdinalIgnoreCase)) continue;
            var why = entry.Hold.TryGetValue(Path.GetFileName(dir), out var what) ? $"because of what is in it: {what}"
                : !entry.Drop.Contains(Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase) ? "because Concord has no note about what is in it"
                : ToolInstall.NoBin(dir) != null ? "because there is no Recycle Bin for it" : null;
            try
            {
                if (why == null) ToolInstall.Recycle(dir);
                else notes.Add($"An older copy stays in {SetAside(tool, dir)}, {why}. Delete it yourself when you like");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { notes.Add($"An older copy stays in {dir} ({First(e)})"); }
        }
        return notes;
    }

    /// <summary>The name nothing in Concord clears or puts back. Returns the new path.</summary>
    private static string SetAside(ToolFinder.Tool tool, string dir)
    {
        var name = Path.GetFileName(dir)[(tool.Label.Length + 1)..];
        foreach (var mark in new[] { "kept-before-", "old-", "used-", "busy-check-" })
            if (name.StartsWith(mark, StringComparison.OrdinalIgnoreCase)) { name = name[mark.Length..]; break; }
        var first = Path.Combine(ToolFinder.ToolsDir, $"{tool.Label}.yours-{name}");
        var stays = first;
        for (var n = 2; Directory.Exists(stays); n++) stays = $"{first}-{n}";
        Patient(() => Directory.Move(dir, stays));
        return stays;
    }

    // ---------------- the parts ----------------

    private const string Gone = "its program file disappeared. A virus scanner may have taken it; look into its list of blocked files";

    private static Result Start(ToolFinder.Tool tool, string? path, bool dryRun) =>
        new() { Name = tool.Name, Label = tool.Label, DryRun = dryRun, Destination = ToolInstall.FolderFor(tool), ProgramAfter = path };

    private static Result Answer(Result r, string state, string message)
    {
        (r.State, r.Message) = (state, message);
        return r;
    }

    /// <summary>One lock from the first look to the last rename: no second Concord installs, updates or clears in between.</summary>
    private static Result Locked(ToolFinder.Tool tool, Result r, Func<Result> work)
    {
        if (!Directory.Exists(ToolFinder.ToolsDir)) return Answer(r, "none", $"Concord has not installed {tool.Label}, so there is nothing to change");
        using var held = ToolInstall.TakeLock();
        if (held == null) return Answer(r, "busy", "Another Concord is changing a helper program just now. Wait for it to end, then try again. Nothing was changed");
        try
        {
            r.Notes.AddRange(ToolInstall.Recover(tool));
            return work();
        }
        catch (StopException e) { return Answer(r, e.State, $"{e.Message.TrimEnd('.').Replace(". Nothing was changed", "")}. Nothing was changed"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // a busy check that could not rename the folder back leaves no folder: try once more, then say how it stands
            var back = Directory.Exists(ToolInstall.FolderFor(tool)) ? [] : ToolInstall.Recover(tool);
            return Answer(r, "failed", $"The change of {tool.Label} stopped ({First(e)}). {(back.Count > 0 ? Capital(string.Join(". ", back)) : "Nothing was changed")}");
        }
    }

    private static ToolRecord.Entry Mine(ToolFinder.Tool tool, string path)
    {
        if (ToolNewer.Ours(tool, path, quick: false) is not { } entry)
            throw new StopException("yours", $"The program files of {tool.Label} are not the ones Concord installed, so Concord does not change them.");
        NoLink(ToolInstall.FolderFor(tool));
        return entry;
    }

    internal const string ALink = "is a link or has one inside, so Concord does not change it";

    private static void NoLink(string dir)
    {
        if (Linked(dir)) throw new StopException("yours", $"tools\\{Path.GetFileName(dir)} {ALink}.");
    }

    private static void Free(ToolFinder.Tool tool, string dest)
    {
        if (ToolInstall.Busy(dest) is { } busy) throw new StopException("busy", $"{InUse(tool)} ({busy.TrimEnd('.')})");
    }

    private static string InUse(ToolFinder.Tool tool) => $"{tool.Label} is running (an AI app often keeps it open). Close that program, then try again. Nothing was changed";

    /// <summary>The first start, beside the old copy.</summary>
    private static void TryIn(ToolFinder.Tool tool, ToolRecord.One one, string temp, string? instance, Result r)
    {
        var exe = Path.GetFullPath(Path.Combine(temp, one.Program));
        var (ok, line) = File.Exists(exe) ? ToolInstall.Probe(tool, exe, instance) : (false, Gone);
        if (ok && !File.Exists(exe)) (ok, line) = (false, Gone);
        if (!ok) throw new StopException("rollback", $"{tool.Label} {Named(r.VersionAfter)} did not start: {line.TrimEnd('.')}. {Capital(Named(r.VersionBefore))} is in use as before");
    }

    /// <summary>What the person or the program made in the folder goes into the new copy. A shipped file they changed goes
    /// along when the new version ships the same one as before; else the new one is used and theirs lies beside it.</summary>
    private static List<string> Carry(ToolRecord.One was, string from, ToolRecord.One next, string to)
    {
        List<string> notes = [];
        NoLink(from);   // looked at again each time: a download takes minutes
        foreach (var f in new DirectoryInfo(from).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(from, f.FullName).Replace('\\', '/');
            var shipped = was.Files.GetValueOrDefault(rel);
            var now = next.Files.GetValueOrDefault(rel);
            var same = shipped != null && f.Length == shipped.Size && (f.LastWriteTimeUtc.Ticks == shipped.Ticks || ToolRecord.Sha(f.FullName) == shipped.Sha256);
            if (same && (now != null || !was.FromFolder)) continue;
            if (ToolRecord.IsProgram(rel) || rel.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
            {
                if (shipped == null) notes.Add($"{rel} is a program file that did not come with {Path.GetFileName(from)}. It stays in the kept copy");
                continue;
            }
            var target = Path.Combine(to, rel);
            if (now != null && now.Sha256 != shipped?.Sha256 && now.Sha256 != ToolRecord.Sha(f.FullName))
            {
                target = Path.Combine(to, Beside(from, to, rel, ToolRecord.Sha(f.FullName)));
                notes.Add($"This version brings its own {rel}. Yours is beside it as {Path.GetFileName(target)}");
            }
            CopyOne(f.FullName, target);
        }
        return notes;
    }

    private static void CopyAll(string from, string to)
    {
        foreach (var f in new DirectoryInfo(from).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            Cancel.Check();
            CopyOne(f.FullName, Path.Combine(to, Path.GetRelativePath(from, f.FullName)));
        }
    }

    // on the disk before the switch: a power cut must not leave empty files in the new copy
    private static void CopyOne(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (File.Exists(to)) File.SetAttributes(to, FileAttributes.Normal);
        // under another name first: a cut leaves the old file or the new one, never half of one
        var half = to + ".concord-new";
        if (File.Exists(half)) File.SetAttributes(half, FileAttributes.Normal);
        try
        {
            File.Copy(from, half, true);
            var attributes = File.GetAttributes(half);
            File.SetAttributes(half, FileAttributes.Normal);
            using (var s = new FileStream(half, FileMode.Open, FileAccess.ReadWrite)) s.Flush(true);
            Patient(() => File.Move(half, to, true));
            File.SetAttributes(to, attributes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(half); }
            catch (Exception d) when (d is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Is dir, or a folder in it on the way to rel, a link to another folder?</summary>
    private static bool ThroughLink(string dir, string rel)
    {
        for (var d = Path.GetDirectoryName(Path.Combine(dir, rel)); d != null && d.Length >= dir.Length; d = Path.GetDirectoryName(d))
            if (new DirectoryInfo(d).LinkTarget != null) return true;
        return false;
    }

    internal static bool Linked(string dir) =>
        new DirectoryInfo(dir) is var top && (top.LinkTarget != null ||
        top.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false }).Any(f => f.LinkTarget != null));

    private static long Bytes(string dir) => new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

    private static void Room(long need)
    {
        need += Spare;
        long? free;
        try { free = FreeOverride != null ? FreeOverride(ToolFinder.ToolsDir) : new DriveInfo(Path.GetPathRoot(Path.GetFullPath(ToolFinder.ToolsDir))!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return; }   // a network share: the writing itself will tell
        if (free < need) throw new StopException("failed", $"There is not enough room on the disk: about {need / 1048576:N0} MB are needed, {free / 1048576:N0} MB are free.");
    }

    /// <summary>How often a move that a scanner blocks is tried, 0.2 s apart (tests: fewer).</summary>
    internal static int Tries { get; set; } = 25;

    private static void Patient(Action move) => Util.SafeMove.Patient(move, Tries * 200);

    private static string Incoming => ToolInstall.WorkFolder;

    private static void Clear(params string[] dirs)
    {
        foreach (var d in dirs)
            try { ToolInstall.Delete(d); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // Recover clears it the next time
        try { if (Directory.Exists(Incoming) && !Directory.EnumerateFileSystemEntries(Incoming).Any()) Directory.Delete(Incoming); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static string Stamp() => $"{DateTime.Now:yyyyMMdd-HHmmssfff}-{Environment.ProcessId}";
    private static string First(Exception e) => e.Message.Split('\n')[0].TrimEnd('\r', '.');
    private static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..];
}
