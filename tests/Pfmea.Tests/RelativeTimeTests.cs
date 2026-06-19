using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class RelativeTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 5, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(30, "just now")]      // < 1 minute
    [InlineData(60, "1m ago")]
    [InlineData(600, "10m ago")]
    [InlineData(3600, "1h ago")]
    [InlineData(14400, "4h ago")]
    [InlineData(86400, "1d ago")]     // exactly 24h → days bucket
    public void Format_ShortSpans(int secondsAgo, string expected)
    {
        RelativeTime.Format(Now.AddSeconds(-secondsAgo), Now).Should().Be(expected);
    }

    [Fact]
    public void Format_Days()
    {
        RelativeTime.Format(Now.AddDays(-2), Now).Should().Be("2d ago");
    }

    [Fact]
    public void Format_MonthsAndDays()
    {
        RelativeTime.Format(Now.AddDays(-33), Now).Should().Be("1mo 3d ago");
    }

    [Fact]
    public void Format_WholeMonths()
    {
        RelativeTime.Format(Now.AddDays(-60), Now).Should().Be("2mo ago");
    }

    [Fact]
    public void Format_Exactly30Days_IsOneMonth()
    {
        RelativeTime.Format(Now.AddDays(-30), Now).Should().Be("1mo ago");
    }

    [Fact]
    public void Format_FutureClampsToJustNow()
    {
        RelativeTime.Format(Now.AddMinutes(5), Now).Should().Be("just now");
    }
}
