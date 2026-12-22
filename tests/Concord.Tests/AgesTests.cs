using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>rc020d (the lead's 0.2.0 test, 22 Dec): LOOT's masterlist of 9 Dec read "14 days old" on 22 Dec.</summary>
public static class AgesTests
{
    [Test]
    public static void An_age_is_the_days_between_two_dates()
    {
        var list = new DateTime(2026, 12, 9);
        foreach (var hour in new[] { 0, 11, 13, 17, 23 })
            Assert.Equal(13, Ages.WholeDays(list, new DateTime(2026, 12, 22, hour, 59, 0)), $"at {hour}:59");
        Assert.Equal(13, Ages.WholeDays(list.AddHours(23.5), new DateTime(2026, 12, 22, 0, 10, 0)), "the time of day does not count");
        Assert.Equal("13 days old", Ages.Old(list, new DateTime(2026, 12, 22, 17, 0, 0)), "words");
        Assert.Equal("1 day old", Ages.Old(list, list.AddHours(30)), "one day");
        Assert.Equal("today", Ages.Old(list, list.AddHours(20)), "the same day");
        Assert.Equal(0, Ages.WholeDays(list.AddDays(2), list), "a date ahead of the clock is not a negative age");
        var utc = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(0, Ages.WholeDays(utc, utc.ToLocalTime()), "a UTC time is read on this PC's calendar");
    }

    [Test]
    public static void A_saved_pages_age_is_whole_and_never_rounded_up()
    {
        Assert.Equal("23 h", Concord.Core.Steward.Catalog.CatalogCommands.Age(TimeSpan.FromHours(23.98)), "not 24 h");
        Assert.Equal("59 m", Concord.Core.Steward.Catalog.CatalogCommands.Age(TimeSpan.FromMinutes(59.9)), "not 1 h");
        var days = Concord.Core.Steward.Catalog.CatalogCommands.Age(DateTime.Now - DateTime.Now.Date.AddDays(-13));
        Assert.Equal("13 d", days, "midnight 13 days back, at any hour of today");
        Assert.Equal("unknown", Concord.Core.Steward.Catalog.CatalogCommands.Age(null), "no snapshot");
    }
}
