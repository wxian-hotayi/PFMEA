using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

/// <summary>
/// Verifies the one-time migration that moves JSON from the old flat layout into the new json/
/// subfolder (and deletes any leftover backup/ folder, since the backup mechanism was removed), on
/// first access by the repositories.
/// </summary>
public class LayoutMigrationTests : IDisposable
{
    private readonly string _root;
    private readonly string _customer = "M1";
    private readonly PathContext _ctx;

    public LayoutMigrationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "PfmeaMigrate_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void MasterlistLoad_MigratesLegacyJsonSubfolder_ToFlat_AndDeletesBackupFolder()
    {
        var repo = new JsonPfmeaRepository(_ctx);
        var ml = PfmeaMasterList.CreateEmpty(_customer, null);
        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Code = "80",
            Name = "Print",
            Rows = { new PfmeaRow { Tag = "General", FailureMode = "Smear" } }
        });
        repo.Save(ml).IsSuccess.Should().BeTrue(); // saves to the new flat location

        // Relocate back into the legacy v1 json/ layout, with a rev_hist + a backup folder.
        var pfmeaDir = Path.Combine(_root, _customer, "Masterlist", "PFMEA");
        var flatJson = Path.Combine(pfmeaDir, "pfmea_masterlist.json");   // new (v2)
        var jsonDir = Path.Combine(pfmeaDir, "json");
        var legacyJson = Path.Combine(jsonDir, "pfmea_masterlist.json");  // legacy (v1)
        Directory.CreateDirectory(jsonDir);
        File.Move(flatJson, legacyJson);
        Directory.CreateDirectory(Path.Combine(jsonDir, "rev_hist"));
        File.WriteAllText(Path.Combine(jsonDir, "rev_hist", "rev_001.json"), "{}");
        Directory.CreateDirectory(Path.Combine(pfmeaDir, "backup"));
        File.WriteAllText(Path.Combine(pfmeaDir, "backup", "pfmea_masterlist.json.bak.20240101000000000"), "{}");

        // Act — Load triggers the migration.
        var load = repo.Load(_customer);

        load.IsSuccess.Should().BeTrue();
        load.Value!.Sheets["SMT"].ProcessItems.Should().ContainSingle(p => p.Code == "80");
        File.Exists(flatJson).Should().BeTrue("the JSON should have moved up out of json/");
        File.Exists(legacyJson).Should().BeFalse("the legacy json/ copy should be gone");
        File.Exists(Path.Combine(pfmeaDir, "rev_hist", "rev_001.json")).Should().BeTrue("rev_hist moved up too");
        Directory.Exists(jsonDir).Should().BeFalse("the empty legacy json/ folder should be removed");
        Directory.Exists(Path.Combine(pfmeaDir, "backup")).Should().BeFalse("the legacy backup folder should be deleted");
    }

    [Fact]
    public void ModelList_MigratesLegacyFlatLayout_IntoPerModelFolder()
    {
        var repo = new ModelRepository(_ctx);
        var model = new PfmeaMasterList { Customer = _customer };
        model.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Code = "10",
            Name = "Recv",
            Rows = { new PfmeaRow { Tag = "General" } }
        });
        repo.Save(_customer, "ModelA", model).IsSuccess.Should().BeTrue(); // saves to the new per-model folder

        // Relocate into the legacy v1 layout: json at Model Files/json/, xlsx + rev_hist alongside.
        var newJson = _ctx.Paths.ModelJsonPath(_customer, "ModelA"); // Model List/ModelA/ModelA.json
        var legacyFolder = _ctx.Paths.ModelFilesFolder(_customer);   // Model Files/
        var legacyJsonFolder = _ctx.Paths.ModelJsonFolder(_customer);// Model Files/json/
        Directory.CreateDirectory(legacyJsonFolder);
        File.Move(newJson, Path.Combine(legacyJsonFolder, "ModelA.json"));
        File.WriteAllText(Path.Combine(legacyFolder, "ModelA.xlsx"), "x"); // a flat xlsx deliverable
        var legacyRev = Path.Combine(legacyJsonFolder, "rev_hist", "ModelA");
        Directory.CreateDirectory(legacyRev);
        File.WriteAllText(Path.Combine(legacyRev, "rev_001.json"), "{}");
        Directory.Delete(_ctx.Paths.ModelFolder(_customer, "ModelA"), recursive: true); // remove the new-layout folder

        // Act — listing triggers the migration.
        var list = repo.List(_customer);

        list.Should().ContainSingle(m => m.Name == "ModelA");
        File.Exists(newJson).Should().BeTrue("the model JSON should have moved into Model List/ModelA/");
        File.Exists(_ctx.Paths.ModelXlsxPath(_customer, "ModelA")).Should().BeTrue("the xlsx moved into the folder");
        File.Exists(Path.Combine(_ctx.Paths.ModelRevHistFolder(_customer, "ModelA"), "rev_001.json"))
            .Should().BeTrue("the model's rev_hist moved into its folder");
        Directory.Exists(legacyFolder).Should().BeFalse("the emptied legacy Model Files folder should be removed");
        repo.Load(_customer, "ModelA").IsSuccess.Should().BeTrue();
    }
}
