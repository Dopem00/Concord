using System.Collections.Concurrent;
using System.Diagnostics;

namespace Concord.Desktop.Host;

/// <summary>What the window tells its page, in order, with never more than ONE message of ours in Windows' queue. Windows
/// takes 10,000 posted messages per thread and refuses the rest. One message per printed line filled that queue on a big list
/// (24 Dec: "darkface status" on 4,200 mods); WebView2's own wake-up was refused with it, WebView2 never asked again, and the
/// page stayed at "Loading" for ever. So: a line of our own, one wake-up while something waits, and short slices, so that
/// WebView2's messages get their turn in between.</summary>
/// <param name="wake">asks the window's thread to call <see cref="Drain"/> once; false = Windows refused, asked again soon</param>
/// <param name="send">hands one piece to the page (window's thread)</param>
public sealed class PageQueue(Func<bool> wake, Action<string> send)
{
    public const int SliceMs = 25, SlicePieces = 500, AgainMs = 50;

    private readonly ConcurrentQueue<string> _waiting = new();
    private int _asked;   // 1 = a wake-up is on its way

    public int Waiting => _waiting.Count;

    /// <summary>Any thread. Also on the window's own thread it goes to the end of the line: an answer never overtakes the
    /// events before it.</summary>
    public void Add(string json)
    {
        _waiting.Enqueue(json);
        Ask();
    }

    /// <summary>The window has a new handle: a wake-up sent to the old one is lost.</summary>
    public void Renew()
    {
        Interlocked.Exchange(ref _asked, 0);
        Ask();
    }

    /// <summary>One slice, on the window's thread. A piece that fails is gone, as before; the ones after it still go.</summary>
    public void Drain()
    {
        try
        {
            var from = Stopwatch.GetTimestamp();
            for (var n = 0; n < SlicePieces && _waiting.TryDequeue(out var json); n++)
            {
                send(json);
                if (Stopwatch.GetElapsedTime(from).TotalMilliseconds >= SliceMs) break;
            }
        }
        finally
        {
            Interlocked.Exchange(ref _asked, 0);
            Ask();
        }
    }

    private void Ask()
    {
        if (_waiting.IsEmpty || Interlocked.CompareExchange(ref _asked, 1, 0) != 0) return;
        if (wake()) return;
        Interlocked.Exchange(ref _asked, 0);
        _ = Task.Delay(AgainMs).ContinueWith(_ => Ask(), TaskScheduler.Default);
    }
}
