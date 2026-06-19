using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Xunit;

namespace Pfmea.Tests;

public class PfmeaRowComparisonTests
{
    private static PfmeaRow Row(int idx, string failureMode) =>
        new() { SourceRowIndex = idx, FailureMode = failureMode };

    [Fact]
    public void IdenticalRows_NoChangedColumns_AndEqual()
    {
        var a = Row(1, "Open");
        var b = Row(1, "Open");
        PfmeaRowComparison.ChangedColumns(a, b).Should().BeEmpty();
        PfmeaRowComparison.RowsEqual(a, b).Should().BeTrue();
    }

    [Fact]
    public void SingleColumnChange_IsReportedByName()
    {
        var a = Row(1, "Open");
        var b = Row(1, "Short");
        PfmeaRowComparison.ChangedColumns(a, b).Should().Equal(nameof(PfmeaRow.FailureMode));
        PfmeaRowComparison.RowsEqual(a, b).Should().BeFalse();
    }

    [Fact]
    public void TagChange_IsDetected()
    {
        var a = new PfmeaRow { SourceRowIndex = 1, Tag = "General" };
        var b = new PfmeaRow { SourceRowIndex = 1, Tag = "Special" };
        PfmeaRowComparison.ChangedColumns(a, b).Should().Equal(nameof(PfmeaRow.Tag));
    }

    [Fact]
    public void NullAndBlank_AreTreatedEqual()
    {
        var a = new PfmeaRow { SourceRowIndex = 1, FailureMode = null };
        var b = new PfmeaRow { SourceRowIndex = 1, FailureMode = "   " };
        PfmeaRowComparison.RowsEqual(a, b).Should().BeTrue();
    }

    [Fact]
    public void RowListsEqual_DependsOnCountOrderAndContent()
    {
        var l1 = new[] { Row(1, "A"), Row(2, "B") };
        var l2 = new[] { Row(1, "A"), Row(2, "B") };
        var swapped = new[] { Row(2, "B"), Row(1, "A") };
        var shorter = new[] { Row(1, "A") };

        PfmeaRowComparison.RowListsEqual(l1, l2).Should().BeTrue();
        PfmeaRowComparison.RowListsEqual(l1, swapped).Should().BeFalse();
        PfmeaRowComparison.RowListsEqual(l1, shorter).Should().BeFalse();
    }
}
