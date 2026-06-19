using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Xunit;

namespace Pfmea.Tests;

/// <summary>
/// Covers the least-destructive Masterlist->Model reconciliation rules (Part 4): field/tag propagation,
/// row delete, new-row append (all rows; General/Special abolished), Tag-field propagation, and model-order keep.
/// </summary>
public class ModelReconcilerTests
{
    private static PfmeaRow Row(int sourceIdx, string tag, string failureMode) =>
        new() { SourceRowIndex = sourceIdx, Tag = tag, FailureMode = failureMode };

    private static ProcessItem Item(params PfmeaRow[] rows) =>
        new() { Code = "10", Name = "Item", Rows = rows.ToList() };

    [Fact]
    public void FieldEdit_PropagatesToModelRow()
    {
        var model  = Item(Row(5, "General", "old"));
        var master = Item(Row(5, "General", "new"));

        var result = ModelReconciler.Reconcile(model, master);

        result.Should().ContainSingle();
        result[0].FailureMode.Should().Be("new");
    }

    [Fact]
    public void DeletedMasterRow_IsRemovedFromModel()
    {
        var model  = Item(Row(5, "General", "a"), Row(6, "Special", "b"));
        var master = Item(Row(5, "General", "a")); // row 6 deleted upstream

        var result = ModelReconciler.Reconcile(model, master);

        result.Select(r => r.SourceRowIndex).Should().Equal(5);
    }

    [Fact]
    public void AllNewMasterlistRows_AreAppended()
    {
        // General/Special is abolished: every new Masterlist row is appended (no Tag-based exclusion).
        var model  = Item(Row(1, "General", "a"));
        var master = Item(Row(1, "General", "a"),
                          Row(2, "General", "new-gen"),
                          Row(3, "Special", "new-spec"));

        var result = ModelReconciler.Reconcile(model, master);

        result.Select(r => r.SourceRowIndex).Should().Equal(1, 2, 3); // all new rows appended now
    }

    [Fact]
    public void SpecialToGeneral_OnIncludedRow_StaysAndBecomesGeneral()
    {
        var model  = Item(Row(5, "Special", "x")); // user had chosen this Special row
        var master = Item(Row(5, "General", "x")); // upstream flipped it to General

        var result = ModelReconciler.Reconcile(model, master);

        result.Should().ContainSingle();
        result[0].SourceRowIndex.Should().Be(5);
        result[0].Tag.Should().Be("General");
    }

    [Fact]
    public void SpecialToGeneral_OnUnselectedRow_IsAddedAsMandatory()
    {
        var model  = Item(Row(1, "General", "a"));                 // did NOT include row 5
        var master = Item(Row(1, "General", "a"), Row(5, "General", "was-special"));

        var result = ModelReconciler.Reconcile(model, master);

        result.Select(r => r.SourceRowIndex).Should().Equal(1, 5);
        result.Single(r => r.SourceRowIndex == 5).Tag.Should().Be("General");
    }

    [Fact]
    public void GeneralToSpecial_StaysIncludedAndBecomesSpecial()
    {
        var model  = Item(Row(5, "General", "x"));
        var master = Item(Row(5, "Special", "x"));

        var result = ModelReconciler.Reconcile(model, master);

        result.Should().ContainSingle();
        result[0].SourceRowIndex.Should().Be(5);
        result[0].Tag.Should().Be("Special");
    }

    [Fact]
    public void ModelRowOrder_IsPreserved_EvenWhenMasterlistReorders()
    {
        var model  = Item(Row(5, "General", "five"), Row(3, "General", "three")); // user order: 5,3
        var master = Item(Row(3, "General", "three"), Row(5, "General", "five")); // master order: 3,5

        var result = ModelReconciler.Reconcile(model, master);

        result.Select(r => r.SourceRowIndex).Should().Equal(5, 3); // model order kept
    }

    [Fact]
    public void DeepClones_DoNotAliasMasterlistRows()
    {
        var masterRow = Row(5, "General", "x");
        var master = Item(masterRow);
        var model  = Item(Row(5, "General", "x"));

        var result = ModelReconciler.Reconcile(model, master);

        result[0].Should().NotBeSameAs(masterRow);
        result[0].FailureMode = "mutated";
        masterRow.FailureMode.Should().Be("x", "the reconciled row must be a clone");
    }
}
