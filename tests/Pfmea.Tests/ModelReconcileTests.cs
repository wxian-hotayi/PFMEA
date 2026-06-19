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
/// Covers the "unlinked model xlsx" reconcile feature under the v2 per-model-folder layout: detecting
/// orphan xlsx (loose directly under Model List/, OR a model folder with an xlsx but no json),
/// classifying them importable or not, and building them from the Masterlist.
/// </summary>
public class ModelReconcileTests : IDisposable
{
    private readonly string _root;
    private readonly string _customer = "M1";
    private readonly PathContext _ctx;
    private readonly ModelRepository _repo;
    private readonly ModelService _service;
    private readonly string _modelListFolder;
    private readonly string _sampleXlsx;

    public ModelReconcileTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "PfmeaReconcile_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _sampleXlsx = MasterlistWorkbookFixture.Build(Path.Combine(_root, "fixture_masterlist.xlsx"));
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _repo = new ModelRepository(_ctx);
        _service = new ModelService(_repo, new JsonPfmeaRepository(_ctx), new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx);
        _modelListFolder = _ctx.Paths.ModelListFolder(_customer);
        Directory.CreateDirectory(_modelListFolder);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    /// <summary>A loose orphan workbook dropped directly under Model List/ (no enclosing folder).</summary>
    private string PlaceLooseValidXlsx(string fileName)
    {
        var dest = Path.Combine(_modelListFolder, fileName);
        File.Copy(_sampleXlsx, dest);
        return dest;
    }

    private string PlaceLooseJunkXlsx(string fileName)
    {
        var dest = Path.Combine(_modelListFolder, fileName);
        File.WriteAllText(dest, "this is not a real workbook");
        return dest;
    }

    /// <summary>An xlsx that lives inside a model's own folder (the deliverable of a built model).</summary>
    private void PlaceModelXlsx(string modelName)
    {
        var dest = _ctx.Paths.ModelXlsxPath(_customer, modelName);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(_sampleXlsx, dest);
    }

    /// <summary>
    /// Establishes the customer Masterlist (rebuild source of truth) from the sample workbook, plus a
    /// Masterlist xlsx template used to regenerate model deliverables.
    /// </summary>
    private void SetUpMasterlist()
    {
        var mlFolder = _ctx.Paths.PfmeaFolder(_customer);
        Directory.CreateDirectory(mlFolder);
        var mlXlsx = Path.Combine(mlFolder, "m1_masterlist.xlsx");
        File.Copy(_sampleXlsx, mlXlsx, overwrite: true);

        var ml = new ClosedXmlExcelReader().Read(mlXlsx, _customer).Value!;
        ml.Customer = _customer;
        ml.Metadata.LinkedXlsxRelativePath =
            AppPaths.Relativize(_ctx.Paths.CustomerFolder(_customer), mlXlsx);
        new JsonPfmeaRepository(_ctx).Save(ml).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void FindUnlinkedXlsx_IgnoresBuiltModel_FlagsLooseOrphan()
    {
        // A built model: folder with json + xlsx — must NOT be flagged unlinked.
        _repo.Save(_customer, "Linked", new PfmeaMasterList { Customer = _customer }).IsSuccess.Should().BeTrue();
        PlaceModelXlsx("Linked");
        // A loose orphan dropped directly under Model List/.
        PlaceLooseValidXlsx("Unlinked.xlsx");

        _service.FindUnlinkedXlsx(_customer)
            .Select(o => o.Name).Should().BeEquivalentTo(new[] { "Unlinked" });
    }

    [Fact]
    public void FindUnlinkedXlsx_FlagsFolderWithXlsxButNoJson()
    {
        // A model folder holding an xlsx but no json (manually created, not yet built).
        PlaceModelXlsx("Manual");

        _service.FindUnlinkedXlsx(_customer)
            .Select(o => o.Name).Should().BeEquivalentTo(new[] { "Manual" });
    }

    [Fact]
    public void FindUnlinkedXlsx_IgnoresExcelTempFiles()
    {
        File.WriteAllText(Path.Combine(_modelListFolder, "~$Draft.xlsx"), "lock");
        _service.FindUnlinkedXlsx(_customer).Should().BeEmpty();
    }

    [Fact]
    public void FindUnlinkedXlsx_FlagsValidPfmeaImportable_AndJunkNot()
    {
        PlaceLooseValidXlsx("GoodModel.xlsx");
        PlaceLooseJunkXlsx("garbage.xlsx");

        var orphans = _service.FindUnlinkedXlsx(_customer);

        orphans.Should().HaveCount(2);
        orphans.Single(o => o.Name == "GoodModel").IsImportable.Should().BeTrue();
        orphans.Single(o => o.Name == "garbage").IsImportable.Should().BeFalse();
    }

    [Fact]
    public void ImportFromXlsx_LooseOrphan_BuildsIntoFolder_AndRemovesLooseFile()
    {
        SetUpMasterlist();

        var loose = PlaceLooseValidXlsx("ImportedModel.xlsx");

        _service.ImportFromXlsx(_customer, loose).IsSuccess.Should().BeTrue();

        _repo.Exists(_customer, "ImportedModel").Should().BeTrue();
        _service.ListModels(_customer).Should().ContainSingle(m => m.Name == "ImportedModel");
        File.Exists(loose).Should().BeFalse("the loose source xlsx should be gone (no duplicate orphan)");
        File.Exists(_ctx.Paths.ModelXlsxPath(_customer, "ImportedModel")).Should().BeTrue("built into its own folder");
        _service.FindUnlinkedXlsx(_customer).Should().NotContain(o => o.Name == "ImportedModel");
    }

    [Fact]
    public void ImportFromXlsx_FailsWhenModelNameAlreadyExists()
    {
        _repo.Save(_customer, "Dup", new PfmeaMasterList { Customer = _customer }).IsSuccess.Should().BeTrue();
        var path = PlaceLooseValidXlsx("Dup.xlsx");

        _service.ImportFromXlsx(_customer, path).IsSuccess.Should().BeFalse();
    }

    private static readonly IReadOnlySet<string> NoKnownModels = new HashSet<string>();

    [Fact]
    public void SyncOrphans_ReportsImportableWorkbook_WithoutAutoCreatingJson()
    {
        var path = PlaceLooseValidXlsx("DropIn.xlsx");

        var result = _service.SyncOrphans(_customer, NoKnownModels);

        result.Importable.Should().ContainSingle().Which.Should().Be("DropIn");
        result.NotImportable.Should().BeEmpty();
        result.MissingData.Should().BeEmpty();
        _service.ModelExists(_customer, "DropIn").Should().BeFalse("the JSON is NOT auto-created — the user must build it");
        File.Exists(path).Should().BeTrue("the Excel is left in place");
    }

    [Fact]
    public void SyncOrphans_Flags_NonPfmeaFile_AsNotImportable()
    {
        PlaceLooseJunkXlsx("Junk.xlsx");

        var result = _service.SyncOrphans(_customer, NoKnownModels);

        result.NotImportable.Should().ContainSingle(i => i.Name == "Junk");
        _service.ModelExists(_customer, "Junk").Should().BeFalse("a non-PFMEA file is never imported");
    }

    [Fact]
    public void SyncOrphans_Flags_KnownModelWithDeletedJson_AsMissingData_AndDoesNotRebuild()
    {
        var path = PlaceLooseValidXlsx("Known.xlsx"); // an importable workbook, but with no JSON beside it
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Known" }; // app showed it before

        var result = _service.SyncOrphans(_customer, known);

        result.MissingData.Should().ContainSingle().Which.Should().Be("Known");
        result.NotImportable.Should().BeEmpty();
        _service.ModelExists(_customer, "Known").Should().BeFalse("a known model's data is NOT silently rebuilt");
        File.Exists(path).Should().BeTrue("the Excel is left in place");
    }
}
