namespace Concord.Core.Util;

/// <summary>The one rule for an age in days: the days between the two dates on this PC's calendar, so a masterlist of
/// 9 Dec is 13 days old on all of 22 Dec. Elapsed time rounded to a day called it 14 from noon on (the lead's 0.2.0
/// test, 22 Dec).</summary>
public static class Ages
{
    /// <summary>Whole days from the day of <paramref name="then"/> to today (or the day of <paramref name="now"/>); never
    /// below 0 (a clock set back, a file dated ahead).</summary>
    public static int WholeDays(DateTime then, DateTime? now = null) =>
        Math.Max(0, (int)(Local(now ?? DateTime.Now).Date - Local(then).Date).TotalDays);

    /// <summary>"today", "1 day old", "13 days old".</summary>
    public static string Old(DateTime then, DateTime? now = null) =>
        WholeDays(then, now) switch { 0 => "today", 1 => "1 day old", var n => $"{n} days old" };

    private static DateTime Local(DateTime t) => t.Kind == DateTimeKind.Utc ? t.ToLocalTime() : t;
}
