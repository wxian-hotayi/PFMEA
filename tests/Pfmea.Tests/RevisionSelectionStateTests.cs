using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class RevisionSelectionStateTests
{
    [Fact]
    public void DefaultsToCompareMode_WithCapTwo()
    {
        var s = new RevisionSelectionState();
        s.Mode.Should().Be(RevisionMode.Compare);
        s.Cap.Should().Be(2);
        s.CanCompare.Should().BeFalse();
        s.CanView.Should().BeFalse();
    }

    [Fact]
    public void Compare_TwoTicks_EnablesCompare_AndDimsTheRest()
    {
        var s = new RevisionSelectionState();
        s.Toggle(13).Should().BeTrue();
        s.Toggle(12).Should().BeTrue();

        s.CanCompare.Should().BeTrue();
        s.IsTicked(13).Should().BeTrue();
        s.IsSelectable(13).Should().BeTrue();   // already ticked -> still selectable (untick allowed)
        s.IsSelectable(11).Should().BeFalse();  // cap reached -> dimmed

        s.Toggle(11).Should().BeFalse();        // rejected at the cap
        s.IsTicked(11).Should().BeFalse();
    }

    [Fact]
    public void Compare_Untick_ReopensSelection()
    {
        var s = new RevisionSelectionState();
        s.Toggle(13);
        s.Toggle(12);
        s.Toggle(12);                            // untick

        s.CanCompare.Should().BeFalse();
        s.IsSelectable(11).Should().BeTrue();
    }

    [Fact]
    public void Restore_CapIsOne()
    {
        var s = new RevisionSelectionState();
        s.SetMode(RevisionMode.Restore);

        s.Cap.Should().Be(1);
        s.Toggle(13).Should().BeTrue();
        s.CanRestore.Should().BeTrue();
        s.Toggle(12).Should().BeFalse();         // second tick rejected
        s.IsSelectable(12).Should().BeFalse();
    }

    [Fact]
    public void SetMode_ClearsTicks()
    {
        var s = new RevisionSelectionState();
        s.Toggle(13);
        s.Toggle(12);
        s.SetMode(RevisionMode.Restore);

        s.IsTicked(13).Should().BeFalse();
        s.CanRestore.Should().BeFalse();
        s.Selected.Should().BeEmpty();
    }

    [Fact]
    public void SetMode_PreservesCursor()
    {
        var s = new RevisionSelectionState();
        s.SetCursor(9);
        s.SetMode(RevisionMode.Restore);
        s.Cursor.Should().Be(9);
    }

    [Fact]
    public void Cursor_IsIndependentOfTicks()
    {
        var s = new RevisionSelectionState();
        s.CanView.Should().BeFalse();
        s.SetCursor(7);
        s.CanView.Should().BeTrue();
        s.IsTicked(7).Should().BeFalse();
        s.SetCursor(null);
        s.CanView.Should().BeFalse();
    }

    [Fact]
    public void Selected_IsNewestFirst()
    {
        var s = new RevisionSelectionState();
        s.Toggle(5);
        s.Toggle(9);
        s.Selected.Should().Equal(9, 5);
    }
}
