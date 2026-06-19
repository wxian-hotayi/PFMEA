using System.Text.Json;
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

// NOTE: The FULL restore-write path (as used by the end-user) lives in ModelsTabViewModel.RestoreModelRevision
// in Pfmea.App, which is unreachable from the test project (App is not referenced). That method calls:
//   1. _history.LoadModelRevision   — loads the snapshot
//   2. ModelRestorePlanner.Plan     — produces a ModelRestorePlan
//   3. _models.SaveModel (ModelService) — persists the result + records a new revision
// The tests below cover the SAME SEAM at the service level, verifying each of the three steps
// individually and as a combined flow without the WPF/UI scaffolding.

/// <summary>
/// Covers the service-level model restore-and-persist flow:
/// save a model → make a revision → change it → restore the earlier revision → verify disk state + new revision.
/// </summary>
public class ModelRestoreWriteTests : IDisposable
{
    private readonly string _root;
    private readonly string _customer = "M1";
    private readonly PathContext _ctx;
    private readonly ModelRepository _repo;
    private readonly HistoryService _history;
    private readonly ModelService _service;
    private readonly string _templateXlsx;

    public ModelRestoreWriteTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ModelRestore_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _repo = new ModelRepository(_ctx);
        _history = new HistoryService(_ctx, new RevisionStore(), new AuditLog());
        _service = new ModelService(_repo, new JsonPfmeaRepository(_ctx),
            new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx, _history);
        Directory.CreateDirectory(_ctx.Paths.ModelFilesFolder(_customer));

        // Build the fixture xlsx template once; every SaveModel copies from it.
        var mlFolder = _ctx.Paths.PfmeaFolder(_customer);
        Directory.CreateDirectory(mlFolder);
        _templateXlsx = MasterlistWorkbookFixture.Build(Path.Combine(mlFolder, "masterlist.xlsx"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    // ---- helpers ----

    private PfmeaMasterList ModelWithFailureMode(string failureMode)
    {
        var ml = new PfmeaMasterList { Customer = _customer };
        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Code = MasterlistWorkbookFixture.Item1Code,
            Name = MasterlistWorkbookFixture.Item1Name,
            Rows =
            {
                new PfmeaRow
                {
                    SourceRowIndex = 3, Tag = "General",
                    ProcessItemCode = MasterlistWorkbookFixture.Item1Code,
                    ProcessItemName = MasterlistWorkbookFixture.Item1Name,
                    FailureMode = failureMode
                }
            }
        });
        return ml;
    }

    // ---- tests ----

    /// <summary>
    /// SaveModel records revision 1, then revision 2 after an edit — verifying that every SaveModel
    /// call appends an immutable revision entry.
    /// </summary>
    [Fact]
    public void SaveModel_RecordsRevisionOnEachSave()
    {
        var modelName = "ModelAlpha";
        var v1 = ModelWithFailureMode("orig");
        _service.SaveModel(_customer, modelName, _templateXlsx, v1).IsSuccess.Should().BeTrue();

        var v2 = ModelWithFailureMode("edited");
        _service.SaveModel(_customer, modelName, _templateXlsx, v2).IsSuccess.Should().BeTrue();

        _history.ListModelRevisions(_customer, modelName)
            .Select(r => r.Number)
            .Should().Equal(new[] { 1, 2 }, "each SaveModel records a new revision");
    }

    /// <summary>
    /// Core restore flow (service-layer seam covering what ModelsTabViewModel calls):
    /// 1. Save v1 → revision 1 recorded.
    /// 2. Save v2 (mutated) → revision 2 recorded; disk now holds v2.
    /// 3. Load revision 1 from history.
    /// 4. ModelRestorePlanner.Plan produces the restored model.
    /// 5. SaveModel with plan.Result → revision 3 recorded; disk now holds v1 data again.
    /// Asserts: (a) disk JSON reflects v1 data, (b) revision 3 exists.
    /// </summary>
    [Fact]
    public void RestoreRevision_ViaServiceSeam_PersistsRestoredDataAndAddsNewRevision()
    {
        var modelName = "ModelBeta";
        const string originalFailureMode = "original-value";
        const string editedFailureMode   = "edited-value";

        // --- Setup: two saves (v1, v2) ---
        var v1 = ModelWithFailureMode(originalFailureMode);
        _service.SaveModel(_customer, modelName, _templateXlsx, v1).IsSuccess.Should().BeTrue();

        var v2 = ModelWithFailureMode(editedFailureMode);
        _service.SaveModel(_customer, modelName, _templateXlsx, v2).IsSuccess.Should().BeTrue();

        // Confirm revision 1 and 2 exist and the current disk data is v2.
        _history.ListModelRevisions(_customer, modelName).Count.Should().Be(2);
        var currentLoad = _service.LoadModel(_customer, modelName);
        currentLoad.IsSuccess.Should().BeTrue();
        currentLoad.Value!.Sheets["SMT"].ProcessItems[0].Rows[0].FailureMode
            .Should().Be(editedFailureMode, "disk should contain the v2 edit before restore");

        // --- Restore step 1: load revision 1 snapshot ---
        var snapshot = _history.LoadModelRevision(_customer, modelName, 1);
        snapshot.Should().NotBeNull("revision 1 must be loadable from history");

        // --- Restore step 2: plan the restore (the service-level seam that App also uses) ---
        // Build a minimal masterlist that includes the process item so the planner allows it.
        var masterlist = new PfmeaMasterList { Customer = _customer };
        masterlist.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Code = MasterlistWorkbookFixture.Item1Code,
            Name = MasterlistWorkbookFixture.Item1Name,
            Rows =
            {
                new PfmeaRow
                {
                    SourceRowIndex = 3, Tag = "General",
                    ProcessItemCode = MasterlistWorkbookFixture.Item1Code,
                    ProcessItemName = MasterlistWorkbookFixture.Item1Name,
                    FailureMode = originalFailureMode // Masterlist matches v1, so the restore is allowed
                }
            }
        });

        var plan = ModelRestorePlanner.Plan(snapshot!, masterlist, currentLoad.Value!);
        plan.ChangesAnything.Should().BeTrue("restoring v1 onto v2 must represent a real change");

        // --- Restore step 3: persist the planned result (same call as App's RestoreModelRevision) ---
        var saveResult = _service.SaveModel(_customer, modelName, _templateXlsx, plan.Result,
            new AuditContext("Restore Revision", modelName, "Restored from rev 1"));
        saveResult.IsSuccess.Should().BeTrue(saveResult.ErrorMessage);

        // (a) Disk JSON reflects the restored (v1) data.
        var afterRestore = _service.LoadModel(_customer, modelName);
        afterRestore.IsSuccess.Should().BeTrue();
        afterRestore.Value!.Sheets["SMT"].ProcessItems[0].Rows[0].FailureMode
            .Should().Be(originalFailureMode,
                "disk should contain the original FailureMode after restoring v1");

        // (b) A NEW revision (3) was recorded as a result of the restore.
        var revisions = _history.ListModelRevisions(_customer, modelName);
        revisions.Select(r => r.Number).Should().Equal(new[] { 1, 2, 3 },
            "restore-via-SaveModel must append a third revision (history is append-only)");

        // (c) The audit entry names the restore action.
        _history.ReadModelAudit(_customer).Should().ContainSingle()
            .Which.Action.Should().Be("Restore Revision");
    }

    /// <summary>
    /// ModelRestorePlanner.Plan is a no-op when the snapshot already matches the current model.
    /// </summary>
    [Fact]
    public void RestorePlanner_ChangesAnything_IsFalse_WhenSnapshotMatchesCurrent()
    {
        var model = ModelWithFailureMode("same");
        // Create a simple snapshot manually that equals the current model.
        var current = JsonSerializer.Deserialize<PfmeaMasterList>(JsonSerializer.Serialize(model))!;
        var target  = JsonSerializer.Deserialize<PfmeaMasterList>(JsonSerializer.Serialize(model))!;

        // Build a matching masterlist.
        var masterlist = new PfmeaMasterList { Customer = _customer };
        masterlist.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Code = MasterlistWorkbookFixture.Item1Code,
            Name = MasterlistWorkbookFixture.Item1Name,
            Rows = { new PfmeaRow { SourceRowIndex = 3, Tag = "General", FailureMode = "same" } }
        });

        var plan = ModelRestorePlanner.Plan(target, masterlist, current);
        plan.ChangesAnything.Should().BeFalse(
            "if snapshot equals current there is nothing to restore and no new revision should be created");
    }
}
