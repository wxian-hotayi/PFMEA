using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class RevisionProjectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 5, 12, 0, 0, TimeSpan.Zero);
    private static RevisionInfo Rev(int n, DateTimeOffset date) => new(n, date, $"rev_{n:000}.json");

    [Fact]
    public void Build_OrdersNewestFirst_AndLabels()
    {
        var rows = RevisionProjection.Build(new[]
        {
            Rev(1, new DateTimeOffset(2026, 6, 4, 12, 0, 0, TimeSpan.Zero)),
            Rev(2, new DateTimeOffset(2026, 6, 5, 11, 0, 0, TimeSpan.Zero)),
        }, from: null, to: null, now: Now);

        rows.Select(r => r.RevisionLabel).Should().Equal("Rev 002", "Rev 001");
        rows[0].DateLabel.Should().Be("2026-06-05 11:00");
        rows[0].StatusLabel.Should().Be("1h ago");
        rows[1].StatusLabel.Should().Be("1d ago");
    }

    [Fact]
    public void Build_FiltersByInclusiveDateRange()
    {
        var rows = RevisionProjection.Build(new[]
        {
            Rev(1, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Rev(2, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)),
            Rev(3, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)),
        }, from: new DateTime(2026, 5, 1), to: new DateTime(2026, 7, 1), now: Now);

        rows.Select(r => r.Number).Should().Equal(2);
    }

    [Fact]
    public void Build_DateRange_IsInclusiveOfEndpoints()
    {
        var rows = RevisionProjection.Build(new[]
        {
            Rev(1, new DateTimeOffset(2026, 5, 1, 8, 0, 0, TimeSpan.Zero)),  // == from
            Rev(2, new DateTimeOffset(2026, 7, 1, 23, 0, 0, TimeSpan.Zero)), // == to
        }, from: new DateTime(2026, 5, 1), to: new DateTime(2026, 7, 1), now: Now);

        rows.Select(r => r.Number).Should().BeEquivalentTo(new[] { 1, 2 });
    }

    [Fact]
    public void Build_EmptyInput_ReturnsEmpty()
    {
        RevisionProjection.Build(Array.Empty<RevisionInfo>(), null, null, Now).Should().BeEmpty();
    }

    [Fact]
    public void Build_MarksHighestNumberedRevision_AsCurrent()
    {
        var rows = RevisionProjection.Build(new[]
        {
            Rev(1, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)),
            Rev(2, new DateTimeOffset(2026, 6, 2, 0, 0, 0, TimeSpan.Zero)),
            Rev(3, new DateTimeOffset(2026, 6, 3, 0, 0, 0, TimeSpan.Zero)),
        }, from: null, to: null, now: Now);

        rows.Single(r => r.Number == 3).IsCurrent.Should().BeTrue();
        rows.Where(r => r.Number != 3).Should().OnlyContain(r => r.IsCurrent == false);
    }

    [Fact]
    public void Build_Current_IsTheTrueLatest_EvenWhenFilteredViewExcludesIt()
    {
        // The latest (Rev 3) is outside the date window; the rows shown must NOT mark Rev 2 as current.
        var rows = RevisionProjection.Build(new[]
        {
            Rev(2, new DateTimeOffset(2026, 6, 2, 0, 0, 0, TimeSpan.Zero)),
            Rev(3, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)),
        }, from: new DateTime(2026, 6, 1), to: new DateTime(2026, 6, 30), now: Now);

        rows.Select(r => r.Number).Should().Equal(2);
        rows.Single().IsCurrent.Should().BeFalse("Rev 3 is the current one, but it's filtered out");
    }
}
