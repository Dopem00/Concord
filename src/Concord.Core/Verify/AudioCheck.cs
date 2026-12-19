using System.Text;
using Concord.Core.Formats;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>A sound file the game may not play. Level: bad (malformed, or a WAV codec other than PCM - "if a WAV file has
/// a codec other than PCM, Skyrim might not be able to read it properly", UESP) | odd (PCM, but not what the game's own
/// files are: a bit depth other than 16, more than two channels, an unusual rate). Leads for audio crashes
/// (XAudio2_7.dll), not verdicts.</summary>
public sealed record AudioFinding(string Mod, string File, string Level, string What);

public sealed record AudioReport(string Taken, int Checked, int SkippedArchived, Dictionary<string, int> ByKind,
    List<AudioFinding> Findings, List<string> Notes);

/// <summary>The sound files of the list's mods (the copies the game loads), by their headers alone: WAV (RIFF WAVE, its
/// fmt chunk), XWM (RIFF XWMA, a WMA tag), FUZ (FUZE: lip data, then an XWM). Loose files read the first bytes; a WAV
/// or XWM in an archive is read whole; a FUZ in an archive only up to its XWM's header.</summary>
public static class AudioCheck
{
    private static readonly int[] UsualRates = [8000, 11025, 16000, 22050, 24000, 32000, 44100, 48000];

    public static string FileFor(Work.Workspace ws) => Path.Combine(ws.StateDir, "audio.json");

    public static AudioReport Run(VirtualData data)
    {
        var findings = new System.Collections.Concurrent.ConcurrentBag<AudioFinding>();
        var kinds = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        int checkedFiles = 0, skipped = 0;
        var work = data.Files.Where(kv => Path.GetExtension(kv.Key) is ".wav" or ".xwm" or ".fuz" && kv.Value.Count > 0 &&
                                          kv.Value[^1].Layer != VirtualData.GameLayer)
            .Select(kv => (Rel: kv.Key, Prov: kv.Value[^1])).ToList();
        var archives = new System.Collections.Concurrent.ConcurrentDictionary<string, Bsa>(StringComparer.OrdinalIgnoreCase);
        Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, x =>
        {
            var ext = Path.GetExtension(x.Rel);
            byte[] head;
            try
            {
                if (x.Prov.Loose)
                {
                    using var fs = new FileStream(x.Prov.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (ext == ".fuz")
                    {
                        // FUZE, version, lip size, lip data, then the XWM
                        var fh = new byte[12];
                        if (fs.Read(fh, 0, 12) < 12 || Encoding.ASCII.GetString(fh, 0, 4) != "FUZE")
                        { Add("bad", "not a FUZ file (no FUZE header)"); return; }
                        fs.Seek(12 + BitConverter.ToUInt32(fh, 8), SeekOrigin.Begin);
                    }
                    head = new byte[4096];
                    head = head[..fs.Read(head, 0, head.Length)];
                }
                else
                {
                    var bsa = archives.GetOrAdd(x.Prov.FullPath, Bsa.Open);
                    var entry = bsa.Find(x.Prov.Archive!) ?? throw new InvalidDataException("not in archive");
                    if (ext == ".fuz")
                    {
                        // the FUZE header says how much lip data comes before the XWM: read up to the XWM's header only
                        var fh = bsa.ReadHead(entry, 12);
                        if (fh.Length < 12 || Encoding.ASCII.GetString(fh, 0, 4) != "FUZE") { Add("bad", "not a FUZ file (no FUZE header)"); return; }
                        var start = 12 + (int)BitConverter.ToUInt32(fh, 8);
                        var all = bsa.ReadHead(entry, start + 4096);
                        head = all.Length > start ? all[start..] : [];
                    }
                    else head = bsa.Read(entry);
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Add("bad", "cannot be read: " + e.Message.Split('\n')[0]);
                return;
            }
            Interlocked.Increment(ref checkedFiles);
            var (level, what, kind) = Judge(ext, head);
            kinds.AddOrUpdate(kind, 1, (_, n) => n + 1);
            if (level != null) Add(level, what!);

            void Add(string level, string what) => findings.Add(new AudioFinding(x.Prov.Layer, x.Rel, level, what));
        });
        var list = findings.OrderBy(f => f.Level == "bad" ? 0 : 1).ThenBy(f => f.Mod, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.File, StringComparer.Ordinal).ToList();
        return new AudioReport(DateTime.Now.ToString("s"), checkedFiles, skipped, new(kinds), list,
        [
            "leads, not verdicts: the game plays many files that look odd, and a crash names no file",
        ]);
    }

    /// <summary>(level or null, what, kind) from a file's first bytes; for FUZ the bytes start at its XWM.</summary>
    public static (string? Level, string? What, string Kind) Judge(string ext, byte[] b)
    {
        string Tag(int o) => o + 4 <= b.Length ? Encoding.ASCII.GetString(b, o, 4) : "";
        if (Tag(0) != "RIFF") return ("bad", "no RIFF header", ext + " unreadable");
        var form = Tag(8);
        if (ext == ".wav" && form != "WAVE") return ("bad", $"RIFF form '{form}', not WAVE", "wav unreadable");
        if (ext is ".xwm" or ".fuz" && form != "XWMA") return ("bad", $"RIFF form '{form}', not XWMA", ext + " unreadable");
        // the fmt chunk: chunks follow the 12-byte RIFF header, each id + size (padded to even)
        for (var o = 12; o + 8 <= b.Length;)
        {
            var id = Tag(o);
            var size = (int)BitConverter.ToUInt32(b, o + 4);
            if (id == "fmt ")
            {
                if (o + 8 + 16 > b.Length) return ("bad", "fmt chunk cut short", ext + " unreadable");
                int tag = BitConverter.ToUInt16(b, o + 8), channels = BitConverter.ToUInt16(b, o + 10), bits = BitConverter.ToUInt16(b, o + 22);
                var rate = (int)BitConverter.ToUInt32(b, o + 12);
                // WAVE_FORMAT_EXTENSIBLE: the real format is the first two bytes of the sub-format GUID
                var extensible = tag == 0xFFFE && size >= 40 && o + 8 + 26 <= b.Length;
                if (extensible) tag = BitConverter.ToUInt16(b, o + 8 + 24);
                if (ext == ".wav")
                {
                    var name = tag switch { 1 => "PCM", 2 => "MS ADPCM", 3 => "IEEE float", 0x11 => "IMA ADPCM", 0x55 => "MP3", _ => $"codec 0x{tag:X4}" };
                    if (tag != 1) return ("bad", $"WAV codec {name} (the game reads PCM)", $"wav {name}");
                    var odd = new List<string>();
                    if (bits != 16) odd.Add($"{bits}-bit");
                    if (channels is < 1 or > 2) odd.Add($"{channels} channels");
                    if (!UsualRates.Contains(rate)) odd.Add($"{rate} Hz");
                    if (extensible) odd.Add("extensible header");
                    return odd.Count > 0 ? ("odd", $"PCM, {string.Join(", ", odd)} (the game's own files: 16-bit, mono / stereo)", "wav PCM odd")
                                         : (null, null, $"wav PCM {bits}-bit");
                }
                if (tag is not (0x0161 or 0x0162)) return ("bad", $"XWM with format tag 0x{tag:X4}, not WMA (0x0161 / 0x0162)", ext + " not WMA");
                if (channels is < 1 or > 2) return ("odd", $"XWM with {channels} channels", ext + " odd");
                return (null, null, ext + " WMA");
            }
            if (size < 0 || o + 8 + size + (size & 1) <= o) break;
            o += 8 + size + (size & 1);
        }
        return ("bad", "no fmt chunk in the first 4 KB", ext + " unreadable");
    }

    public static string Summary(AudioReport r) =>
        $"sound files: {r.Checked:N0} checked{(r.SkippedArchived > 0 ? $" ({r.SkippedArchived:N0} archived voice files counted, not read)" : "")}; " +
        $"{r.Findings.Count(f => f.Level == "bad"):N0} bad in {r.Findings.Where(f => f.Level == "bad").Select(f => f.Mod).Distinct().Count()} mod(s), " +
        $"{r.Findings.Count(f => f.Level == "odd"):N0} odd in {r.Findings.Where(f => f.Level == "odd").Select(f => f.Mod).Distinct().Count()} mod(s)";

    public static string Render(AudioReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Sound files the game may not play").AppendLine().AppendLine(Summary(r)).AppendLine();
        foreach (var n in r.Notes) sb.AppendLine($"- {n}");
        sb.AppendLine().AppendLine("## By kind").AppendLine();
        foreach (var (k, n) in r.ByKind.OrderBy(kv => kv.Key)) sb.AppendLine($"- {k}: {n:N0}");
        foreach (var level in new[] { "bad", "odd" })
        {
            var mine = r.Findings.Where(f => f.Level == level).ToList();
            sb.AppendLine().AppendLine($"## {level} ({mine.Count})").AppendLine();
            foreach (var g in mine.GroupBy(f => (f.Mod, f.What)).OrderByDescending(g => g.Count()).Take(200))
                sb.AppendLine($"- **{g.Key.Mod}**: {g.Count()} file(s) - {g.Key.What} (e.g. {string.Join(", ", g.Take(3).Select(f => f.File))})");
        }
        return sb.ToString();
    }
}
