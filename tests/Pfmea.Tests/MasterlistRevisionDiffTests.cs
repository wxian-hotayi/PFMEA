using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Xunit;

namespace Pfmea.Tests;

public class MasterlistRevisionDiffTests
{
    private static PfmeaMasterList Ml(params (string code, string fm)[] smtItems)
    {
        var ml = new PfmeaMasterList { Customer = "M1" };
        foreach (var (code, fm) in smtItems)
        {
            var item = new ProcessItem { Code = code, Name = code };
            item.Rows.Add(new PfmeaRow { SourceRowIndex = 1, FailureMode = fm });
            ml.Sheets["SMT"].ProcessItems.Add(item);
        }
        return ml;
    }

    [Fact]
    public void ContentEdit_IsReportedAsChanged_CarryingTheTargetItem()
    {
        var current = Ml(("A10", "Open"));
        var target = Ml(("A10", "Short"));

        var diff = MasterlistRevisionDiff.Compute(current, target);

        diff.Changed.Should().ContainSingle();
        diff.Changed[0].Sheet.Should().Be("SMT");
        diff.Changed[0].TargetItem.Rows[0].FailureMode.Should().Be("Short");
        diff.Removed.Should().BeEmpty();
        diff.Added.Should().BeEmpty();
    }

    [Fact]
    public void ItemPresentNowButGoneInTarget_IsRemoved()
    {
        var current = Ml(("A10", "Open"), ("B20", "Open"));
        var target = Ml(("A10", "Open"));

        var diff = MasterlistRevisionDiff.Compute(current, target);

        diff.Removed.Should().ContainSingle().Which.Code.Should().Be("B20");
        diff.Changed.Should().BeEmpty();
    }

    [Fact]
    public void ItemAbsentNowButInTarget_IsAdded()
    {
        var current = Ml(("A10", "Open"));
        var target = Ml(("A10", "Open"), ("C30", "Open"));

        var diff = MasterlistRevisionDiff.Compute(current, target);

        diff.Added.Should().ContainSingle().Which.Code.Should().Be("C30");
        diff.Changed.Should().BeEmpty();
    }

    [Fact]
    public void ExternalReferenceEdit_IsReportedAsChanged()
    {
        var current = Ml(("A10", "Open"));
        var target = Ml(("A10", "Open"));
        target.Sheets["SMT"].ProcessItems[0].ExternalReference = "DOC-9";

        var diff = MasterlistRevisionDiff.Compute(current, target);

        diff.Changed.Should().ContainSingle().Which.TargetItem.Code.Should().Be("A10");
    }

    [Fact]
    public void Identical_YieldsNoDiff()
    {
        var diff = MasterlistRevisionDiff.Compute(Ml(("A10", "Open")), Ml(("A10", "Open")));
        diff.Changed.Should().BeEmpty();
        diff.Removed.Should().BeEmpty();
        diff.Added.Should().BeEmpty();
    }
}
