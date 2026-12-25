namespace Concord.Desktop.Host;

/// <summary>Notices a page that hears and says nothing any more, and helps it. WebView2 passes everything between page and
/// window through one queue on the window's thread; when that queue's wake-up message is lost, both sides wait for ever while
/// the window still moves and draws (24 Dec: a check stayed at "Loading" until the restart). Every AskEvery seconds one small
/// question; no answer for WakeAfter seconds: the wake-up is posted again; still none for as long again: a new page.
/// <para>Only time in which the window's own clock ticked is counted: after a sleep, or while the PC or the window hangs,
/// nobody could have answered. The question goes to WebView2's browser process and not to the page's script, so a page that
/// computes for a long time counts as well.</para></summary>
/// <param name="now">milliseconds of a clock that never goes back</param>
/// <param name="ask">sends the question; what it is given is called when the answer is there (window's thread)</param>
/// <param name="wake">posts WebView2's wake-up again</param>
/// <param name="renew">puts a new page in the window</param>
/// <param name="log">one line for desktop-error.log</param>
public sealed class PageGuard(Func<long> now, Action<Action> ask, Action wake, Action renew, Action<string> log)
{
    public const int TickMs = 1000, AskEvery = 5, WakeAfter = 15;
    /// <summary>A longer gap between two ticks was a sleep or a hang: it counts as nothing.</summary>
    public const int MaxGapMs = 2500;
    /// <summary>New pages in a row that never answered; after them only the wake-up is tried.</summary>
    public const int MaxRenewals = 3;

    private long _last = now();
    private long _wait;     // counted ms since the question, or since the last answer when none is open
    private bool _open, _woken;
    private int _page, _renewed;

    /// <summary>On the window's thread, about once a second.</summary>
    public void Tick()
    {
        var t = now();
        var gap = t - _last;
        _last = t;
        if (gap is > 0 and <= MaxGapMs) _wait += gap;
        if (_wait < (_open ? WakeAfter : AskEvery) * 1000) return;
        if (!_open) { Ask(); return; }
        if (!_woken)
        {
            _woken = true;
            if (_renewed <= MaxRenewals) log($"the page did not answer for {WakeAfter} seconds: its wake-up was sent again");
            wake();
        }
        else if (_renewed < MaxRenewals)
        {
            _woken = false;
            _renewed++;
            _page++;
            log("the page still did not answer: the window put a new one in its place, running checks go on");
            wake();   // the new page's messages come through the same queue
            renew();
        }
        else
        {
            _woken = false;
            if (_renewed++ == MaxRenewals) log($"the page does not answer after {MaxRenewals} new ones either: close Concord and open it again");
        }
        Ask();
    }

    /// <summary>Something came from the page: it is well.</summary>
    public void Heard()
    {
        if (_woken || _renewed > 0) log("the page answers again");
        (_open, _woken, _renewed, _wait) = (false, false, 0, 0);
    }

    private void Ask()
    {
        (_open, _wait) = (true, 0);
        var page = _page;
        // a late answer of the page before says nothing about this one
        ask(() => { if (_open && page == _page) Heard(); });
    }
}
