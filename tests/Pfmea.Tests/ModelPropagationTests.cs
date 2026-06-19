using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Models;
using Pfmea.Services.Storage;
using Pfmea.Tests.Fixtures;
using Xunit;

namespace Pfmea.Tests;

/// <summary>
/// Covers the service-level Masterlist->Models propagation: finding affected models, reconciling +
/// regenerating them, and removing a deleted process item from them.
/// </summary>
public class ModelPropagationTests : IDisposable
{
    private readonly string _root;
    private readonly string _customer = "M1";
    private readonly PathContext _ctx;
    private readonly ModelRepository _repo;
    private readonly ModelService _service;
    private readonly string _sampleXlsx;

    public ModelPropagationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "PfmeaProp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _sampleXlsx = MasterlistWorkbookFixture.Build(Path.Combine(_root, "fixture_masterlist.xlsx"));
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _repo = new ModelRepository(_ctx);
        _service = new ModelService(_repo, new JsonPfmeaRepository(_ctx), new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private static PfmeaRow Row(int idx, string tag, string fm) =>
        new() { SourceRowIndex = idx, Tag = tag, FailureMode = fm };

    private static PfmeaMasterList ModelWith(string code, string sheetKey, params PfmeaRow[] rows)
    {
        var ml = new PfmeaMasterList { Customer = "M1" };
        ml.Sheets[sheetKey].ProcessItems.Add(new ProcessItem { Code = code, Name = "Item " + code, Rows = rows.ToList() });
        return ml;
    }

    [Fact]
    public void FindModelsUsingProcessItem_ReturnsOnlyModelsContainingTheCode()
    {
        _repo.Save(_customer, "Uses10", ModelWith("10", "SMT", Row(1, "General", "a"))).IsSuccess.Should().BeTrue();
        _repo.Save(_customer, "Uses99", ModelWith("99", "SMT", Row(1, "General", "b"))).IsSuccess.Should().BeTrue();

        _service.FindModelsUsingProcessItem(_customer, "SMT", "10")
            .Should().BeEquivalentTo(new[] { "Uses10" });
    }

    [Fact]
    public void FindModelsUsingProcessItem_IsSheetSpecific()
    {
        _repo.Save(_customer, "BeModel", ModelWith("10", "BE", Row(1, "General", "a"))).IsSuccess.Should().BeTrue();

        _service.FindModelsUsingProcessItem(_customer, "SMT", "10").Should().BeEmpty();
        _service.FindModelsUsingProcessItem(_customer, "BE", "10").Should().BeEquivalentTo(new[] { "BeModel" });
    }

    [Fact]
    public void PropagateProcessItem_ReconcilesAndPersistsAffectedModels()
    {
        _repo.Save(_customer, "ModelA",
            ModelWith("10", "SMT", Row(5, "General", "old"), Row(6, "Special", "keep"))).IsSuccess.Should().BeTrue();

        var masterItem = new ProcessItem
        {
            Code = "10",
            Name = "Renamed",
            Rows = { Row(5, "General", "new"), Row(6, "Special", "keep"), Row(7, "General", "added") }
        };

        var summary = _service.PropagateProcessItem(_customer, "SMT", masterItem, _sampleXlsx);
        summary.Updated.Should().Be(1);
        summary.Failures.Should().BeEmpty();

        var item = _repo.Load(_customer, "ModelA").Value!.Sheets["SMT"].ProcessItems.Single(p => p.Code == "10");
        item.Name.Should().Be("Renamed");
        item.Rows.Select(r => r.SourceRowIndex).Should().Equal(5, 6, 7);
        item.Rows.Single(r => r.SourceRowIndex == 5).FailureMode.Should().Be("new");
    }

    [Fact]
    public void RemoveProcessItemFromModels_DropsTheItem()
    {
        _repo.Save(_customer, "ModelA",
            ModelWith("10", "SMT", Row(1, "General", "a"))).IsSuccess.Should().BeTrue();

        var summary = _service.RemoveProcessItemFromModels(_customer, "SMT", "10", _sampleXlsx);
        summary.Updated.Should().Be(1);

        _repo.Load(_customer, "ModelA").Value!.Sheets["SMT"].ProcessItems
            .Should().NotContain(p => p.Code == "10");
    }
}
