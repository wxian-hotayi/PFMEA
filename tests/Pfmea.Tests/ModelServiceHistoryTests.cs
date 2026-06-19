using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Models;
using Pfmea.Services.Revisions;
using Pfmea.Services.Storage;
using Pfmea.Tests.Fixtures;
using Xunit;

namespace Pfmea.Tests;

public class ModelServiceHistoryTests : IDisposable
{
    private readonly string _root;
    private readonly string _customer = "M1";
    private readonly PathContext _ctx;
    private readonly ModelRepository _repo;
    private readonly HistoryService _history;
    private readonly ModelService _service;

    public ModelServiceHistoryTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ModelHist_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _repo = new ModelRepository(_ctx);
        _history = new HistoryService(_ctx, new RevisionStore(), new AuditLog());
        _service = new ModelService(_repo, new JsonPfmeaRepository(_ctx),
            new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx, _history);
        Directory.CreateDirectory(_ctx.Paths.ModelFilesFolder(_customer));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    /// <summary>
    /// Builds a valid PFMEA masterlist workbook using the fixture helper and returns its path.
    /// The writer requires an existing xlsx, so we use the fixture — no external sample file needed.
    /// </summary>
    private string SetUpMasterlistTemplate()
    {
        var mlFolder = _ctx.Paths.PfmeaFolder(_customer);
        Directory.CreateDirectory(mlFolder);
        var mlXlsx = Path.Combine(mlFolder, "m1_masterlist.xlsx");
        MasterlistWorkbookFixture.Build(mlXlsx);
        return mlXlsx;
    }

    private static PfmeaMasterList SampleModel(string customer)
    {
        var ml = new PfmeaMasterList { Customer = customer };
        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Code = MasterlistWorkbookFixture.Item1Code,
            Name = MasterlistWorkbookFixture.Item1Name
        });
        return ml;
    }

    [Fact]
    public void SaveModel_FirstSave_CreatesRevisionOne()
    {
        var template = SetUpMasterlistTemplate();

        _service.SaveModel(_customer, "Model_A", template, SampleModel(_customer),
            new AuditContext("Create Model", "Model_A", "Created")).IsSuccess.Should().BeTrue();

        _history.ListModelRevisions(_customer, "Model_A").Select(r => r.Number).Should().Equal(1);
        _history.ReadModelAudit(_customer).Should().ContainSingle()
            .Which.Action.Should().Be("Create Model");
    }

    [Fact]
    public void SaveModel_WithoutAuditContext_RecordsRevisionButNoAuditEntry()
    {
        var template = SetUpMasterlistTemplate();

        _service.SaveModel(_customer, "Model_A", template, SampleModel(_customer))
            .IsSuccess.Should().BeTrue();

        _history.ListModelRevisions(_customer, "Model_A").Should().ContainSingle();
        _history.ReadModelAudit(_customer).Should().BeEmpty();
    }

    [Fact]
    public void DeleteModel_RemovesWholeFolder_WritesAuditEntry()
    {
        var template = SetUpMasterlistTemplate();
        _service.SaveModel(_customer, "Model_A", template, SampleModel(_customer)); // rev 1, no audit

        _service.DeleteModel(_customer, "Model_A").IsSuccess.Should().BeTrue();

        // The whole model folder (xlsx, json, rev_hist) is gone — nothing left behind.
        Directory.Exists(_ctx.Paths.ModelFolder(_customer, "Model_A")).Should().BeFalse();
        _history.ListModelRevisions(_customer, "Model_A").Should().BeEmpty();
        // The audit entry lives in the shared doctype-level log, so it survives the folder removal.
        _history.ReadModelAudit(_customer).Should().ContainSingle()
            .Which.Action.Should().Be("Delete Model");
    }

    [Fact]
    public void DeleteModel_RemovesFolder_EvenWhenASnapshotIsReadOnly()
    {
        var template = SetUpMasterlistTemplate();
        _service.SaveModel(_customer, "Model_A", template, SampleModel(_customer)); // rev 1

        // A read-only snapshot would block a naive recursive delete on Windows; the robust delete
        // clears the attribute first, so the whole folder is still removed.
        var revFolder = _ctx.Paths.ModelRevHistFolder(_customer, "Model_A");
        foreach (var f in Directory.EnumerateFiles(revFolder))
            new FileInfo(f).IsReadOnly = true;

        _service.DeleteModel(_customer, "Model_A").IsSuccess.Should().BeTrue();
        Directory.Exists(_ctx.Paths.ModelFolder(_customer, "Model_A")).Should().BeFalse();
    }

    [Fact]
    public void PropagateProcessItem_CreatesRevisionPerAffectedModel_NoAuditEntries()
    {
        var template = SetUpMasterlistTemplate();

        // Two models, each using SMT process item P001, saved WITHOUT an AuditContext
        // (so each gets revision 1 and NO audit entry).
        _service.SaveModel(_customer, "Model_A", template, SampleModel(_customer)).IsSuccess.Should().BeTrue();
        _service.SaveModel(_customer, "Model_B", template, SampleModel(_customer)).IsSuccess.Should().BeTrue();

        // A Masterlist-side change to P001, propagated to every model that uses it.
        var masterItem = new ProcessItem
        {
            Code = MasterlistWorkbookFixture.Item1Code,
            Name = "Place Updated",
            Rows =
            {
                new PfmeaRow { SourceRowIndex = 1, Tag = "General", FailureMode = "propagated" }
            }
        };

        var summary = _service.PropagateProcessItem(_customer, "SMT", masterItem, template);

        summary.Updated.Should().Be(2);
        // Each affected model gained a SECOND revision from the propagation.
        _history.ListModelRevisions(_customer, "Model_A").Select(r => r.Number).Should().Equal(1, 2);
        _history.ListModelRevisions(_customer, "Model_B").Select(r => r.Number).Should().Equal(1, 2);
        // Propagation writes NO models-audit entries.
        _history.ReadModelAudit(_customer).Should().BeEmpty();
    }
}
