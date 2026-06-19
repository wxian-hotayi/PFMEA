using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Sync;
using Xunit;

namespace Pfmea.Tests;

/// <summary>
/// Directly exercises the (internal) diff so we can prove the item-scoped matching: editing,
/// inserting, removing or reordering a process item must NOT cascade false drift onto the other,
/// unchanged process items in the same sheet.
/// </summary>
public class SyncDiffTests
{
    private static PfmeaRow Row(string tag, string failureMode) =>
        new() { Tag = tag, FailureMode = failureMode };

    private static ProcessItem Item(string code, string name, params PfmeaRow[] rows)
    {
        foreach (var r in rows) { r.ProcessItemCode = code; r.ProcessItemName = name; }
        return new ProcessItem { Code = code, Name = name, Rows = rows.ToList() };
    }

    private static PfmeaMasterList Ml(params ProcessItem[] smtItems)
    {
        var ml = new PfmeaMasterList { Customer = "T" };
        foreach (var pi in smtItems) ml.Sheets["SMT"].ProcessItems.Add(pi);
        return ml;
    }

    [Fact]
    public void IdenticalMasterlists_ProduceNoDiffs()
    {
        var a = Ml(Item("10", "A", Row("General", "a")), Item("20", "B", Row("General", "b")));
        var b = Ml(Item("10", "A", Row("General", "a")), Item("20", "B", Row("General", "b")));

        SyncService.DiffMasterLists(a, b).Should().BeEmpty();
    }

    [Fact]
    public void SingleFieldEdit_ProducesExactlyOneDiff()
    {
        var json  = Ml(Item("10", "A", Row("General", "x")));
        var excel = Ml(Item("10", "A", Row("General", "y")));

        var diffs = SyncService.DiffMasterLists(json, excel);

        diffs.Should().ContainSingle();
        diffs[0].FieldName.Should().Be(nameof(PfmeaRow.FailureMode));
        diffs[0].JsonValue.Should().Be("x");
        diffs[0].ExcelValue.Should().Be("y");
    }

    [Fact]
    public void ItemInsertedAtFront_OnlyTheNewItemDrifts_TrailingItemsUnaffected()
    {
        var json  = Ml(Item("10", "A", Row("General", "a")), Item("20", "B", Row("General", "b")));
        var excel = Ml(Item("05", "X", Row("General", "x")),
                       Item("10", "A", Row("General", "a")),
                       Item("20", "B", Row("General", "b")));

        var diffs = SyncService.DiffMasterLists(json, excel);

        // Only the inserted item (05/X) is reported; A and B matched by code despite shifting down.
        diffs.Should().NotBeEmpty();
        diffs.Should().OnlyContain(d => d.ProcessItemCode == "05");
    }

    [Fact]
    public void ItemsReordered_ProduceNoDiffs()
    {
        var json  = Ml(Item("10", "A", Row("General", "a")), Item("20", "B", Row("General", "b")));
        var excel = Ml(Item("20", "B", Row("General", "b")), Item("10", "A", Row("General", "a")));

        SyncService.DiffMasterLists(json, excel).Should().BeEmpty();
    }

    [Fact]
    public void RowAddedWithinOneItem_DoesNotAffectOtherItems()
    {
        var json  = Ml(Item("10", "A", Row("General", "a1")),
                       Item("20", "B", Row("General", "b1")));
        var excel = Ml(Item("10", "A", Row("General", "a1"), Row("Special", "a2")),
                       Item("20", "B", Row("General", "b1")));

        var diffs = SyncService.DiffMasterLists(json, excel);

        diffs.Should().NotBeEmpty();
        diffs.Should().OnlyContain(d => d.ProcessItemCode == "10");
    }

    [Fact]
    public void ItemRemovedFromExcel_ReportsOnlyThatItem()
    {
        var json  = Ml(Item("10", "A", Row("General", "a")), Item("20", "B", Row("General", "b")));
        var excel = Ml(Item("10", "A", Row("General", "a")));

        var diffs = SyncService.DiffMasterLists(json, excel);

        diffs.Should().NotBeEmpty();
        diffs.Should().OnlyContain(d => d.ProcessItemCode == "20");
    }
}
