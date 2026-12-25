using Concord.Desktop.Host;

namespace Concord.Desktop.Tests;

/// <summary>The window's guard over a page that hears nothing any more (PageGuard): it wakes it, then renews it, and leaves a
/// page alone that is only slow.</summary>
public static class PageGuardTests
{
    /// <summary>A window without a window: a clock that is set by hand and a page that answers after so many seconds.</summary>
    private sealed class World
    {
        public readonly List<string> Log = [];
        public readonly PageGuard Guard;
        public long Ms;
        public int Asked, Wakes, Renewals;
        /// <summary>Seconds until an answer; null = the page is deaf.</summary>
        public int? Answers = 0;
        private readonly List<(long At, Action Do)> _due = [];
        private readonly List<Action> _held = [];

        public World() => Guard = new PageGuard(() => Ms, a =>
        {
            Asked++;
            if (Answers is { } s) _due.Add((Ms + s * 1000L, a)); else _held.Add(a);
        }, () => Wakes++, () => Renewals++, Log.Add);

        public void Seconds(int n, int stepMs = 1000)
        {
            for (var i = 0; i < n; i++) Step(stepMs);
        }

        public void Step(int ms)
        {
            Ms += ms;
            foreach (var d in _due.Where(d => d.At <= Ms).ToList()) { _due.Remove(d); d.Do(); }
            Guard.Tick();
        }

        /// <summary>The questions of a deaf time are answered after all.</summary>
        public void Hears() { Answers = 0; var h = _held.ToList(); _held.Clear(); h.ForEach(a => a()); }
    }

    [Test]
    public static void APageThatAnswersIsLeftAlone()
    {
        var w = new World();
        w.Seconds(3600);
        Assert.Equal(0, w.Wakes + w.Renewals + w.Log.Count, "acts in an hour");
        Assert.True(w.Asked is > 500 and < 800, $"questions in an hour: {w.Asked}");
    }

    [Test]
    public static void ASlowPageIsLeftAlone()
    {
        var w = new World { Answers = 13 };
        w.Seconds(600);
        Assert.Equal(0, w.Wakes + w.Renewals + w.Log.Count, "acts on answers after 13 s");
    }

    /// <summary>The page's own messages count too: the question may be stuck behind a lot of them.</summary>
    [Test]
    public static void APageThatTalksIsLeftAlone()
    {
        var w = new World { Answers = null };
        for (var i = 0; i < 600; i++) { w.Step(1000); if (i % 10 == 0) w.Guard.Heard(); }
        Assert.Equal(0, w.Wakes + w.Renewals + w.Log.Count, "acts");
    }

    [Test]
    public static void ADeafPageIsWokenOnce()
    {
        var w = new World { Answers = null };
        w.Seconds(PageGuard.AskEvery + PageGuard.WakeAfter - 1);
        Assert.Equal(0, w.Wakes, "too early");
        w.Seconds(1);
        Assert.Equal(1, w.Wakes, "wake-ups after 15 s without an answer");
        Assert.Equal(1, w.Log.Count, "lines for desktop-error.log");
        w.Hears();
        w.Seconds(600);
        Assert.Equal(1, w.Wakes, "wake-ups once it answers");
        Assert.Equal(0, w.Renewals, "new pages");
        Assert.Contains("answers again", w.Log[^1], "the last line");
        Assert.Equal(2, w.Log.Count, "lines in all");
    }

    [Test]
    public static void APageThatStaysDeafIsRenewed()
    {
        var w = new World { Answers = null };
        w.Seconds(PageGuard.AskEvery + 2 * PageGuard.WakeAfter - 1);
        Assert.Equal(0, w.Renewals, "too early");
        w.Seconds(1);
        Assert.Equal(1, w.Renewals, "new pages after 15 s more");
        Assert.Equal(2, w.Wakes, "the new page's queue is woken with it");
        Assert.Equal(2, w.Log.Count, "one line each");
        var log = w.Log.Count;
        w.Hears();
        Assert.Equal(log + 1, w.Log.Count, "the new page answers once");
        w.Seconds(600);
        Assert.Equal(1, w.Renewals, "and no more");
    }

    /// <summary>Only the old page's late answer comes: the new one is not taken for well.</summary>
    [Test]
    public static void ALateAnswerOfTheOldPageDoesNotCount()
    {
        Action? first = null;
        long ms = 0;
        var renewals = 0;
        var g = new PageGuard(() => ms, a => first ??= a, () => { }, () => renewals++, _ => { });
        void Run(int s) { for (var i = 0; i < s; i++) { ms += 1000; g.Tick(); } }
        Run(PageGuard.AskEvery + 2 * PageGuard.WakeAfter);
        Assert.Equal(1, renewals, "renewed");
        first!();
        Run(2 * PageGuard.WakeAfter);
        Assert.Equal(2, renewals, "renewed again");
    }

    [Test]
    public static void ItGivesUpAfterThreeNewPages()
    {
        var w = new World { Answers = null };
        w.Seconds(3600);
        Assert.Equal(PageGuard.MaxRenewals, w.Renewals, "new pages");
        Assert.True(w.Log.Count < 12, $"lines in an hour: {w.Log.Count}");
        Assert.Contains("open it again", w.Log[^1], "the last line");
        Assert.True(w.Wakes > 100, "the wake-up is still tried");
    }

    /// <summary>The PC slept or hung: the clock jumps, the time does not count.</summary>
    [Test]
    public static void ASleepDoesNotCount()
    {
        var w = new World { Answers = null };
        w.Seconds(PageGuard.AskEvery + 5);
        for (var i = 0; i < 20; i++) w.Step(3_600_000);
        Assert.Equal(0, w.Wakes + w.Renewals, "acts after twenty sleeps of an hour");
        w.Seconds(PageGuard.WakeAfter - 6);
        Assert.Equal(0, w.Wakes, "acts before 15 s awake");
        w.Seconds(1);
        Assert.Equal(1, w.Wakes, "and then it does");
    }

    /// <summary>What it does is one line in desktop-error.log.</summary>
    [Test]
    public static void TheLogGetsOneLineEach()
    {
        var dir = Path.Combine(Path.GetTempPath(), "concord-guard-" + Guid.NewGuid().ToString("N"));
        try
        {
            global::Concord.Desktop.Program.WriteLogLine("first", dir);
            var file = global::Concord.Desktop.Program.WriteLogLine("second", dir)!;
            Assert.Equal("desktop-error.log", Path.GetFileName(file), "the file");
            var lines = File.ReadAllLines(file);
            Assert.Equal(2, lines.Length, "lines");
            Assert.True(lines[0].Contains(" Concord Desktop ") && lines[0].EndsWith(": first"), lines[0]);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>A PC so busy that the window's own clock comes every 4 seconds only.</summary>
    [Test]
    public static void ABusyPcDoesNotCount()
    {
        var w = new World { Answers = null };
        w.Seconds(PageGuard.AskEvery + 1);
        w.Seconds(500, 4000);
        Assert.Equal(0, w.Wakes + w.Renewals + w.Log.Count, "acts");
    }
}
