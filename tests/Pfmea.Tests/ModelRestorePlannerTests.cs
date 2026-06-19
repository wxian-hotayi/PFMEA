using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Xunit;

namespace Pfmea.Tests;

public class ModelRestorePlannerTests
{
    // Build a single-SMT-item master list. rows = (sourceIndex, failureMode, tag).
    private static PfmeaMasterList One(string code, params (int idx, string fm, string tag)[] rows)
    {
        var ml = new PfmeaMasterList { Customer = "M1" };
        var item = new ProcessItem { Code = code, Name = code };
        foreach (var (idx, fm, tag) in rows)
            item.Rows.Add(new PfmeaRow { SourceRowIndex = idx, FailureMode = fm, Tag = tag });
        ml.Sheets["SMT"].ProcessItems.Add(item);
        return ml;
    }

    private static ProcessItem Smt(PfmeaMasterList ml) => ml.Sheets["SMT"].ProcessItems.Single();

    [Fact]
    public void OrderOnlyChange_RevertsWithNoConflicts()
    {
        var master = One("A10", (1, "Open", "General"), (2, "Short", "Special"));
        var current = One("A10", (1, "Open", "General"), (2, "Short", "Special"));
        // target = same content, different row order (model-local reorder).
        var target = One("A10", (2, "Short", "Special"), (1, "Open", "General"));

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.AnyConflicts.Should().BeFalse();
        plan.RevertedItems.Should().ContainSingle().Which.Should().Contain("A10");
        plan.ChangesAnything.Should().BeTrue();
        Smt(plan.Result).Rows.Select(r => r.SourceRowIndex).Should().Equal(2, 1);
    }

    [Fact]
    public void MasterlistContentEdit_ConflictsAndKeepsCurrent()
    {
        // Masterlist changed the failure mode of row 1 after the snapshot.
        var master = One("A10", (1, "Short", "General"));
        var current = One("A10", (1, "Short", "General")); // model already took the new content
        var target = One("A10", (1, "Open", "General"));   // old snapshot has old content

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.RevertedItems.Should().BeEmpty();
        plan.Conflicts.Should().ContainSingle();
        var conflict = plan.Conflicts[0];
        conflict.Code.Should().Be("A10");
        conflict.Rows.Should().ContainSingle();
        conflict.Rows[0].Reason.Should().Be("content changed");
        conflict.Rows[0].ChangedColumns.Should().Contain(nameof(PfmeaRow.FailureMode));
        // result keeps the CURRENT content, not the old snapshot's.
        Smt(plan.Result).Rows[0].FailureMode.Should().Be("Short");
        // The only difference is a kept conflict, so the restore would change nothing.
        plan.ChangesAnything.Should().BeFalse();
    }

    [Fact]
    public void MasterlistDeletedRow_ConflictsWithReason()
    {
        var master = One("A10", (1, "Open", "General"));               // row 2 deleted in Masterlist
        var current = One("A10", (1, "Open", "General"));
        var target = One("A10", (1, "Open", "General"), (2, "Short", "Special"));

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.Conflicts.Should().ContainSingle();
        plan.Conflicts[0].Rows.Should().Contain(r => r.Reason == "removed in Masterlist");
    }

    [Fact]
    public void NewMandatoryRowInMasterlist_ConflictsWithReason()
    {
        var master = One("A10", (1, "Open", "General"), (2, "New", "General")); // new General row added
        var current = One("A10", (1, "Open", "General"), (2, "New", "General"));
        var target = One("A10", (1, "Open", "General"));

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.Conflicts.Should().ContainSingle();
        plan.Conflicts[0].Rows.Should().Contain(r => r.Reason == "new mandatory row in Masterlist");
    }

    [Fact]
    public void ItemOnlyInCurrent_IsKept()
    {
        var master = new PfmeaMasterList { Customer = "M1" };
        foreach (var code in new[] { "A10", "B20" })
        {
            var it = new ProcessItem { Code = code, Name = code };
            it.Rows.Add(new PfmeaRow { SourceRowIndex = 1, FailureMode = "Open", Tag = "General" });
            master.Sheets["SMT"].ProcessItems.Add(it);
        }
        var current = One("A10", (1, "Open", "General"));
        current.Sheets["SMT"].ProcessItems.Add(new ProcessItem { Code = "B20", Name = "B20",
            Rows = { new PfmeaRow { SourceRowIndex = 1, FailureMode = "Open", Tag = "General" } } });
        var target = One("A10", (1, "Open", "General")); // target has no B20

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.Result.Sheets["SMT"].ProcessItems.Select(p => p.Code).Should().Contain("B20");
    }

    [Fact]
    public void TargetEqualsCurrent_NothingReverted_NoConflicts()
    {
        var master = One("A10", (1, "Open", "General"));
        var current = One("A10", (1, "Open", "General"));
        var target = One("A10", (1, "Open", "General"));

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.AnyReverted.Should().BeFalse();
        plan.AnyConflicts.Should().BeFalse();
        plan.ChangesAnything.Should().BeFalse();
    }
}
