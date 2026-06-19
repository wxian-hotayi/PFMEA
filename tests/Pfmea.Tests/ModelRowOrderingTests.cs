using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Xunit;

namespace Pfmea.Tests;

/// <summary>
/// The model row editor must present the Masterlist's rows in the MODEL's saved order (so reopening it
/// reflects the user's sequence), without ever mutating the Masterlist. Row order is a per-model thing.
/// </summary>
public class ModelRowOrderingTests
{
    private static PfmeaRow Row(int sourceIndex, string? failureMode = null) =>
        new() { SourceRowIndex = sourceIndex, FailureMode = failureMode };

    [Fact]
    public void OrderMasterRowsByModel_PutsModelRowsFirst_InModelOrder()
    {
        var master = new[] { Row(0, "A"), Row(1, "B"), Row(2, "C") };
        var model = new[] { Row(2), Row(0) }; // model's saved order: C, A (B not included)

        var result = ModelRowOrdering.OrderMasterRowsByModel(master, model);

        result.Select(r => r.FailureMode).Should().Equal("C", "A", "B");
    }

    [Fact]
    public void OrderMasterRowsByModel_AppendsRowsNotInModel_InMasterOrder()
    {
        var master = new[] { Row(0, "A"), Row(1, "B"), Row(2, "C"), Row(3, "D") };
        var model = new[] { Row(3) }; // only D is in the model

        var result = ModelRowOrdering.OrderMasterRowsByModel(master, model);

        result.Select(r => r.FailureMode).Should().Equal("D", "A", "B", "C");
    }

    [Fact]
    public void OrderMasterRowsByModel_DoesNotMutateTheMasterlist()
    {
        var master = new List<PfmeaRow> { Row(0, "A"), Row(1, "B"), Row(2, "C") };
        var model = new[] { Row(2), Row(0) };

        ModelRowOrdering.OrderMasterRowsByModel(master, model);

        master.Select(r => r.FailureMode).Should().Equal("A", "B", "C"); // Masterlist order untouched
    }

    [Fact]
    public void OrderMasterRowsByModel_ReturnsMasterlistRowInstances()
    {
        var master = new[] { Row(0, "A") };
        var model = System.Array.Empty<PfmeaRow>();

        var result = ModelRowOrdering.OrderMasterRowsByModel(master, model);

        // The dialog deep-clones on confirm; here we just hand back the Masterlist's own row objects.
        result[0].Should().BeSameAs(master[0]);
    }

    [Fact]
    public void OrderMasterRowsByModel_EmptyModel_ReturnsMasterlistOrder()
    {
        var master = new[] { Row(0, "A"), Row(1, "B") };

        var result = ModelRowOrdering.OrderMasterRowsByModel(master, System.Array.Empty<PfmeaRow>());

        result.Select(r => r.FailureMode).Should().Equal("A", "B");
    }
}
