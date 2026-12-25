using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Core.Util;

/// <summary>Progress lines with elapsed time. Printed (stderr, so stdout stays clean for MCP) and kept for the run log.
/// With --progress jsonl (or CONCORD_PROGRESS=jsonl) each printed line goes to stderr as one JSON object instead (M3):
/// {"step":"records","line":"...","elapsed_s":44.0}, with "done" and "total" when the line counts ("660/1031"); Progress
/// adds counted lines of its own, and the command line adds {"event":"start"|"end",...} around each command. Every line
/// also asks Cancel.Check (M15), so a stop asked for ends a long command at its next line.</summary>
public sealed partial class RunLog
{
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private readonly List<string> _lines = [];
    public bool Quiet { get; init; }
    public IReadOnlyList<string> Lines => _lines;

    /// <summary>JSON progress lines on stderr instead of the plain ones (set per command by the command line).</summary>
    public static bool Jsonl { get; set; }

    /// <summary>The command the progress lines belong to ("extract", "updates plan").</summary>
    public static string Step { get; set; } = "";

    private static readonly Stopwatch Since = Stopwatch.StartNew();
    private static readonly object Out = new();

    private long _lastLine = Environment.TickCount64;

    public void Info(string msg)
    {
        Cancel.Check();
        var line = $"[{_sw.Elapsed.TotalSeconds,7:F1}s] {msg}";
        lock (_lines) _lines.Add(line);
        Interlocked.Exchange(ref _lastLine, Environment.TickCount64);
        if (Quiet) return;
        if (!Jsonl) { Console.Error.WriteLine(line); return; }
        Emit(LineObject(msg, _sw.Elapsed.TotalSeconds));
    }

    /// <summary>A plain progress line a command prints itself (no elapsed prefix): as it is, or as a JSON line in jsonl
    /// mode; asks Cancel.Check either way.</summary>
    public static void Line(string msg)
    {
        Cancel.Check();
        if (!Jsonl) { Console.Error.WriteLine(msg); return; }
        Emit(LineObject(msg, Since.Elapsed.TotalSeconds));
    }

    private static JsonObject LineObject(string msg, double seconds)
    {
        var o = new JsonObject { ["step"] = Step, ["line"] = msg, ["elapsed_s"] = Math.Round(seconds, 1) };
        // while a Meter counts a part, it alone gives the step's count: another line's "x/y" is text only
        if (Volatile.Read(ref _metering) == 0 && Counted().Match(msg) is { Success: true } m && long.TryParse(m.Groups[1].Value.Replace(",", ""), out var done) &&
            long.TryParse(m.Groups[2].Value.Replace(",", ""), out var total) && total > 0 && done <= total)
            (o["done"], o["total"]) = (done, total);
        return o;
    }

    /// <summary>How long a heartbeat waits for another line before it prints its own (a first plugin check of ~3,700
    /// plugins printed nothing for ~12 minutes, 21 Dec): 2 s for the window (jsonl), 5 s for a person in a terminal. 20 s
    /// left the window's line unchanged so long that a working step looked stuck (the owner's 0.2.0 test, 22 Dec).</summary>
    public static TimeSpan HeartbeatEvery => Jsonl ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(5);

    /// <summary>While the returned handle lives, line() is printed whenever nothing else was printed for every
    /// (default HeartbeatEvery), so a long wait shows it is still working and how far it got.</summary>
    public IDisposable Heartbeat(Func<string> line, TimeSpan? every = null) => new Wait(this, line, (long)(every ?? HeartbeatEvery).TotalMilliseconds);

    private sealed class Wait : IDisposable
    {
        private readonly RunLog _log;
        private readonly Func<string> _line;
        private readonly long _gap;
        private readonly Timer _timer;
        private readonly object _gate = new();
        private bool _over;

        internal Wait(RunLog log, Func<string> line, long gap)
        {
            (_log, _line, _gap) = (log, line, gap);
            var tick = Math.Clamp(gap / 4, 10, 1000);
            _timer = new Timer(_ => Beat(), null, tick, tick);
        }

        private bool Silent => Environment.TickCount64 - Interlocked.Read(ref _log._lastLine) >= _gap;

        private void Beat()
        {
            if (!Silent) return;
            // a part being counted says so itself (its own heartbeat): the same news twice read as "records: still working -
            // houseCARL reading quests" under a line that said it already
            if (Volatile.Read(ref Meter._speaker) is { } m && m.Prints) return;
            try
            {
                var text = _line();
                // the timer may still be at work when the wait ends: its line would come after the next step's
                lock (_gate) if (!_over && Silent) _log.Info(text);
            }
            catch (Exception) { Interlocked.Exchange(ref _log._lastLine, Environment.TickCount64); } // a progress line never stops the run
        }

        public void Dispose()
        {
            lock (_gate) _over = true;
            _timer.Dispose();
        }
    }

    public void Warn(string msg) => Info("WARNING: " + msg);

    /// <summary>A counted step of a long command ("what": its part, "houseCARL check parts"): a JSON line in jsonl mode,
    /// nothing otherwise; asks Cancel.Check either way. "part" names the part the count belongs to: the window starts its
    /// count and its time estimate again when it changes.</summary>
    public static void Progress(string what, long done, long total)
    {
        Cancel.Check();
        if (!Jsonl) return;
        Emit(new JsonObject { ["step"] = Step, ["what"] = what, ["part"] = what, ["done"] = done, ["total"] = total, ["elapsed_s"] = Math.Round(Since.Elapsed.TotalSeconds, 1) });
    }

    private static int _metering;

    /// <summary>A counted part of a long step (see Meter): its first line now, then a line at most every
    /// Meter.JsonlEvery (the window) or Meter.PlainEvery (a terminal) as Tick / Set move the count, and a line with
    /// the same count and how long the part has worked whenever nothing was printed for HeartbeatEvery. One part at a time per step: dispose one
    /// before the next starts.</summary>
    public Meter Part(string part, long total, string unit = "") => new(this, part, total, unit);

    /// <summary>Part on log, or on a quiet log when there is none (a helper called without one still counts for the window).</summary>
    public static Meter Counting(RunLog? log, string part, long total, string unit = "") => (log ?? new RunLog { Quiet = true }).Part(part, total, unit);

    /// <summary>The count of one part of a step ("fingerprinting mods", "Nexus page facts"), printed by time, never by
    /// every n items (an every-n line came 4 times in a 4,225-mod part, and the Nexus parts printed nothing for minutes,
    /// 22 Dec). Thread-safe: parallel workers Tick it. Each line reads "part: done/total unit"; in jsonl mode it is a JSON
    /// line with "part", "done" and "total", and only about every PlainEvery one of them goes into the saved run log.</summary>
    public sealed class Meter : IDisposable
    {
        /// <summary>The window's cadence: a counted line about once a second.</summary>
        public static TimeSpan JsonlEvery { get; set; } = TimeSpan.FromSeconds(1);
        /// <summary>A terminal's cadence (and the saved run log's): about one every five seconds.</summary>
        public static TimeSpan PlainEvery { get; set; } = TimeSpan.FromSeconds(5);

        private readonly RunLog _log;
        private readonly Timer _beat;
        private readonly long _started = Environment.TickCount64;
        private readonly object _gate = new();
        private long _done, _total, _shown = -1, _lastEmit, _lastSaved;
        private int _ended, _printed;
        private Func<string>? _also;
        private Func<double?>? _eta;

        public string Name { get; }
        /// <summary>The words after the count ("mods", "MB").</summary>
        public string Unit { get; set; }
        public long Done => Interlocked.Read(ref _done);
        public long Total => Interlocked.Read(ref _total);

        internal Meter(RunLog log, string part, long total, string unit)
        {
            (_log, Name, _total, Unit) = (log, part, Math.Max(0, total), unit);
            Interlocked.Increment(ref _metering);
            Speak();
            // the window: the part's first line now (its count starts again); a terminal: a first line after PlainEvery,
            // so a part done within seconds prints nothing there
            if (Jsonl) Show(force: true);
            else _lastEmit = Environment.TickCount64;
            var tick = (long)Math.Clamp(HeartbeatEvery.TotalMilliseconds / 8, 10, 250);
            _beat = new Timer(_ => Beat(), null, tick, tick);
        }

        /// <summary>n more items done (any thread).</summary>
        public void Tick(long n = 1)
        {
            Interlocked.Add(ref _done, n);
            Show(force: false);
        }

        /// <summary>One item: counted when the handle is disposed, on every way out of the loop body (using var _ = meter.One()).</summary>
        public Item One() => new(this);

        public readonly struct Item(Meter meter) : IDisposable
        {
            public void Dispose() => meter.Tick();
        }

        /// <summary>The count as it is now (a caller that counts itself).</summary>
        public void Set(long done)
        {
            Interlocked.Exchange(ref _done, done);
            Show(force: false);
        }

        /// <summary>A total learnt late or grown (more work found).</summary>
        public void SetTotal(long total) => Interlocked.Exchange(ref _total, Math.Max(0, total));

        /// <summary>Words after the count on every line ("now: Some Mod"; "about 3 min left for this part"), read when a
        /// line is printed.</summary>
        public Meter With(Func<string> also) { _also = also; return this; }

        /// <summary>The part's own time estimate in seconds, when it knows better than its count's rate (the plugin
        /// check's parts run side by side: their count moves in jumps); the window counts it down between lines.</summary>
        public Meter Eta(Func<double?> left) { _eta = left; return this; }

        /// <summary>The line as it would print now, in words a player reads: "fingerprinting mods: 4,222 of 4,225 mods, working
        /// 1 min 05 s"; With's words follow as a sentence of their own (and say the time themselves when they have a better
        /// one).</summary>
        public string Text(bool still = false)
        {
            var (d, t) = (Done, Total);
            var more = "";
            try { more = _also?.Invoke() ?? ""; } catch (Exception) { }
            if (more.Length > 0) more = ". " + char.ToUpperInvariant(more[0]) + more[1..];
            return $"{Name}: {(t > 0 ? $"{Count(d)} of {Count(t)}" : Count(d))}{(Unit.Length > 0 ? " " + Unit : "")}{more}" +
                   (still && !more.Contains("working ", StringComparison.Ordinal) ? $", working {Took(Environment.TickCount64 - _started)}" : "");
        }

        /// <summary>Its lines go somewhere now: to the window (jsonl), or to a terminal when its log is not quiet.</summary>
        internal bool Prints => Volatile.Read(ref _ended) == 0 && (Jsonl || !_log.Quiet);

        private void Beat()
        {
            // one heartbeat at a time: while a line waits to be written (the PC or the console stalled), the timer comes again
            // and again, and each of them printed the same line when the stall ended (62 in one second, 0.2.2)
            if (!Monitor.TryEnter(_beating)) return;
            try { BeatOnce(); }
            finally { Monitor.Exit(_beating); }
        }

        private readonly object _beating = new();

        private void BeatOnce()
        {
            if (Volatile.Read(ref _ended) != 0) return;
            var last = Jsonl ? Interlocked.Read(ref RunLog._lastEmit) : Interlocked.Read(ref _log._lastLine);
            if (Environment.TickCount64 - last < (long)HeartbeatEvery.TotalMilliseconds) return;
            try { Emit(still: true); }
            catch (Exception) { Interlocked.Exchange(ref _log._lastLine, Environment.TickCount64); } // a progress line never stops the run
        }

        private void Show(bool force)
        {
            var now = Environment.TickCount64;
            var every = (long)(Jsonl ? JsonlEvery : PlainEvery).TotalMilliseconds;
            if (!force && now - Interlocked.Read(ref _lastEmit) < every) return;
            lock (_gate)
            {
                if (!force && now - _lastEmit < every) return;
                _lastEmit = now;
            }
            Emit(still: false);
        }

        /// <summary>The part the window shows: one at a time. A part counted while another one is (a folder listing inside
        /// a bigger read that runs beside it) counts silently until the one shown ends, then takes over.</summary>
        internal static Meter? _speaker;

        private bool Speak()
        {
            var now = Volatile.Read(ref _speaker);
            if (now == this) return true;
            if (now != null && Volatile.Read(ref now._ended) == 0) return false;
            return Interlocked.CompareExchange(ref _speaker, this, now) == now;
        }

        private void Emit(bool still)
        {
            Cancel.Check();
            if (!Speak()) return;
            var now = Environment.TickCount64;
            Interlocked.Exchange(ref _lastEmit, now);
            Interlocked.Exchange(ref _shown, Done);
            Interlocked.Exchange(ref _printed, 1);
            var text = Text(still);
            if (!Jsonl)
            {
                // a terminal and the saved run log: about every PlainEvery
                Interlocked.Exchange(ref _lastSaved, now);
                _log.Info(text);
                return;
            }
            Interlocked.Exchange(ref _log._lastLine, now);
            var saved = Interlocked.Read(ref _lastSaved);
            if (saved == 0 || now - saved >= (long)PlainEvery.TotalMilliseconds)
            {
                Interlocked.Exchange(ref _lastSaved, now);
                lock (_log._lines) _log._lines.Add($"[{_log._sw.Elapsed.TotalSeconds,7:F1}s] {text}");
            }
            // a helper's quiet log still counts for the window (jsonl): only a terminal is kept free of its lines
            var o = new JsonObject { ["step"] = Step, ["part"] = Name, ["line"] = text, ["elapsed_s"] = Math.Round(_log._sw.Elapsed.TotalSeconds, 1), ["done"] = Done };
            if (Total > 0) o["total"] = Total;
            try { if (_eta?.Invoke() is { } left) o["eta_s"] = Math.Round(left, 1); } catch (Exception) { }
            RunLog.Emit(o);
        }

        /// <summary>The part ends: its last count is shown once (the window sees it reach its total) and the count is given back.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ended, 1) != 0) return;
            _beat.Dispose();
            // its last count once, where a line of it was printed (a part done quietly in a terminal stays quiet)
            try { if (Done != Interlocked.Read(ref _shown) && Volatile.Read(ref _speaker) == this && (Jsonl || Volatile.Read(ref _printed) != 0)) Emit(still: false); }
            catch (StoppedException) { }
            finally
            {
                Interlocked.CompareExchange(ref _speaker, null, this);
                Interlocked.Decrement(ref _metering);
            }
        }
    }

    /// <summary>"3,109".</summary>
    internal static string Count(long n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"42 s", "3 min 27 s", as the window writes a time.</summary>
    internal static string Took(long ms) => ms < 60_000 ? $"{ms / 1000} s" : $"{ms / 60_000} min {ms / 1000 % 60:00} s";

    /// <summary>One JSON line on stderr (jsonl mode only).</summary>
    public static void Emit(JsonObject o)
    {
        if (!Jsonl) return;
        var text = o.ToJsonString();
        lock (Out) Console.Error.WriteLine(text);
        Interlocked.Exchange(ref _lastEmit, Environment.TickCount64);
        if (o["still"] != null) return;
        Interlocked.Exchange(ref _lastReal, Environment.TickCount64);
        if (o["line"]?.GetValue<string>() is { } line) Volatile.Write(ref _lastText, line);
    }

    private static long _lastEmit = Environment.TickCount64, _lastReal = Environment.TickCount64;
    private static string _lastText = "";

    /// <summary>How long the watchdog lets the window go without a line.</summary>
    public static TimeSpan WatchdogAfter { get; set; } = TimeSpan.FromSeconds(2.5);

    /// <summary>While the handle lives (a command in jsonl mode, set up by the command line): when no line at all went to
    /// the window for WatchdogAfter, the last line again with how long it has been, so a phase without a count of its own
    /// (one long call, a file read) never leaves the window's line unchanged for long. It carries no count.</summary>
    public static IDisposable Watchdog()
    {
        Interlocked.Exchange(ref _lastEmit, Environment.TickCount64);
        Interlocked.Exchange(ref _lastReal, Environment.TickCount64);
        Volatile.Write(ref _lastText, "");
        return new Timer(_ =>
        {
            var now = Environment.TickCount64;
            var last = Interlocked.Read(ref _lastEmit);
            // a part being counted says so itself (its own heartbeat): the watchdog is for the time between parts
            if (!Jsonl || now - last < (long)WatchdogAfter.TotalMilliseconds || Volatile.Read(ref Meter._speaker) != null) return;
            var text = Volatile.Read(ref _lastText);
            try
            {
                Emit(new JsonObject { ["step"] = Step, ["still"] = true, ["elapsed_s"] = Math.Round(Since.Elapsed.TotalSeconds, 1),
                    ["line"] = (text.Length > 0 ? text + " - " : "") + $"still working, {Took(now - Interlocked.Read(ref _lastReal))}" });
            }
            catch (Exception) { } // a progress line never stops the run
        }, null, 500, 500);
    }

    /// <summary>"660/1031", "1,000 / 1,248".</summary>
    [GeneratedRegex(@"(\d[\d,]*)\s?/\s?(\d[\d,]*)")]
    private static partial Regex Counted();

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Concord.Core.Util.AtomicFile.WriteAllLines(path, _lines);
    }
}
