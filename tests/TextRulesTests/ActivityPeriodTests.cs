using Coworker.Services;
using Xunit;

namespace Coworker.TextRulesTests;

public class ActivityPeriodTests
{
    [Theory]
    [InlineData(-5, 1)]
    [InlineData(7, 7)]
    [InlineData(30, 30)]
    [InlineData(115, 90)]
    public void UsesLocalCalendar(int asked, int days) =>
        Assert.Equal($"{CoworkerApiV1.AnalyticsDaily}?days={days}&tz=Europe%2FAthens", ActivityPeriod.Path(asked, "Europe/Athens"));

    [Fact]
    public void ConvertsWindowsZone() =>
        Assert.EndsWith("tz=America%2FLos_Angeles", ActivityPeriod.Path(7, "Pacific Standard Time"));

    [Fact]
    public void DateLabelsAreCalendarDays()
    {
        Assert.True(ActivityPeriod.TryDate("2026-03-29", out var date));
        Assert.Equal(DateTimeKind.Unspecified, date.Kind);
        Assert.Equal(29, date.Day);
        Assert.False(ActivityPeriod.TryDate("bad", out _));
    }

    [Fact]
    public void LocalSpeedOverridesTheServerOnlyAfterTesting()
    {
        Assert.Equal(150d, ActivityPeriod.Seconds(100, 150, null, 70));
        Assert.Equal(100d, ActivityPeriod.Seconds(100, 150, 60, 40));
        Assert.Equal(150d, ActivityPeriod.Seconds(100, null, 0, 40));
    }
}
