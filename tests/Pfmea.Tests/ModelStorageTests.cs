using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Models;
using Pfmea.Services.Storage;
using Pfmea.Services.Sync;
using Pfmea.Tests.Fixtures;
using Xunit;

namespace Pfmea.Tests;

public class ModelStorageTests : IDisposable
{
    private readonly string _root;
    private readonly string _customer = "M1";
    private readonly PathContext _ctx;
    private readonly ModelRepository _repo;
    private readonly string _masterlistTemplateXlsx;

    public ModelStorageTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "PfmeaModels_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _repo = new ModelRepository(_ctx);

        // Build the fixture template so that SaveModel (which copies the masterlist template)
        // always has a real xlsx to work with — no dependency on any external sample file.
        var templateDir = Path.Combine(_root, "template");
        Directory.CreateDirectory(templateDir);
        _masterlistTemplateXlsx = MasterlistWorkbookFixture.Build(
            Path.Combine(templateDir, "masterlist_template.xlsx"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private static PfmeaMasterList SampleModel()
    {
        var ml = new PfmeaMasterList { Customer = "M1" };
        ml.Cover = new PfmeaCoverInfo();
        ml.Cover.Fields.Add(new CoverField { Title = "Item", Value = "Demo" });
        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Code = MasterlistWorkbookFixture.Item1Code,
            Name = MasterlistWorkbookFixture.Item1Name,
            Rows =
            {
                // ProcessItemCode/Name set as real model rows carry them, so write->read round-trips clean.
                new PfmeaRow
                {
                    SourceRowIndex = 3, Tag = "General",
                    ProcessItemCode = MasterlistWorkbookFixture.Item1Code,
                    ProcessItemName = MasterlistWorkbookFixture.Item1Name,
                    FailureMode = "A"
                },
                new PfmeaRow
                {
                    SourceRowIndex = 4, Tag = "Special",
                    ProcessItemCode = MasterlistWorkbookFixture.Item1Code,
                    ProcessItemName = MasterlistWorkbookFixture.Item1Name,
                    FailureMode = "B"
                },
            }
        });
        return ml;
    }

    [Fact]
    public void Save_Then_List_ReturnsSummaryWithRowCount()
    {
        _repo.Save(_customer, "ModelA", SampleModel()).IsSuccess.Should().BeTrue();

        var list = _repo.List(_customer);
        list.Should().HaveCount(1);
        list[0].Name.Should().Be("ModelA");
        list[0].TotalRows.Should().Be(2);
    }

    [Fact]
    public void Save_Then_Load_RoundTrips()
    {
        _repo.Save(_customer, "ModelA", SampleModel()).IsSuccess.Should().BeTrue();

        var load = _repo.Load(_customer, "ModelA");
        load.IsSuccess.Should().BeTrue();
        var smt = load.Value!.Sheets["SMT"];
        smt.ProcessItems.Should().HaveCount(1);
        smt.ProcessItems[0].Rows.Should().HaveCount(2);
        smt.ProcessItems[0].Rows[1].Tag.Should().Be("Special");
    }

    [Fact]
    public void Delete_RemovesModel()
    {
        _repo.Save(_customer, "ModelA", SampleModel()).IsSuccess.Should().BeTrue();
        _repo.Exists(_customer, "ModelA").Should().BeTrue();

        _repo.Delete(_customer, "ModelA").IsSuccess.Should().BeTrue();
        _repo.Exists(_customer, "ModelA").Should().BeFalse();
        _repo.List(_customer).Should().BeEmpty();
    }

    [Fact]
    public void Save_Twice_DoesNotCreateBackup()
    {
        _repo.Save(_customer, "ModelA", SampleModel()).IsSuccess.Should().BeTrue();
        _repo.Save(_customer, "ModelA", SampleModel()).IsSuccess.Should().BeTrue();

        // The backup mechanism was removed: no backup folder, no .bak files in the model's folder.
        var folder = _ctx.Paths.ModelFolder(_customer, "ModelA");
        Directory.Exists(Path.Combine(folder, "backup")).Should().BeFalse();
        Directory.EnumerateFiles(folder, "*.bak.*").Should().BeEmpty();
    }

    [Fact]
    public void ModelService_SaveModel_GeneratesJsonAndXlsx()
    {
        var service = new ModelService(_repo, new JsonPfmeaRepository(_ctx), new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx);
        var res = service.SaveModel(_customer, "ModelA", _masterlistTemplateXlsx, SampleModel());
        res.IsSuccess.Should().BeTrue(res.ErrorMessage);

        File.Exists(_ctx.Paths.ModelJsonPath(_customer, "ModelA")).Should().BeTrue();
        File.Exists(_ctx.Paths.ModelXlsxPath(_customer, "ModelA")).Should().BeTrue();

        service.ListModels(_customer).Should().ContainSingle(m => m.Name == "ModelA");
    }

    [Fact]
    public void ModelService_DeleteModel_RemovesJsonAndXlsx()
    {
        var service = new ModelService(_repo, new JsonPfmeaRepository(_ctx), new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx);
        service.SaveModel(_customer, "ModelA", _masterlistTemplateXlsx, SampleModel()).IsSuccess.Should().BeTrue();

        service.DeleteModel(_customer, "ModelA").IsSuccess.Should().BeTrue();
        File.Exists(_ctx.Paths.ModelJsonPath(_customer, "ModelA")).Should().BeFalse();
        File.Exists(_ctx.Paths.ModelXlsxPath(_customer, "ModelA")).Should().BeFalse();
    }

    [Fact]
    public void CheckModelSync_IsImportable_WhenNoMasterlistToValidateAgainst()
    {
        var service = new ModelService(_repo, new JsonPfmeaRepository(_ctx), new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx);
        service.SaveModel(_customer, "ModelA", _masterlistTemplateXlsx, SampleModel()).IsSuccess.Should().BeTrue();

        // No Masterlist JSON exists, so validation is skipped; a freshly generated xlsx is never Invalid.
        var status = service.CheckModelSync(_customer, "ModelA", masterlist: null);
        status.State.Should().NotBe(SyncState.Invalid);
        status.IsImportable.Should().BeTrue();
    }

    [Fact]
    public void CheckModelSync_FlagsInvalid_WhenMasterlistMissesTheProcessItem()
    {
        var service = new ModelService(_repo, new JsonPfmeaRepository(_ctx), new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx);
        service.SaveModel(_customer, "ModelA", _masterlistTemplateXlsx, SampleModel()).IsSuccess.Should().BeTrue();

        // Save a Masterlist that does NOT contain process item P001 — the model's item is now unknown.
        new JsonPfmeaRepository(_ctx).Save(new PfmeaMasterList { Customer = _customer }).IsSuccess.Should().BeTrue();

        var status = service.CheckModelSync(_customer, "ModelA", masterlist: null);
        status.State.Should().Be(SyncState.Invalid);
        status.IsImportable.Should().BeFalse();
        status.ValidationErrors.Should().NotBeEmpty();
    }

    [Fact]
    public void FreshlySavedModel_IsInSync_SoEditIsAllowed()
    {
        var service = new ModelService(_repo, new JsonPfmeaRepository(_ctx), new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx);
        service.SaveModel(_customer, "ModelA", _masterlistTemplateXlsx, SampleModel()).IsSuccess.Should().BeTrue();

        service.CheckModelSync(_customer, "ModelA", masterlist: null).State.Should().Be(SyncState.InSync);
    }

    [Fact]
    public void ApplyModelSync_UseJson_RegeneratesExcel_AndStaysInSync()
    {
        var service = new ModelService(_repo, new JsonPfmeaRepository(_ctx), new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx);
        service.SaveModel(_customer, "ModelA", _masterlistTemplateXlsx, SampleModel()).IsSuccess.Should().BeTrue();

        service.ApplyModelSync(_customer, "ModelA", SyncDirection.UseJson).IsSuccess.Should().BeTrue();

        File.Exists(_ctx.Paths.ModelXlsxPath(_customer, "ModelA")).Should().BeTrue();
        service.CheckModelSync(_customer, "ModelA", masterlist: null).State.Should().Be(SyncState.InSync);
    }

    [Fact]
    public void BuildModelSyncReport_ReportsNoMismatches_ForFreshModel()
    {
        var service = new ModelService(_repo, new JsonPfmeaRepository(_ctx), new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx);
        service.SaveModel(_customer, "ModelA", _masterlistTemplateXlsx, SampleModel()).IsSuccess.Should().BeTrue();

        var report = service.BuildModelSyncReport(_customer, "ModelA");
        report.IsSuccess.Should().BeTrue();
        report.Value!.HasMismatches.Should().BeFalse();
    }
}
