using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Concord.Desktop.Host;

namespace Concord.Desktop.Tests;

/// <summary>The line of messages from the window to its page (PageQueue): in order, one wake-up at a time, and never so many
/// that Windows' own queue (10,000 per thread) is full and WebView2 goes deaf.</summary>
public static class PageQueueTests
{
    /// <summary>A window's thread without a window: wake-ups are counted and worked off one by one.</summary>
    private sealed class Loop
    {
        public readonly List<string> Got = [];
        public readonly PageQueue Queue;
        public int Open, Most, Woken, Refuse;
        public Func<string, bool>? Fails;

        public Loop() => Queue = new PageQueue(() =>
        {
            if (Interlocked.Decrement(ref Refuse) >= 0) return false;
            Interlocked.Increment(ref Woken);   // before Open: that lets Run go on, and end, at once
            var open = Interlocked.Increment(ref Open);
            lock (Got) Most = Math.Max(Most, open);
            return true;
        }, s => { if (Fails?.Invoke(s) == true) throw new InvalidOperationException(s); Got.Add(s); });

        public int Run(Func<bool> more)
        {
            var errors = 0;
            var until = DateTime.UtcNow.AddSeconds(30);
            while ((more() || Volatile.Read(ref Open) > 0) && DateTime.UtcNow < until)
            {
                if (Volatile.Read(ref Open) == 0) { Thread.Sleep(0); continue; }
                Interlocked.Decrement(ref Open);
                try { Queue.Drain(); } catch (InvalidOperationException) { errors++; }
            }
            return errors;
        }
    }

    [Test]
    public static void OrderHoldsOverFourThreadsWithOneWakeUpAtATime()
    {
        var l = new Loop();
        const int each = 25_000;
        var threads = Enumerable.Range(0, 4).Select(t => new Thread(() => { for (var i = 0; i < each; i++) l.Queue.Add($"{t}:{i}"); })).ToList();
        threads.ForEach(t => t.Start());
        l.Run(() => threads.Any(t => t.IsAlive) || l.Queue.Waiting > 0);
        Assert.Equal(4 * each, l.Got.Count, "pieces sent");
        Assert.Equal(1, l.Most, "most wake-ups at a time");
        var next = new int[4];
        foreach (var s in l.Got)
        {
            var a = s.Split(':');
            Assert.Equal(next[int.Parse(a[0])]++, int.Parse(a[1]), "next piece of a thread");
        }
    }

    [Test]
    public static void OneSliceIsShort()
    {
        var l = new Loop();
        for (var i = 0; i < 100_000; i++) l.Queue.Add("x");
        Assert.Equal(1, l.Woken, "wake-ups");
        l.Open--;
        l.Queue.Drain();
        Assert.True(l.Got.Count is > 0 and <= PageQueue.SlicePieces, $"{l.Got.Count} in one slice");
        Assert.Equal(1, l.Open, "wake-up for the next slice");
        l.Run(() => l.Queue.Waiting > 0);
        Assert.Equal(100_000, l.Got.Count, "pieces sent");
        Assert.Equal(0, l.Open, "wake-ups left over");
    }

    [Test]
    public static void APieceThatFailsDoesNotStopTheOnesAfterIt()
    {
        var l = new Loop { Fails = s => s == "bad" };
        foreach (var s in new[] { "1", "bad", "2", "bad", "3" }) l.Queue.Add(s);
        Assert.Equal(2, l.Run(() => l.Queue.Waiting > 0), "failed pieces");
        Assert.Equal("1,2,3", string.Join(",", l.Got), "the good pieces");
        l.Queue.Add("4");
        l.Run(() => false);
        Assert.Equal("1,2,3,4", string.Join(",", l.Got), "and one more later");
    }

    [Test]
    public static void AWakeUpThatWindowsRefusesIsAskedForAgain()
    {
        var l = new Loop { Refuse = 3 };
        l.Queue.Add("1");
        Assert.Equal(0, l.Woken, "wake-ups taken");
        l.Run(() => l.Got.Count == 0);
        Assert.Equal("1", string.Join(",", l.Got), "sent after the refusals");
        Assert.Equal(1, l.Woken, "wake-ups");
    }

    [Test]
    public static void ANewHandleWakesWhatTheOldOneLost()
    {
        var l = new Loop();
        l.Queue.Add("1");
        l.Open = 0;   // the window was made anew: its message is gone
        l.Queue.Add("2");
        Assert.Equal(1, l.Woken, "wake-ups");
        l.Queue.Renew();
        l.Run(() => l.Queue.Waiting > 0);
        Assert.Equal("1,2", string.Join(",", l.Got), "sent by the new window");
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint window, int message, nint w, nint l);

    /// <summary>A real, never shown window that works like MainForm, or like it did up to 0.2.1 (one BeginInvoke per line).</summary>
    private sealed class Hidden : Control
    {
        public readonly PageQueue Queue;
        public readonly List<int> Got = [];
        public int Others, OthersBefore;
        public const int All = 30_000;

        public Hidden() => Queue = new PageQueue(() => PostMessageW(Window, 0x8016, 0, 0), s => Take(int.Parse(s)));
        public nint Window;

        public void Take(int i)
        {
            Got.Add(i);
            if (Got.Count == All) { OthersBefore = Others; BeginInvoke(Application.ExitThread); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x8016) { Queue.Drain(); return; }
            if (m.Msg == 0x8001) { Others++; return; }
            base.WndProc(ref m);
        }
    }

    /// <summary>30,000 lines while the window's thread is busy; then another part of the program (WebView2) posts its wake-up.</summary>
    private static (bool Taken, Hidden W) Flood(bool queue)
    {
        Hidden? w = null;
        var taken = false;
        using var ready = new ManualResetEventSlim();
        using var flooded = new ManualResetEventSlim();
        var t = new Thread(() =>
        {
            w = new Hidden();
            w.CreateControl();
            w.Window = w.Handle;
            ready.Set();
            flooded.Wait(120_000);   // busy: nothing is taken out of Windows' queue
            using var limit = new System.Windows.Forms.Timer { Interval = 20_000 };
            limit.Tick += (_, _) => Application.ExitThread();
            limit.Start();
            Application.Run();
            w.Dispose();
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        ready.Wait(120_000);   // a busy PC can take long to start a thread with a window
        for (var i = 0; i < Hidden.All; i++)
        {
            var n = i;
            if (queue) w!.Queue.Add(n.ToString()); else w!.BeginInvoke(() => w.Take(n));
        }
        taken = PostMessageW(w!.Window, 0x8001, 0, 0);
        flooded.Set();
        t.Join(30_000);
        return (taken, w);
    }

    [Test]
    public static void ThirtyThousandLinesLeaveRoomForWebView2sWakeUp()
    {
        var (taken, w) = Flood(queue: true);
        Assert.True(taken, "Windows refused another message while 30,000 lines waited");
        Assert.Equal(Hidden.All, w.Got.Count, "lines");
        Assert.True(w.Got.Select((x, i) => x == i).All(x => x), "the lines came out of order");
        Assert.Equal(1, w.OthersBefore, "the other message before the last line");   // it had its turn between the slices, not after the last line
    }

    /// <summary>The fault itself, so that the test above is known to find it.</summary>
    [Test]
    public static void OneMessagePerLineFillsWindowsQueue()
    {
        var (taken, _) = Flood(queue: false);
        Assert.True(!taken, "Windows took the message; its limit is no longer 10,000");
    }
}
